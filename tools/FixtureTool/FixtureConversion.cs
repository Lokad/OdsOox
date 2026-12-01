using Lokad.OdsOox.Examples;

namespace Lokad.OdsOox.FixtureTool;

internal enum FixtureFamily { Spreadsheet, TextDocument }

internal readonly record struct FixtureConversionResult(ConversionFailure? Failure, long OutputBytes, long EstimatedPeakBytes)
{
    public int ExitCode => Failure is null ? 0 : 1;
}

internal static class FixtureConversion
{
    public const string MemoryMode = "unbounded example host";

    public static FileStream OpenSource(string input)
        => new(input, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);

    public static async Task<FixtureConversionResult> RunAsync(Stream source, string output, FixtureFamily family,
        UnsupportedContentHandling handling, IConversionDiagnosticSink diagnostics)
    {
        await using var destination = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous);
        using var budget = new ExampleMemoryScope();
        ConversionFailure? failure = null;
        try
        {
            if (family == FixtureFamily.Spreadsheet)
            {
                await SpreadsheetConverter.ConvertAsync(source, destination, new(handling), budget, diagnostics, CancellationToken.None);
            }
            else
            {
                await TextDocumentConverter.ConvertAsync(source, destination, new(handling), budget, diagnostics, CancellationToken.None);
            }
        }
        catch (ConversionException error) { failure = error.Failure; }
        finally
        {
            if (budget.LiveBytes != 0) { throw new InvalidOperationException("Conversion retained a reservation."); }
        }
        return new(failure, destination.Length, budget.PeakBytes);
    }
}
