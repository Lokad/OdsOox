using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetNumberLocaleFixture() : SemanticFeatureFixture("number-locales.ods.xml", "features/number-locales-expectations.json",
    ["en-US-content", "en-US-locales", "en-US-fractions", "en-GB-content", "en-GB-locales", "en-GB-fractions",
     "fr-FR-content", "fr-FR-locales", "fr-FR-fractions", "de-DE-content", "de-DE-locales", "de-DE-fractions"]) { }

public sealed class RegionalFormatsFixture() : SemanticFeatureFixture("regional-formats.ods.xml",
    "features/regional-formats-expectations.json", ["content", "locales", "fractions"]) { }

public sealed class SpreadsheetRegionalFormatTests(RegionalFormatsFixture fixture) : IClassFixture<RegionalFormatsFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("locales")]
    [InlineData("norwegian")]
    [InlineData("swedish")]
    [InlineData("chinese")]
    [InlineData("korean")]
    [InlineData("austrian")]
    [InlineData("canadian-french")]
    [InlineData("swiss-italian")]
    [InlineData("belgian-dutch")]
    [InlineData("fractions")]
    [InlineData("content")]
    public Task RegionalFormatAndValueChecksAreIndependent(string intent) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            const string styles = "xl/styles.xml";
            var part = intent == "content" ? sheet : styles;
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            if (intent == "content")
            {
                var cell = document.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "D8");
                cell.SetElementValue(S + "v", "2.625");
            }
            else
            {
                var (source, replacement) = intent switch
                {
                    "norwegian" => ("[$-414]", "[$-814]"),
                    "swedish" => ("[$-81D]", "[$-41D]"),
                    "chinese" => ("[$-804]", "[$-404]"),
                    "korean" => ("[$-412]", "[$-411]"),
                    "austrian" => ("[$-C07]", "[$-407]"),
                    "canadian-french" => ("[$-C0C]", "[$-40C]"),
                    "swiss-italian" => ("[$-810]", "[$-410]"),
                    "belgian-dutch" => ("[$-813]", "[$-413]"),
                    _ => ("[$-416]", "[$-816]")
                };
                var code = document.Descendants(S + "numFmt").Single(node => Code(node).StartsWith(source, StringComparison.Ordinal) && Code(node).EndsWith("/16", StringComparison.Ordinal));
                var original = Code(code);
                var updated = intent == "fractions" ? original[..^2] + "8" : original.Replace(source, replacement, StringComparison.Ordinal);
                code.SetAttributeValue("formatCode", updated);
            }
            zip.GetEntry(part)?.Delete();
            using var stream = zip.CreateEntry(part).Open();
            document.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path));
        var affected = intent is "content" or "fractions" ? intent : "locales";
        foreach (var name in new[] { "content", "locales", "fractions" })
        {
            var differences = ContentExpectations.Check(path, expected, name);
            if (name == affected) { Assert.Single(differences); }
            else { Assert.Empty(differences); }
        }

        static string Code(XElement node) => (string?)node.Attribute("formatCode") ?? "";
    });
}

