namespace Lokad.OdsOox;

/// <summary>Converts ODS spreadsheets to XLSX workbooks using the documented support profile.</summary>
public static class SpreadsheetConverter
{
    /// <summary>Converts one ODS package into a finalized XLSX package.</summary>
    /// <param name="input">Readable input at the document beginning. Seekable input must be positioned at zero; non-seekable input requires explicit buffering. Its position changes.</param>
    /// <param name="output">Writable, initially empty output. Non-seekable output is supported.</param>
    /// <param name="options">Explicit unsupported-content and non-seekable input policies.</param>
    /// <param name="memoryBudget">Borrowed host allowance; only conversion-owned scopes are disposed.</param>
    /// <param name="diagnostics">Borrowed streaming diagnostic sink.</param>
    /// <param name="cancellationToken">Cooperative cancellation for parsing, writing and finalization.</param>
    /// <remarks>
    /// Both caller streams remain open. Completion includes archive finalization and output flushing.
    /// Failure or cancellation can leave partial output; discard it. There is no transactional output
    /// buffer. Caller-owned stream storage, including output growth, is governed by the caller.
    /// Independent conversions share no mutable converter state. The caller must not concurrently
    /// mutate or dispose the streams, options, budget scopes or sink used by a conversion.
    /// Enabled input buffering reads to EOF into admitted conversion-owned memory, retained through
    /// finalization and cleanup. Seekable input takes the direct path under either input policy.
    /// </remarks>
    /// <exception cref="ConversionException">Invalid/unsupported input, unsupported content or refused admission.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    /// <exception cref="IOException">A caller stream failed.</exception>
    public static async Task ConvertAsync(Stream input, Stream output, SpreadsheetConversionOptions options,
        IMemoryBudget memoryBudget, IConversionDiagnosticSink diagnostics, CancellationToken cancellationToken)
    {
        ConversionArguments.Validate(input, output, options, memoryBudget, diagnostics);
        var context = new ConversionContext(options.UnsupportedContent, diagnostics, cancellationToken);
        var seekable = ConversionArguments.ValidatePositions(input, output, options.NonSeekableInput, context);
        using var scope = memoryBudget.CreateScope();
        // Coarse allowance for framework ZIP/deflate buffers. Retained indexes, XML input
        // lookahead/name tables, output XML parts and row storage are separately admitted.
        _ = context.Reserve(scope, 1024 * 1024);
        using var buffered = seekable ? null : await BufferedInputStream.CreateAsync(input, scope, context).ConfigureAwait(false);
        using var source = new BorrowedStream(buffered ?? input, cancellationToken, false);
        var package = await OdfPackage.OpenAsync(source, OdfPackage.SpreadsheetMime, scope, context).ConfigureAwait(false);
        using var properties = new DocumentProperties(scope, context);
        await properties.ReadAsync(package).ConfigureAwait(false);
        await package.CheckChartCompanionsAsync(properties).ConfigureAwait(false);
        context.Part = "";
        using var sheets = new SheetNames(scope, context);
        var calcProducer = properties.Generator?.StartsWith("LibreOffice/", StringComparison.Ordinal) == true;
        using var styles = new SpreadsheetStyles(scope, context, calcProducer, properties.Title);
        using var filters = new SpreadsheetFilters(calcProducer, scope, context);
        using var lookupNames = new LookupRangeNames(scope, context, calcProducer);
        await filters.ReadAsync(package, lookupNames, sheets, styles.TabIntervals, styles.ShapeUnderlines, styles.Decorations, styles.NoteMarkers).ConfigureAwait(false);
        using var formulas = new SpreadsheetFormulas(sheets, filters, lookupNames, calcProducer, scope, context);
        using var validations = new SpreadsheetValidations(formulas, sheets, filters, calcProducer, scope, context);
        using var settings = new SpreadsheetSettings(scope, context);
        await settings.ReadAsync(package).ConfigureAwait(false);
        formulas.SetStringReferenceSyntax(settings.StringReferences);
        using var images = new PackageImages(package, scope, context);
        using var destination = new BorrowedStream(output, cancellationToken, true);
        using (var archive = new StreamingZipWriter(destination, scope, context))
        {
            await images.WritePartsAsync(archive, "xl").ConfigureAwait(false);
            var writer = new XlsxWriter(archive, sheets, styles, formulas, settings, images, properties, package.Rdf, scope, context);
            await new OdsReader(package, writer, sheets, styles, settings, formulas, validations, filters, images, calcProducer, scope, context)
                .ConvertAsync().ConfigureAwait(false);
            styles.TabIntervals.Report();
            sheets.CheckChartSources();
            package.CheckUnreadCharts();
            validations.CompleteReferences();
            formulas.Complete();
            filters.Complete(formulas);
            await writer.FinishPartsAsync(validations).ConfigureAwait(false);
            styles.Numbers.ReportUnusedVolatilePartners();
            styles.ReportWatermarks();
            await archive.FinishAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
