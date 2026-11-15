namespace Lokad.OdsOox;

/// <summary>Immutable options for one text-document conversion.</summary>
public sealed class TextDocumentConversionOptions
{
    /// <summary>Creates options with an explicit policy for unsupported content.</summary>
    public TextDocumentConversionOptions(UnsupportedContentHandling unsupportedContent)
    {
        if (!Enum.IsDefined(unsupportedContent)) { throw new ArgumentOutOfRangeException(nameof(unsupportedContent)); }
        UnsupportedContent = unsupportedContent;
    }

    /// <summary>Gets the policy for unsupported content.</summary>
    public UnsupportedContentHandling UnsupportedContent { get; }
}

/// <summary>Converts ODT text documents to DOCX using the documented support profile.</summary>
public static class TextDocumentConverter
{
    /// <summary>Converts one seekable ODT package into a finalized DOCX package.</summary>
    /// <param name="input">Readable, seekable input positioned at zero. Its position changes.</param>
    /// <param name="output">Writable, initially empty output. Non-seekable output is supported.</param>
    /// <param name="options">Explicit unsupported-content policy.</param>
    /// <param name="memoryBudget">Borrowed host allowance; only conversion-owned scopes are disposed.</param>
    /// <param name="diagnostics">Borrowed streaming diagnostic sink.</param>
    /// <param name="cancellationToken">Cooperative cancellation through parsing, writing and finalization.</param>
    /// <remarks>
    /// Both streams remain open. Completion includes archive finalization and output flushing.
    /// Discard partial output on failure or cancellation. Caller-owned stream storage and output
    /// growth are governed by the caller. Independent conversions share no mutable converter state.
    /// The caller must not concurrently mutate or dispose resources used by a conversion.
    /// </remarks>
    /// <exception cref="ConversionException">Invalid/unsupported input, unsupported content or refused admission.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    /// <exception cref="IOException">A caller stream failed.</exception>
    public static async Task ConvertAsync(Stream input, Stream output, TextDocumentConversionOptions options,
        IMemoryBudget memoryBudget, IConversionDiagnosticSink diagnostics, CancellationToken cancellationToken)
    {
        ConversionArguments.Validate(input, output, options, memoryBudget, diagnostics);
        var context = new ConversionContext(options.UnsupportedContent, diagnostics, cancellationToken);
        ConversionArguments.ValidatePositions(input, output, context);
        using var scope = memoryBudget.CreateScope();
        _ = context.Reserve(scope, 1024 * 1024);
        using var source = new BorrowedStream(input, cancellationToken, false);
        var package = await OdfPackage.OpenAsync(source, OdfPackage.TextMime, scope, context).ConfigureAwait(false);
        var settings = new DocumentSettings(scope, context);
        await settings.ReadAsync(package).ConfigureAwait(false);
        using var properties = new DocumentProperties(scope, context);
        await properties.ReadAsync(package).ConfigureAwait(false);
        using var styles = new TextStyles(scope, context);
        using var numbering = new TextNumbering(styles, scope, context);
        using var tables = new DocumentTableStyles(styles, scope, context);
        using var graphics = new DocumentGraphicStyles(scope, context);
        using var pages = new DocumentPageStyles(scope, context);
        using var images = new PackageImages(package, scope, context);
        using var links = new DocumentLinks(scope, context);
        using var reader = new OdtReader(package, styles, numbering, tables, graphics, pages, images, links, properties, scope, context);
        await reader.ReadStylesAsync().ConfigureAwait(false);
        using var destination = new BorrowedStream(output, cancellationToken, true);
        using (var archive = new StreamingZipWriter(destination, scope, context))
        {
            await images.WritePartsAsync(archive, "word").ConfigureAwait(false);
            var writer = new DocxWriter(archive, styles, numbering, tables, pages, reader.Notes, reader.Variables, images, links, properties, package.Rdf, settings, scope, context);
            await writer.WriteDocumentAsync(reader).ConfigureAwait(false);
            await writer.WriteStoriesAsync(reader).ConfigureAwait(false);
            await writer.WriteNotesAsync(reader).ConfigureAwait(false);
            await writer.FinishPartsAsync().ConfigureAwait(false);
            await archive.FinishAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
