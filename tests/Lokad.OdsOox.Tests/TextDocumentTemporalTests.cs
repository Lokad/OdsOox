using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentTemporalTests
{
    [Fact]
    public async Task AuthoredTemporalFieldsMatchIndependentIntentAcrossStories()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "temporal.odt.xml"), source); using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path => Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "temporal")));
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData("month-minute")]
    [InlineData("year-literal")]
    [InlineData("hour-cycle")]
    [InlineData("cache")]
    [InlineData("lock")]
    [InlineData("language")]
    [InlineData("color")]
    [InlineData("scope")]
    [InlineData("escaping")]
    [InlineData("calendar")]
    public async Task SchemaValidTemporalMutationsFailIndependentIntent(string mutation)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "temporal.odt.xml"), source); using var input = File.OpenRead(source); using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var part = mutation == "scope" ? "word/header1.xml" : "word/document.xml"; var xml = Read(zip, part);
                var codes = xml.Descendants(W + "instrText").ToArray();
                if (mutation == "month-minute") { codes[0].Value = codes[0].Value.Replace("MM", "mm", StringComparison.Ordinal); }
                else if (mutation == "year-literal") { codes[0].Value = codes[0].Value.Replace("yyyy", "'yyyy'", StringComparison.Ordinal); }
                else if (mutation == "hour-cycle") { codes[2].Value = codes[2].Value.Replace("HH", "hh", StringComparison.Ordinal); }
                else if (mutation == "cache") { xml.Descendants(W + "t").Single(t => t.Value == "2000-02-29").Value = "2001-02-28"; }
                else if (mutation == "lock") { xml.Descendants(W + "fldChar").First(f => (string?)f.Attribute(W + "fldLock") == "1").SetAttributeValue(W + "fldLock", "0"); }
                else if (mutation == "language") { codes[1].Parent?.Element(W + "rPr")?.Element(W + "lang")?.SetAttributeValue(W + "val", "en-US"); }
                else if (mutation == "color") { xml.Descendants(W + "t").Single(t => t.Value == "jeudi 29 février 2024").Parent?.Element(W + "rPr")?.Element(W + "color")?.SetAttributeValue(W + "val", "FF0000"); }
                else if (mutation == "scope") { codes[0].Value = "DATE \\@ \"yyyy-MM-dd\""; }
                else if (mutation == "calendar") { codes[0].Value += " \\h"; }
                else { codes[4].Value = codes[4].Value.Replace("\\\"", "\"", StringComparison.Ordinal); }
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
            }
            await Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "temporal")));
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task EquivalentPicturePunctuationAndAdjacentSwitchArgumentPassIntent()
    {
        using var input = Package("<text:p><text:date style:data-style-name=\"D\">2000-02-29</text:date></text:p>", Data("date", "D", IsoDate, ""), "");
        using var intent = System.Text.Json.JsonDocument.Parse("""{"fields":[{"story":"body","paragraph":0,"offset":0,"operation":"DATE","result":"2000-02-29","picture":"yyyy-MM-dd"}]}""");
        using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = Read(zip, "word/document.xml"); xml.Descendants(W + "instrText").Single().Value = " DATE \\@\"yyyy-MM-dd\" ";
            zip.GetEntry("word/document.xml")?.Delete(); using var stream = zip.CreateEntry("word/document.xml").Open(); xml.Save(stream);
        }
        await Inspect(bytes.ToArray(), path => Assert.Empty(FieldExpectations.Check(path, intent.RootElement)));
    }

    internal const string Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    internal static string Data(string kind, string name, string fields, string attributes)
        => "<number:" + kind + "-style xmlns:number=\"" + Number + "\" style:name=\"" + name + "\" " + attributes + ">" + fields + "</number:" + kind + "-style>";
    internal const string IsoDate = "<number:year number:style=\"long\"/><number:text>-</number:text><number:month number:style=\"long\"/><number:text>-</number:text><number:day number:style=\"long\"/>";
    internal const string Clock = "<number:hours number:style=\"long\"/><number:text>:</number:text><number:minutes number:style=\"long\"/><number:text>:</number:text><number:seconds number:style=\"long\"/>";

    [Theory]
    [InlineData("date", "text:date-value=\"2024-02-29\"", "DATE")]
    [InlineData("time", "text:time-value=\"14:05:06\"", "TIME")]
    [InlineData("date", "text:date-value=\"2024-02-29T23:59:59.123456789+05:30\"", "DATE")]
    [InlineData("time", "text:time-value=\"2024-02-29T24:00:00Z\"", "TIME")]
    public async Task FixedTemporalFieldsPreserveLiteralCacheAndLockWithoutClockEvaluation(string kind, string attributes, string operation)
    {
        using var input = Package("<text:p>before <text:" + kind + " text:fixed=\"true\" " + attributes + "> cache  世界 🧮 </text:" + kind + "> after</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var read = DocumentFields.Read(path); Assert.Empty(read.Errors); var field = Assert.Single(read.Values);
            Assert.Equal(operation + " \\* MERGEFORMAT", field.Instruction); Assert.Equal(" cache  世界 🧮 ", field.Result); Assert.True(field.Locked); Assert.False(field.Dirty);
        });
    }

    [Theory]
    [InlineData(false, "HH':'mm':'ss")]
    [InlineData(true, "hh':'mm':'ss' 'AM/PM")]
    public async Task TimeStylesChooseTwelveOrTwentyFourHourPictures(bool amPm, string picture)
    {
        var data = Data("time", "T", Clock + (amPm ? "<number:text> </number:text><number:am-pm/>" : ""), "");
        using var input = Package("<text:p><text:time style:data-style-name=\"T\">14:05:06</text:time></text:p>", data, "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var field = Assert.Single(DocumentFields.Read(path).Values); Assert.Equal("TIME \\@ \"" + picture + "\" \\* MERGEFORMAT", field.Instruction); Assert.False(field.Locked); Assert.True(field.Dirty);
        });
    }

    [Fact]
    public async Task ScopedDatePicturesApplyLocaleAndColorOnlyInsideTheField()
    {
        var data = Data("date", "D", "<style:text-properties fo:color=\"#2244AA\"/><number:day number:style=\"long\"/><number:text> </number:text><number:month number:textual=\"true\" number:style=\"long\"/><number:text> </number:text><number:year number:style=\"long\"/>", "number:language=\"fr\" number:country=\"FR\"");
        using var input = Package("<text:p><text:date style:data-style-name=\"D\" text:fixed=\"true\">29 février 2024</text:date> tail</text:p>", data, "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var xml = Read(zip, "word/document.xml");
            Assert.Equal("DATE \\@ \"dd' 'MMMM' 'yyyy\" \\* MERGEFORMAT", Assert.Single(DocumentFields.Read(path).Values).Instruction);
            var field = xml.Descendants(W + "t").Single(t => t.Value == "29 février 2024").Parent;
            Assert.Equal("fr-FR", (string?)field?.Element(W + "rPr")?.Element(W + "lang")?.Attribute(W + "val"));
            Assert.Equal("2244AA", (string?)field?.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
            Assert.Null(xml.Descendants(W + "t").Single(t => t.Value.EndsWith("tail", StringComparison.Ordinal)).Parent?.Element(W + "rPr")?.Element(W + "lang"));
        });
    }

    [Fact]
    public async Task ContentAndHeaderDataStylesWithTheSameNameRemainInTheirOwnScopes()
    {
        var content = TextDocumentHeaderFooterTests.BodyStyles + Data("date", "D", IsoDate, "");
        var named = TextDocumentHeaderFooterTests.Styles("<style:header><text:p><text:date style:data-style-name=\"D\" text:fixed=\"true\">February 2024</text:date></text:p></style:header>", Data("date", "D", "<number:month number:textual=\"true\" number:style=\"long\"/><number:text> </number:text><number:year number:style=\"long\"/>", ""), "");
        using var input = Package("<text:p text:style-name=\"A\"><text:date style:data-style-name=\"D\" text:fixed=\"true\">2024-02-29</text:date></text:p>", content, named);
        await Inspect(await ConvertBytes(input), path => Assert.Equal(new[] { "DATE \\@ \"yyyy'-'MM'-'dd\" \\* MERGEFORMAT", "DATE \\@ \"MMMM' 'yyyy\" \\* MERGEFORMAT" }, DocumentFields.Read(path).Values.Select(f => f.Instruction)));
    }

    [Theory]
    [InlineData("text:date-value=\"2023-02-29\"", "date")]
    [InlineData("text:date-value=\"0000-01-01\"", "date")]
    [InlineData("text:time-value=\"25:00:00\"", "time")]
    [InlineData("text:time-value=\"24:00:00.1\"", "time")]
    [InlineData("text:time-value=\"12:00:00+14:01\"", "time")]
    [InlineData("text:date-adjust=\"P1D1D\"", "date")]
    [InlineData("text:time-adjust=\"PT\"", "time")]
    public async Task MalformedTemporalValuesAndAdjustmentsFailWithCleanup(string attributes, string kind)
    { using var input = Package("<text:p><text:" + kind + " " + attributes + ">cached</text:" + kind + "></text:p>", "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("date", "P0D")]
    [InlineData("time", "-PT00H00M00.000S")]
    public async Task ZeroAdjustmentsRetainLiveFields(string kind, string adjustment)
    {
        using var input = Package("<text:p><text:" + kind + " text:" + kind + "-adjust=\"" + adjustment + "\">cached</text:" + kind + "></text:p>", "", "");
        await Inspect(await ConvertBytes(input), path => Assert.Single(DocumentFields.Read(path).Values));
    }

    [Theory]
    [InlineData("<number:seconds number:decimal-places=\"3\"/>", "")]
    [InlineData("<number:year number:calendar=\"hijri\"/>", "")]
    [InlineData("<number:year/>", "number:automatic-order=\"true\"")]
    [InlineData("<style:map style:condition=\"value()&gt;0\" style:apply-style-name=\"Other\"/>", "")]
    [InlineData("<number:text>L'année </number:text><number:year/>", "")]
    [InlineData("<number:month number:possessive-form=\"true\"/>", "")]
    public async Task UnmappedTemporalStyleRequiresLossPermissionAndRetainsCache(string fields, string attributes)
    {
        using var input = Package("<text:p><text:date style:data-style-name=\"D\"> cached  value </text:date></text:p>", Data("date", "D", fields, attributes), "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => { Assert.Empty(DocumentFields.Read(path).Values); using var zip = ZipFile.OpenRead(path); Assert.Equal(" cached  value ", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException())); });
    }

    [Fact]
    public async Task NonzeroAdjustmentRetainsOnlyDiagnosedCachedDisplay()
    {
        using var input = Package("<text:p><text:date text:date-adjust=\"P1M\">shifted</text:date></text:p>", "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task MissingDuplicateAndWrongScopeDataStylesAreInvalid()
    {
        using var missing = Package("<text:p><text:date style:data-style-name=\"Missing\">cached</text:date></text:p>", "", ""); await TextDocumentTableEdgeTests.Reject(missing, ConversionFailure.InvalidInput);
        var definition = Data("date", "D", IsoDate, ""); using var duplicate = Package("<text:p/>", definition + definition, ""); await TextDocumentTableEdgeTests.Reject(duplicate, ConversionFailure.InvalidInput);
        using var wrong = Package("<text:p><text:date style:data-style-name=\"D\">cached</text:date></text:p>", "", "<office:automatic-styles>" + definition + "</office:automatic-styles>"); await TextDocumentTableEdgeTests.Reject(wrong, ConversionFailure.InvalidInput);
    }
}
