using Lokad.OdsOox;
using Lokad.OdsOox.FixtureTool;
using System.Text.Json;
using System.Text.Json.Serialization;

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
    case ["package-docs", var packagePath]:
        var documentationErrors = PackageDocumentation.Check(packagePath);
        Console.WriteLine(JsonSerializer.Serialize(documentationErrors, json));
        return documentationErrors.Count == 0 ? 0 : 1;
    case ["package-symbols", var packagePath, var symbolsPath]:
        var symbolErrors = PackageSymbols.Check(packagePath, symbolsPath);
        Console.WriteLine(JsonSerializer.Serialize(symbolErrors, json));
        return symbolErrors.Count == 0 ? 0 : 1;
    case ["installed-prepare", var catalog, var repository, var consumer]:
        var prepared = InstalledPackageVerification.Prepare(catalog, repository, consumer);
        Console.WriteLine(JsonSerializer.Serialize(new { Fixtures = prepared.Fixtures.Length, prepared.CatalogSha256 }, json));
        return 0;
    case ["installed-verify", var catalog, var repository, var consumer, var output, var framework, var packagePath]:
        var installedErrors = InstalledPackageVerification.Verify(catalog, repository, consumer, output, framework, packagePath);
        Console.WriteLine(JsonSerializer.Serialize(installedErrors, json));
        return installedErrors.Count == 0 ? 0 : 1;
    case ["semantic", var path, var expectations, var fixture]:
        var differences = ContentExpectations.Check(path, expectations, fixture);
        Console.WriteLine(JsonSerializer.Serialize(differences, json));
        return differences.Count == 0 ? 0 : 1;
    case ["list-labels", var path]:
        Console.WriteLine(JsonSerializer.Serialize(DocumentNumbering.Labels(path), json));
        return 0;
    case ["fields", var path]:
        var fields = DocumentFields.Read(path);
        Console.WriteLine(JsonSerializer.Serialize(fields, json));
        return fields.Errors.Count == 0 ? 0 : 1;
    case ["revisions", var path]:
        var history = DocumentRevisionHistory.Read(path);
        Console.WriteLine(JsonSerializer.Serialize(history, json));
        return history.Errors.Count == 0 ? 0 : 1;
    case ["revisions", var path, var story]:
        var storyHistory = DocumentRevisionHistory.Read(path, story);
        Console.WriteLine(JsonSerializer.Serialize(storyHistory, json));
        return storyHistory.Errors.Count == 0 ? 0 : 1;
    case ["producer", var manifestPath, var outputDirectory]:
        var observations = await ProducerCorpus.StudyAsync(manifestPath, outputDirectory);
        var producerJson = new JsonSerializerOptions(json);
        producerJson.Converters.Add(new JsonStringEnumConverter());
        var producerReport = JsonSerializer.Serialize(new { ProducerCorpus.RuntimeVersion, Cases = observations }, producerJson);
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "report.json"), producerReport + "\n");
        Console.WriteLine(producerReport);
        return observations.All(observation => observation.Qualified) ? 0 : 1;
    case ["replay-batch", var replayManifest, var replayOutput]:
        return await FixtureReplay.RunAsync(replayManifest, replayOutput, null, Console.Out, Console.Error, json);
    case ["replay-proposal", var replayManifest, var replayOutput, var evidenceRoot]:
        return await FixtureReplay.RunAsync(replayManifest, replayOutput, evidenceRoot, Console.Out, Console.Error, json);
    case [var command, var input, var output, var policy] when command is "convert-ods" or "convert-odt" && policy is "strict" or "lossy":
    {
        var family = command == "convert-ods" ? FixtureFamily.Spreadsheet : FixtureFamily.TextDocument;
        var handling = policy == "strict" ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
        await using var conversionSource = FixtureConversion.OpenSource(input);
        var conversion = await FixtureConversion.RunAsync(conversionSource, output, family, handling, new ConsoleDiagnostics());
        if (conversion.Failure is null)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                conversion.OutputBytes, MemoryMode = FixtureConversion.MemoryMode, conversion.EstimatedPeakBytes
            }, json));
        }
        return conversion.ExitCode;
    }
    default:
        Console.Error.WriteLine("create <content.xml> <output.ods|odt> | compare <left> <right> | validate <xlsx|docx> | package-docs <nupkg> | package-symbols <nupkg> <snupkg> | installed-prepare <catalog> <repository> <consumer> | installed-verify <catalog> <repository> <consumer> <output> <framework> <nupkg> | semantic <xlsx|docx> <expectations.json> <fixture> | list-labels <docx> | fields <docx> | revisions <docx> [story-part] | producer <corpus.json> <new-output-directory> | convert-ods <ods> <new-xlsx> <strict|lossy> | convert-odt <odt> <new-docx> <strict|lossy> | replay-batch <cases.json> <new-output-directory>");
        Console.Error.WriteLine("Replay cases form a JSON array with Source (relative to the manifest or absolute), Output (a unique file name using ASCII letters, digits, periods, hyphens or underscores), Policy (strict or lossy), and optional ExpectedFailure (a ConversionFailure name). The JSON report is written to standard output.");
        Console.Error.WriteLine("replay-proposal <cases.json> <new-output-directory> <evidence-root> runs paired strict and lossy cases and writes a proposal plus any strict refusal witnesses. The lossy case uses the strict filename with -lossy before the extension. Inputs and outputs are relative to the evidence root in the generated proposal.");
        return 2;
}

sealed class ConsoleDiagnostics : IConversionDiagnosticSink
{
    public void Report(ConversionDiagnostic diagnostic) => Console.Error.WriteLine(JsonSerializer.Serialize(diagnostic));
}
