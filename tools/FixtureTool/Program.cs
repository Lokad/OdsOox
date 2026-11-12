using Lokad.OdsOox;
using Lokad.OdsOox.Examples;
using Lokad.OdsOox.FixtureTool;
using System.Text.Json;

var json = new JsonSerializerOptions { WriteIndented = true };
switch (args)
{
    case ["create", var source, var output]:
        FixturePackaging.Create(source, output);
        return 0;
    case ["compare", var left, var right]:
        var result = PackageComparison.Compare(left, right);
        Console.WriteLine(JsonSerializer.Serialize(result, json));
        return result.NormalizedEqual ? 0 : 1;
    case ["validate", var path]:
        var errors = TargetValidation.Validate(path);
        Console.WriteLine(JsonSerializer.Serialize(errors, json));
        return errors.Count == 0 ? 0 : 1;
    case ["semantic", var path, var expectations, var fixture]:
        var differences = ContentExpectations.Check(path, expectations, fixture);
        Console.WriteLine(JsonSerializer.Serialize(differences, json));
        return differences.Count == 0 ? 0 : 1;
    case ["convert-ods", var input, var output, var policy] when policy is "strict" or "lossy":
        await using (var source = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous))
        await using (var destination = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
        using (var budget = new ExampleMemoryScope())
        {
            await SpreadsheetConverter.ConvertAsync(source, destination,
                new(policy == "strict" ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy),
                budget, new ConsoleDiagnostics(), CancellationToken.None);
            if (budget.LiveBytes != 0) { throw new InvalidOperationException("Conversion retained a reservation."); }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                OutputBytes = destination.Length, MemoryMode = "unbounded example host",
                EstimatedPeakBytes = budget.PeakBytes
            }, json));
        }
        return 0;
    default:
        Console.Error.WriteLine("create <content.xml> <output.ods|odt> | compare <left> <right> | validate <xlsx|docx> | semantic <xlsx|docx> <expectations.json> <fixture> | convert-ods <ods> <new-xlsx> <strict|lossy>");
        return 2;
}

sealed class ConsoleDiagnostics : IConversionDiagnosticSink
{
    public void Report(ConversionDiagnostic diagnostic) => Console.Error.WriteLine(JsonSerializer.Serialize(diagnostic));
}
