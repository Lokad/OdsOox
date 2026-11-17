using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetMedianTests
{
    [Theory]
    [InlineData("MEDIAN()")]
    [InlineData("MEDIAN(;1)")]
    [InlineData("MEDIAN(1;)")]
    [InlineData("MEDIAN(1;;2)")]
    public async Task MissingRequiredSequenceArgumentsFailUnderEitherPolicy(string expression)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(expression); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(255, false)]
    [InlineData(256, false)]
    [InlineData(64, true)]
    [InlineData(65, true)]
    public async Task NativeArgumentAndNestingBoundsUseTheOrdinaryCompiler(int count, bool nested)
    {
        var expression = nested ? string.Concat(Enumerable.Repeat("MEDIAN(", count)) + "1" + new string(')', count)
            : "MEDIAN(" + string.Join(';', Enumerable.Repeat("1", count)) + ")";
        using var input = Source(expression); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        if (count == (nested ? 65 : 256))
        { Assert.Equal(ConversionFailure.UnsupportedInput, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
        else
        {
            await conversion; output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.Equal(expression.Replace(';', ','), Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f")).Value);
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedRangeCallsRefundRefusedOrCanceledAdmissions(bool cancel)
    {
        using var input = Source("MEDIAN([.B1:.D1];MEDIAN(1;2;3);4;5;6)");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Fact]
    public async Task NamedMedianKeepsItsLiveRangeAndOriginalStaleCache()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Median"><table:table-row>
            <table:table-cell table:formula="of:=Middle" office:value-type="float" office:value="987.125"/>
            <table:table-cell office:value-type="float" office:value="9"/>
            <table:table-cell office:value-type="float" office:value="1"/>
            <table:table-cell office:value-type="float" office:value="5"/>
            </table:table-row></table:table>
            <table:named-expressions>
            <table:named-range table:name="Values" table:cell-range-address="$Median.$B$1:.$D$1"/>
            <table:named-expression table:name="Middle" table:expression="of:=MEDIAN(Values)"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName").ToDictionary(n => (string?)n.Attribute("name") ?? "");
            Assert.Equal("MEDIAN(Values)", names["Middle"].Value);
            Assert.Equal("'Median'!$B$1:$D$1", names["Values"].Value);
            var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").Single(n => (string?)n.Attribute("r") == "A1");
            Assert.Equal("Middle", cell.Element(s + "f")?.Value); Assert.Equal("987.125", cell.Element(s + "v")?.Value);
        });
    }

    private static MemoryStream Source(string expression)
        => SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
}

public sealed class MedianFixture() : SemanticFeatureFixture("median.ods.xml", "features/median-expectations.json", ["content", "medians"]);

public sealed class MedianIntentTests(MedianFixture fixture) : IClassFixture<MedianFixture>
{
    [Theory]
    [InlineData("statistic")]
    [InlineData("logical")]
    [InlineData("direct-text")]
    [InlineData("reference-text")]
    [InlineData("error-mask")]
    [InlineData("snapshot")]
    [InlineData("axis")]
    [InlineData("live-sheet")]
    public Task CalculationChangesFailWhileValuesAndCachesSurvive(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S;
            var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var address = mutation switch { "logical" => "H24", "direct-text" => "H23", "reference-text" => "H15", "error-mask" => "H18", _ => "H1" };
            var formula = xml.Descendants(s + "c").Single(n => (string?)n.Attribute("r") == address).Element(s + "f") ?? throw new InvalidDataException();
            var before = formula.Value;
            formula.Value = mutation switch
            {
                "logical" => before.Replace("FALSE()", "TRUE()", StringComparison.Ordinal),
                "direct-text" => before.Replace("\"2\"", "\"20\"", StringComparison.Ordinal),
                "reference-text" => "MEDIAN(B15:F15,\"100\")",
                "error-mask" => "IFERROR(" + before + ",0)",
                "snapshot" => before + "*0+5",
                "axis" => "MEDIAN(B1:G1)",
                _ => "MEDIAN(B1:F1,100,100)"
            };
            Assert.NotEqual(before, formula.Value);
            if (mutation == "live-sheet")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/live.xml", "worksheet", xml); }
            else
            {
                zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output);
            }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "medians"));
    });

    [Fact]
    public Task StoredCacheChangesFailContentWithoutChangingLiveCalculation() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S;
            var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            xml.Descendants(s + "c").Single(n => (string?)n.Attribute("r") == "H1").Element(s + "v")?.SetValue("5");
            zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "medians"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentArithmeticKeepsAllOriginalAndEditedResults() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S;
            var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var formula = xml.Descendants(s + "c").Single(n => (string?)n.Attribute("r") == "H1").Element(s + "f") ?? throw new InvalidDataException();
            formula.Value = "0+(" + formula.Value + ")";
            zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "medians"));
    });
}
