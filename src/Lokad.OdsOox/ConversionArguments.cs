namespace Lokad.OdsOox;

internal static class ConversionArguments
{
    public static void Validate(Stream input, Stream output, object options, IMemoryBudget memoryBudget,
        IConversionDiagnosticSink diagnostics)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(memoryBudget);
        ArgumentNullException.ThrowIfNull(diagnostics);
        if (!input.CanRead) { throw new ArgumentException("The input must be readable.", nameof(input)); }
        if (!output.CanWrite) { throw new ArgumentException("The output must be writable.", nameof(output)); }
        if (ReferenceEquals(input, output)) { throw new ArgumentException("Input and output must be distinct streams.", nameof(output)); }
    }

    public static void ValidatePositions(Stream input, Stream output, ConversionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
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
    }
}
