using Lokad.OdsOox;
using Lokad.OdsOox.Examples;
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
    case [var command, var input, var output, var policy] when command is "convert-ods" or "convert-odt" && policy is "strict" or "lossy":
        await using (var source = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous))
        await using (var destination = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
        using (var budget = new ExampleMemoryScope())
        {
            var handling = policy == "strict" ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
            try
            {
                if (command == "convert-ods")
                {
                    await SpreadsheetConverter.ConvertAsync(source, destination, new(handling), budget, new ConsoleDiagnostics(), CancellationToken.None);
                }
                else
                {
                    await TextDocumentConverter.ConvertAsync(source, destination, new(handling), budget, new ConsoleDiagnostics(), CancellationToken.None);
                }
            }
            catch (ConversionException) { return 1; }
            finally
            {
                if (budget.LiveBytes != 0) { throw new InvalidOperationException("Conversion retained a reservation."); }
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                OutputBytes = destination.Length, MemoryMode = "unbounded example host",
                EstimatedPeakBytes = budget.PeakBytes
            }, json));
        }
        return 0;
    default:
        Console.Error.WriteLine("create <content.xml> <output.ods|odt> | compare <left> <right> | validate <xlsx|docx> | package-docs <nupkg> | installed-prepare <catalog> <repository> <consumer> | installed-verify <catalog> <repository> <consumer> <output> <framework> <nupkg> | semantic <xlsx|docx> <expectations.json> <fixture> | list-labels <docx> | fields <docx> | revisions <docx> [story-part] | producer <corpus.json> <new-output-directory> | convert-ods <ods> <new-xlsx> <strict|lossy> | convert-odt <odt> <new-docx> <strict|lossy>");
        return 2;
}

sealed class ConsoleDiagnostics : IConversionDiagnosticSink
{
    public void Report(ConversionDiagnostic diagnostic) => Console.Error.WriteLine(JsonSerializer.Serialize(diagnostic));
}
