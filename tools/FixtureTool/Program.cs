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
    default:
        Console.Error.WriteLine("create <content.xml> <output.ods|odt> | compare <left> <right> | validate <xlsx|docx> | semantic <xlsx|docx> <expectations.json> <fixture>");
        return 2;
}
