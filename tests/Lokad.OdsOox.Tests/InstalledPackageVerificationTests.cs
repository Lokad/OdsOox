using System.IO.Compression;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using Lokad.OdsOox.PackageVerification;

namespace Lokad.OdsOox.Tests;

public sealed class InstalledPackageVerificationTests(InstalledReceiptFixture fixture) : IClassFixture<InstalledReceiptFixture>
{
    [Fact]
    public void CatalogReferencesExistingSourcesAndIndependentIntents()
    {
        var catalog = FixtureCatalog.Read(Path.Combine(AppContext.BaseDirectory, "consumer-fixtures.json"));
        Assert.Equal(["ods", "odt"], catalog.Select(c => c.Family).Distinct().Order(StringComparer.Ordinal));
        foreach (var entry in catalog)
        {
            Assert.StartsWith("tests/fixtures/", entry.Source);
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, entry.Source["tests/".Length..])));
            using var intent = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, entry.Expectations["tests/".Length..])));
            var family = intent.RootElement.GetProperty(entry.Family == "ods" ? "spreadsheets" : "documents");
            Assert.All(entry.Intents, name => Assert.True(family.TryGetProperty(name, out _), entry.Name + "/" + name));
        }
    }

    [Fact]
    public void ReceiptOrderDoesNotChangeSetIdentity()
    {
        using var copy = fixture.Copy();
        copy.WriteRun(copy.ReadRun() with { Fixtures = copy.ReadRun().Fixtures.Reverse().ToArray() });
        Assert.Empty(copy.Verify());
        Assert.True(File.Exists(Path.Combine(copy.Output, "qualified.json")));
    }

    [Theory]
    [InlineData("omitted", "Exercised and catalog")]
    [InlineData("duplicate", "Exercised and catalog")]
    [InlineData("extra-output", "Output and catalog")]
    [InlineData("wrong-framework", "executed framework")]
    [InlineData("wrong-input", "input identity")]
    [InlineData("missing-copy", "Copied and catalog")]
    [InlineData("stale-output", "output identity")]
    [InlineData("semantic-output", "text/whitespace")]
    [InlineData("wrong-asset", "exact package asset")]
    [InlineData("no-ownership", "ownership")]
    [InlineData("no-buffered-ownership", "buffered ownership")]
    [InlineData("wrong-buffered-hash", "buffered output identity")]
    [InlineData("wrong-buffered-length", "buffered output identity")]
    [InlineData("unexpected-loss", "verified diagnostic")]
    [InlineData("changed-catalog", "catalog copy")]
    [InlineData("changed-source", "source identity")]
    public void IncompleteStaleOrIncorrectEvidenceCannotQualify(string mutation, string expectedError)
    {
        using var copy = fixture.Copy();
        var run = copy.ReadRun();
        var first = run.Fixtures[0];
        var input = Path.Combine(copy.Installed, "fixtures", "sheet.ods");
        var output = Path.Combine(copy.Output, "sheet.xlsx");
        switch (mutation)
        {
            case "omitted": run = run with { Fixtures = run.Fixtures[1..] }; break;
            case "duplicate": run = run with { Fixtures = [.. run.Fixtures, first] }; break;
            case "extra-output": File.WriteAllBytes(Path.Combine(copy.Output, "extra.xlsx"), []); break;
            case "wrong-framework": run = run with { Framework = "wrong" }; break;
            case "wrong-input": File.WriteAllBytes(input, [1, 2, 3]); break;
            case "missing-copy": File.Delete(input); break;
            case "stale-output": File.WriteAllBytes(output, [1, 2, 3]); break;
            case "semantic-output":
                using (var zip = ZipFile.Open(output, ZipArchiveMode.Update))
                {
                    var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
                    xml.Descendants(SpreadsheetPrintTests.S + "t").Single().Value = "Changed";
                    zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete();
                    using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
                    using var writer = XmlWriter.Create(stream, new() { NewLineHandling = NewLineHandling.Entitize });
                    xml.Save(writer);
                }
                Assert.Empty(TargetValidation.Validate(output));
                run = run with { Fixtures = [first with { OutputSha256 = FixtureCatalog.Hash(output), OutputBytes = new FileInfo(output).Length }, .. run.Fixtures[1..]] };
                break;
            case "wrong-asset": run = run with { RuntimeAssemblySha256 = "wrong" }; break;
            case "no-ownership": run = run with { Fixtures = [first with { BorrowedOwnershipVerified = false }, .. run.Fixtures[1..]] }; break;
            case "no-buffered-ownership": run = run with { Fixtures = [first with { BufferedOwnershipVerified = false }, .. run.Fixtures[1..]] }; break;
            case "wrong-buffered-hash": run = run with { Fixtures = [first with { BufferedOutputSha256 = "wrong" }, .. run.Fixtures[1..]] }; break;
            case "wrong-buffered-length": run = run with { Fixtures = [first with { BufferedOutputBytes = first.OutputBytes + 1 }, .. run.Fixtures[1..]] }; break;
            case "unexpected-loss": run = run with { Fixtures = [first with { VerifiedLoss = new("content.xml", "Unexpected loss.") }, .. run.Fixtures[1..]] }; break;
            case "changed-catalog": File.AppendAllText(Path.Combine(copy.Installed, "fixtures.json"), " "); break;
            case "changed-source": File.WriteAllBytes(Path.Combine(copy.Repository, "input.ods"), [1, 2, 3]); break;
            default: throw new ArgumentException("Unknown mutation.", nameof(mutation));
        }
        copy.WriteRun(run);
        Assert.Contains(copy.Verify(), error => error.Contains(expectedError, StringComparison.OrdinalIgnoreCase));
        Assert.False(File.Exists(Path.Combine(copy.Output, "qualified.json")));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("null-record")]
    [InlineData("duplicate")]
    [InlineData("unknown-field")]
    [InlineData("wrong-family")]
    [InlineData("wrong-source-family")]
    [InlineData("no-intent")]
    public void MalformedCatalogsFailBeforeFixturePreparation(string mutation)
    {
        using var copy = fixture.Copy();
        var entries = FixtureCatalog.Read(copy.Catalog);
        var text = mutation switch
        {
            "empty" => "[]",
            "null-record" => "[null]",
            "duplicate" => JsonSerializer.Serialize(new[] { entries[0], entries[0] }, FixtureCatalog.Json),
            "unknown-field" => File.ReadAllText(copy.Catalog).Replace("\"name\":", "\"typo\": 1, \"name\":", StringComparison.Ordinal),
            "wrong-family" => JsonSerializer.Serialize(new[] { entries[0] with { Family = "docx" } }, FixtureCatalog.Json),
            "wrong-source-family" => JsonSerializer.Serialize(new[] { entries[0] with { Family = "odt" } }, FixtureCatalog.Json),
            "no-intent" => JsonSerializer.Serialize(new[] { entries[0] with { Intents = [] } }, FixtureCatalog.Json),
            _ => throw new ArgumentException("Unknown mutation.", nameof(mutation))
        };
        File.WriteAllText(copy.Catalog, text);
        var error = Record.Exception(() => FixtureCatalog.Read(copy.Catalog));
        Assert.True(error is InvalidDataException or JsonException, error?.ToString());
    }

    [Theory]
    [InlineData("wrap", "wrapping")]
    [InlineData("height", "row sizing")]
    [InlineData("source-scalar", "source scalar")]
    public void NativeContractsCannotBeHiddenByUnchangedValues(string mutation, string expectedError)
    {
        using var copy = fixture.Copy();
        var name = mutation == "source-scalar" ? "date" : "sheet";
        var output = Path.Combine(copy.Output, name + ".xlsx");
        using (var zip = ZipFile.Open(output, ZipArchiveMode.Update))
        {
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var part = mutation == "wrap" ? "xl/styles.xml" : "xl/worksheets/sheet1.xml";
            var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            if (mutation == "wrap") { xml.Descendants(s + "alignment").Single(e => (string?)e.Attribute("wrapText") == "1").SetAttributeValue("wrapText", "0"); }
            else if (mutation == "height")
            {
                var row = xml.Descendants(s + "row").Single();
                row.SetAttributeValue("ht", "20");
                row.SetAttributeValue("customHeight", "1");
            }
            else { xml.Descendants(s + "extLst").Single().Remove(); }
            zip.GetEntry(part)?.Delete();
            using var stream = zip.CreateEntry(part).Open();
            xml.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(output));
        var expected = Path.Combine(copy.Repository, "expectations.json");
        Assert.Empty(ContentExpectations.Check(output, expected, name));
        var intent = mutation == "wrap" ? "sheet-wrap" : name;
        Assert.Contains(ContentExpectations.CheckNative(output, expected, intent), error => error.Contains(expectedError, StringComparison.OrdinalIgnoreCase));
        var run = copy.ReadRun();
        copy.WriteRun(run with { Fixtures = run.Fixtures.Select(f => f.Name == name
            ? f with { OutputSha256 = FixtureCatalog.Hash(output), OutputBytes = new FileInfo(output).Length } : f).ToArray() });
        Assert.Contains(copy.Verify(), error => error.StartsWith($"{name}/{intent}: ", StringComparison.Ordinal)
            && error.Contains(expectedError, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RecalculationIntentRequiresTheLoadFlag()
    {
        using var copy = fixture.Copy();
        var output = Path.Combine(copy.Output, "sheet.xlsx");
        using (var zip = ZipFile.Open(output, ZipArchiveMode.Update))
        {
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var root = xml.Root ?? throw new InvalidDataException("Missing workbook.");
            root.Element(s + "calcPr")?.Remove();
            root.Add(new XElement(s + "calcPr", new XAttribute("calcMode", "auto")));
            zip.GetEntry("xl/workbook.xml")?.Delete();
            using var stream = zip.CreateEntry("xl/workbook.xml").Open();
            xml.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(output));
        var path = Path.Combine(copy.Repository, "expectations.json");
        var expected = JsonNode.Parse(File.ReadAllBytes(path)) ?? throw new InvalidDataException("Missing intent.");
        var intent = expected["spreadsheets"]?["sheet"] ?? throw new InvalidDataException("Missing sheet intent.");
        intent["calculateOnLoad"] = true;
        File.WriteAllText(path, expected.ToJsonString());
        Assert.Contains(ContentExpectations.Check(output, path, "sheet"), error => error.Contains("recalculation", StringComparison.Ordinal));
    }
}

// Immutable bytes qualify receipt checks. Actual installed API execution is exercised by verify-package.ps1.
public sealed class InstalledReceiptFixture : IAsyncLifetime
{
    private readonly string baseline = Path.Combine(Path.GetTempPath(), "OdsOox-catalog-test-" + Guid.NewGuid().ToString("N"));
    private Dictionary<string, byte[]> snapshot = [];
    private string framework = "";

    public async Task InitializeAsync()
    {
        var repository = Path.Combine(baseline, "repository");
        var consumer = Path.Combine(baseline, "consumer");
        Directory.CreateDirectory(repository);
        Directory.CreateDirectory(consumer);
        using (var source = SpreadsheetConversionTests.Package("<table:table table:name=\"Sheet\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>Keep<text:line-break/>Line</text:p></table:table-cell></table:table-row></table:table>"))
        { File.WriteAllBytes(Path.Combine(repository, "input.ods"), source.ToArray()); }
        using (var source = SpreadsheetConversionTests.Package("<table:table table:name=\"Date\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"date\" office:date-value=\"2024-02-29\"/></table:table-row></table:table>"))
        { File.WriteAllBytes(Path.Combine(repository, "date.ods"), source.ToArray()); }
        using (var source = TextDocumentConversionTests.Package("<text:p>Keep</text:p>", "", ""))
        { File.WriteAllBytes(Path.Combine(repository, "input.odt"), source.ToArray()); }
        File.WriteAllText(Path.Combine(repository, "expectations.json"), """
            {"spreadsheets":{
              "sheet":{"sheet":"Sheet","cells":{"A1":{"type":"string","value":"Keep\nLine"}},"native":{"automaticRowHeights":true}},
              "sheet-wrap":{"sheet":"Sheet","cells":{"A1":{"type":"string","value":"Keep\nLine"}},"native":{"cells":{"A1":{"wrap":true}}}},
              "date":{"sheet":"Date","cells":{"A1":{"type":"number","value":"45351"}},"native":{"cells":{"A1":{"sourceType":"date","sourceValue":"2024-02-29"}}}}
            },"documents":{"document":{"paragraphs":["Keep"]}}}
            """);
        var catalog = Path.Combine(repository, "catalog.json");
        PackageFixture[] entries = [new("sheet", "ods", "input.ods", "expectations.json", ["sheet", "sheet-wrap"]), new("document", "odt", "input.odt", "expectations.json", ["document"]),
            new("date", "ods", "date.ods", "expectations.json", ["date"])];
        FixtureCatalog.WriteJson(catalog, entries);
        InstalledPackageVerification.Prepare(catalog, repository, consumer);
        var target = typeof(InstalledReceiptFixture).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName
            ?? throw new InvalidOperationException("Missing framework.");
        framework = "net" + target[(target.LastIndexOf('v') + 1)..];
        var installed = Path.Combine(consumer, "bin", "Release", framework);
        var inputs = Path.Combine(installed, "fixtures");
        var output = Path.Combine(consumer, "results");
        Directory.CreateDirectory(inputs);
        Directory.CreateDirectory(output);
        File.Copy(catalog, Path.Combine(installed, "fixtures.json"));
        var assembly = Path.Combine(installed, "Lokad.OdsOox.dll");
        File.Copy(typeof(SpreadsheetConverter).Assembly.Location, assembly);
        using (var package = ZipFile.Open(Path.Combine(baseline, "runtime.nupkg"), ZipArchiveMode.Create))
        { package.CreateEntryFromFile(assembly, "lib/" + framework + "/Lokad.OdsOox.dll"); }
        var exercised = new List<ExercisedFixture>();
        foreach (var entry in entries)
        {
            var input = Path.Combine(inputs, entry.InputName);
            File.Copy(Path.Combine(consumer, "fixtures", entry.InputName), input);
            using var source = new MemoryStream(File.ReadAllBytes(input), false);
            using var bytes = entry.Family == "ods" ? await SpreadsheetFormulaTests.Convert(source)
                : new MemoryStream(await TextDocumentConversionTests.ConvertBytes(source));
            var destination = Path.Combine(output, entry.OutputName);
            File.WriteAllBytes(destination, bytes.ToArray());
            using var forward = new AsyncOnlyStream(new MemoryStream(File.ReadAllBytes(input), false), false);
            using var buffered = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            if (entry.Family == "ods") { await SpreadsheetConverter.ConvertAsync(forward, buffered, new(UnsupportedContentHandling.Strict, NonSeekableInputHandling.Buffer), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); }
            else { await TextDocumentConverter.ConvertAsync(forward, buffered, new(UnsupportedContentHandling.Strict, NonSeekableInputHandling.Buffer), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); }
            Assert.Equal(bytes.ToArray(), buffered.ToArray()); Assert.Equal(0, budget.Current); Assert.False(forward.Disposed);
            exercised.Add(new(entry.Name, entry.Family, FixtureCatalog.Hash(input), FixtureCatalog.Hash(destination), bytes.Length, true,
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(buffered.ToArray())), buffered.Length, true));
        }
        FixtureCatalog.WriteJson(Path.Combine(output, "receipt.json"), new ConsumerRun(FixtureCatalog.Hash(catalog), target, assembly,
            FixtureCatalog.Hash(assembly), System.Diagnostics.FileVersionInfo.GetVersionInfo(assembly).ProductVersion ?? "", exercised.ToArray()));
        snapshot = Directory.GetFiles(baseline, "*", SearchOption.AllDirectories).ToDictionary(p => Path.GetRelativePath(baseline, p), File.ReadAllBytes);
    }

    public InstalledReceiptCopy Copy()
    {
        var root = Path.Combine(Path.GetTempPath(), "OdsOox-catalog-test-" + Guid.NewGuid().ToString("N"));
        foreach (var file in snapshot)
        {
            var destination = Path.Combine(root, file.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? throw new InvalidOperationException("Missing test directory."));
            File.WriteAllBytes(destination, file.Value);
        }
        var result = new InstalledReceiptCopy(root, framework);
        result.WriteRun(result.ReadRun() with { RuntimeAssembly = Path.Combine(result.Installed, "Lokad.OdsOox.dll") });
        return result;
    }

    public Task DisposeAsync() { InstalledReceiptCopy.DeleteOwned(baseline); return Task.CompletedTask; }
}

public sealed class InstalledReceiptCopy(string root, string framework) : IDisposable
{
    public string Repository => Path.Combine(root, "repository");
    public string Catalog => Path.Combine(Repository, "catalog.json");
    public string Consumer => Path.Combine(root, "consumer");
    public string Output => Path.Combine(Consumer, "results");
    public string Installed => Path.Combine(Consumer, "bin", "Release", framework);
    public ConsumerRun ReadRun() => FixtureCatalog.ReadJson<ConsumerRun>(Path.Combine(Output, "receipt.json"));
    public void WriteRun(ConsumerRun run)
    {
        var path = Path.Combine(Output, "receipt.json");
        File.Delete(path);
        FixtureCatalog.WriteJson(path, run);
    }
    public IReadOnlyList<string> Verify() => InstalledPackageVerification.Verify(Catalog, Repository, Consumer, Output, framework, Path.Combine(root, "runtime.nupkg"));
    public void Dispose() => DeleteOwned(root);
    internal static void DeleteOwned(string root)
    {
        var full = Path.GetFullPath(root);
        if (Path.GetDirectoryName(full) != Path.TrimEndingDirectorySeparator(Path.GetTempPath())
            || !Path.GetFileName(full).StartsWith("OdsOox-catalog-test-", StringComparison.Ordinal))
        { throw new InvalidOperationException("Unexpected test cleanup path."); }
        if (Directory.Exists(full)) { Directory.Delete(full, true); }
    }
}