public sealed class SpreadsheetNumberLocaleTests(SpreadsheetNumberLocaleFixture fixture) : IClassFixture<SpreadsheetNumberLocaleFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("locale")] [InlineData("literal")] [InlineData("escaped")] [InlineData("apply")]
    [InlineData("binding")] [InlineData("live-style")] [InlineData("live-sheet")] [InlineData("live-workbook")]
    public Task LocaleChangesFailTheirIndependentIntentWithoutChangingValues(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using var file = new MemoryStream();
        file.Write(File.ReadAllBytes(path)); file.Position = 0;
        {
            if (mutation == "live-style") { NativeDocumentMutation.RedirectSpreadsheet(file, "styles.xml", "selected-styles.xml", "styles"); }
            if (mutation == "live-sheet") { NativeDocumentMutation.RedirectRelatedPart(file, "xl/workbook.xml", "xl/worksheets/sheet3.xml", "xl/worksheets/selected.xml", "worksheet"); }
            if (mutation == "live-workbook") { NativeDocumentMutation.RedirectSpreadsheet(file, "workbook.xml", "selected-workbook.xml", "officeDocument"); }
            using var zip = new ZipArchive(file, ZipArchiveMode.Update, true);
            var part = mutation == "live-style" ? "xl/selected-styles.xml" : "xl/styles.xml";
            var sheetPart = mutation == "live-sheet" ? "xl/worksheets/selected.xml" : "xl/worksheets/sheet3.xml";
            var styles = Read(zip, part); var sheet = Read(zip, sheetPart);
            var cell = sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "B1");
            var format = styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0) ?? throw new InvalidDataException();
            if (mutation == "apply") { format.SetAttributeValue("applyNumberFormat", "0"); }
            else if (mutation == "binding") { cell.SetAttributeValue("s", "0"); }
            else
            {
                var picture = styles.Descendants(S + "numFmt").Single(n => (string?)n.Attribute("numFmtId") == (string?)format.Attribute("numFmtId"));
                var code = (string?)picture.Attribute("formatCode") ?? "";
                picture.SetAttributeValue("formatCode", code.Replace("[$-40C]", mutation switch { "literal" => "\"[$-40C]\"", "escaped" => "\\[$-40C]", _ => "[$-409]" }, StringComparison.Ordinal));
            }
            Write(zip, part, styles); Write(zip, sheetPart, sheet);
        }
        File.WriteAllBytes(path, file.ToArray());
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "fr-FR-content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "fr-FR-locales"));
        Assert.Empty(ContentExpectations.Check(path, expected, "de-DE-locales"));
    });

    [Fact]
    public Task NumericChangesFailValuesWithoutChangingTheDeclaredLocale() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet3.xml"; var sheet = Read(zip, part);
            sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "B3").Element(S + "v")?.SetValue("2345.6789"); Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "fr-FR-content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "fr-FR-locales"));
    });

    [Theory]
    [InlineData("hex")] [InlineData("parent")] [InlineData("row")]
    public Task EquivalentLocaleDeclarationsAndStyleBindingsPass(string equivalent) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml"; var styles = Read(zip, part); var sheet = Read(zip, "xl/worksheets/sheet3.xml");
            if (equivalent == "hex")
            {
                foreach (var picture in styles.Descendants(S + "numFmt"))
                { picture.SetAttributeValue("formatCode", ((string?)picture.Attribute("formatCode") ?? "").Replace("[$-40C]", "[$-0000040c]", StringComparison.Ordinal)); }
            }
            else
            {
                var cell = sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "B1"); var index = (int?)cell.Attribute("s") ?? 0;
                if (equivalent == "row")
                { cell.Attribute("s")?.Remove(); cell.Parent?.SetAttributeValue("s", index); cell.Parent?.SetAttributeValue("customFormat", "1"); }
                else
                {
                    var format = styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt(index) ?? throw new InvalidDataException();
                    var parents = styles.Root?.Element(S + "cellStyleXfs") ?? throw new InvalidDataException();
                    var parent = new XElement(parents.Elements().First()); parent.SetAttributeValue("numFmtId", (string?)format.Attribute("numFmtId"));
                    format.SetAttributeValue("xfId", parents.Elements().Count()); format.SetAttributeValue("applyNumberFormat", "0"); parents.Add(parent); parents.SetAttributeValue("count", parents.Elements().Count());
                }
            }
            Write(zip, part, styles); Write(zip, "xl/worksheets/sheet3.xml", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "fr-FR-content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "fr-FR-locales"));
    });

    [Theory]
    [InlineData("fr", null)] [InlineData(null, "FR")] [InlineData("fr", "DZ")]
    [InlineData("de", "BE")] [InlineData("en", "FR")]
    [InlineData("nb", "SE")] [InlineData("sv", null)] [InlineData("nn", null)]
    [InlineData("zh", null)] [InlineData("ko", "CN")] [InlineData("en", "HK")]
    public async Task UnknownAndIncompleteNewLocalesStillRequireDiagnosedLoss(string? language, string? country)
    {
        var locale = (language is null ? "" : " number:language=\"" + language + "\"") + (country is null ? "" : " number:country=\"" + country + "\"");
        foreach (var currency in new[] { false, true })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                var definition = currency ? "<number:currency-style style:name=\"N\"><number:currency-symbol" + locale + ">€</number:currency-symbol><number:number number:decimal-places=\"2\"/></number:currency-style>"
                    : "<number:number-style style:name=\"N\"" + locale + "><number:number number:decimal-places=\"2\"/></number:number-style>";
                using var input = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + definition + "</office:automatic-styles>", "<table:table table:name=\"Unused\"><table:table-row><table:table-cell office:value-type=\"float\" office:value=\"1234.5678\"/></table:table-row></table:table>");
                using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
                if (policy == UnsupportedContentHandling.Strict)
                {
                    var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
                    Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
                }
                else
                {
                    await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
                    using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                    Assert.Equal("1234.5678", Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v").Single().Value);
                }
                Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Fact]
    public async Task NumberLocalesUseTheExistingAdmissionAndCancellationLifecycle()
    {
        var source = await FeatureFixtureSource.CreateAsync("number-locales.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output); }
}
