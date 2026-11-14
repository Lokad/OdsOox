namespace Lokad.OdsOox;

/// <summary>Converts ODS spreadsheets to XLSX workbooks using the documented support profile.</summary>
public static class SpreadsheetConverter
{
    /// <summary>Converts one seekable ODS package into a finalized XLSX package.</summary>
    /// <param name="input">Readable, seekable input positioned at zero. Its position changes.</param>
    /// <param name="output">Writable, initially empty output. Non-seekable output is supported.</param>
    /// <param name="options">Explicit unsupported-content policy.</param>
    /// <param name="memoryBudget">Borrowed host allowance; only conversion-owned scopes are disposed.</param>
    /// <param name="diagnostics">Borrowed streaming diagnostic sink.</param>
    /// <param name="cancellationToken">Cooperative cancellation for parsing, writing and finalization.</param>
    /// <remarks>
    /// Both caller streams remain open. Completion includes archive finalization and output flushing.
    /// Failure or cancellation can leave partial output; discard it. There is no transactional output
    /// buffer. Caller-owned stream storage, including output growth, is governed by the caller.
    /// Independent conversions share no mutable converter state. The caller must not concurrently
    /// mutate or dispose the streams, options, budget scopes or sink used by a conversion.
    /// </remarks>
    /// <exception cref="ConversionException">Invalid/unsupported input, unsupported content or refused admission.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    /// <exception cref="IOException">A caller stream failed.</exception>
    public static async Task ConvertAsync(Stream input, Stream output, SpreadsheetConversionOptions options,
        IMemoryBudget memoryBudget, IConversionDiagnosticSink diagnostics, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(memoryBudget);
        ArgumentNullException.ThrowIfNull(diagnostics);
        if (!input.CanRead) { throw new ArgumentException("The input must be readable.", nameof(input)); }
        if (!output.CanWrite) { throw new ArgumentException("The output must be writable.", nameof(output)); }
        if (ReferenceEquals(input, output)) { throw new ArgumentException("Input and output must be distinct streams.", nameof(output)); }
        var context = new ConversionContext(options.UnsupportedContent, diagnostics, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!input.CanSeek)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.UnsupportedInput,
                "Non-seekable input requires explicitly admitted staging, which is not yet implemented.");
        }
        if (input.Position != 0) { throw new ArgumentException("The input must be positioned at zero.", nameof(input)); }
        if (output.CanSeek && (output.Position != 0 || output.Length != 0))
        {
            throw new ArgumentException("The output must be initially empty and positioned at zero.", nameof(output));
        }
        using var scope = memoryBudget.CreateScope();
        // Coarse allowance for framework ZIP/deflate buffers. Retained indexes, XML input
        // lookahead/name tables, output XML parts and row storage are separately admitted.
        _ = context.Reserve(scope, 1024 * 1024);
        using var source = new BorrowedStream(input, cancellationToken, false);
        var package = await OdfPackage.OpenAsync(source, OdfPackage.SpreadsheetMime, scope, context).ConfigureAwait(false);
        using var properties = new DocumentProperties(scope, context);
        await properties.ReadAsync(package).ConfigureAwait(false);
        context.Part = "";
        using var sheets = new SheetNames(scope, context);
        using var styles = new SpreadsheetStyles(scope, context);
        using var formulas = new SpreadsheetFormulas(sheets, scope, context);
        using var validations = new SpreadsheetValidations(formulas, sheets, scope, context);
        using var filters = new SpreadsheetFilters(scope, context);
        await filters.ReadAsync(package).ConfigureAwait(false);
        using var views = new SpreadsheetViews(scope, context);
        await views.ReadAsync(package).ConfigureAwait(false);
        using var images = new PackageImages(package, scope, context);
        using var destination = new BorrowedStream(output, cancellationToken, true);
        using (var archive = new StreamingZipWriter(destination, scope, context))
        {
            await images.WritePartsAsync(archive, "xl").ConfigureAwait(false);
            var writer = new XlsxWriter(archive, sheets, styles, formulas, views, images, properties, scope, context);
            await new OdsReader(package, writer, sheets, styles, formulas, validations, filters, images, scope, context).ConvertAsync().ConfigureAwait(false);
            validations.CompleteReferences();
            formulas.Complete();
            filters.Complete(formulas);
            await writer.FinishPartsAsync(validations).ConfigureAwait(false);
            await archive.FinishAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
