using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetDispersionTests
{
    private static readonly string[] Functions = ["STDEV", "STDEVP", "VAR", "VARP", "AVEDEV", "DEVSQ", "SKEW", "SKEWP", "KURT",
        "AVERAGEA", "MINA", "MAXA", "STDEVA", "STDEVPA", "VARA", "VARPA"];

    [Theory]
    [InlineData("STDEV")]
    [InlineData("STDEVP")]
    [InlineData("VAR")]
    [InlineData("VARP")]
    [InlineData("AVEDEV")]
    [InlineData("DEVSQ")]
    [InlineData("SKEW")]
    [InlineData("SKEWP")]
    [InlineData("KURT")]
    [InlineData("AVERAGEA")]
    [InlineData("VARPA")]
    public async Task RequiredSequenceArgumentsCannotBeEmpty(string function)
    {
        foreach (var arguments in new[] { "", ";1", "1;", "1;;2" })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(function + "(" + arguments + ")"); using var output = new MemoryStream();
                using var budget = new TrackingBudget(8 * 1024 * 1024);
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                    new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData(255, false)]
    [InlineData(256, false)]
    [InlineData(64, true)]
    [InlineData(65, true)]
    public async Task AllStatisticsShareNativeArgumentAndNestingBounds(int count, bool nested)
    {
        foreach (var function in Functions)
        {
            var expression = nested ? string.Concat(Enumerable.Repeat(function + "(", count)) + "1" + new string(')', count)
                : function + "(" + string.Join(';', Enumerable.Repeat("1", count)) + ")";
            using var input = Source(expression); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var operation = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            if (count == (nested ? 65 : 256))
            { Assert.Equal(ConversionFailure.UnsupportedInput, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
            else
            {
                await operation; output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                var expected = expression.Replace(';', ',').Replace("SKEWP(", "_xlfn.SKEW.P(", StringComparison.Ordinal);
                Assert.Equal(expected, Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f")).Value);
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedStatisticsRefundRefusedAndCanceledAdmissions(bool cancel)
    {
        using var input = Source("STDEV([.B1:.D1];STDEVP(1;2);VAR(1;2);VARP(1;2);AVEDEV(1;2);DEVSQ(1;2))");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Fact]
    public async Task NamedStatisticsKeepBindingsAndStaleCaches()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Statistics"><table:table-row>
            <table:table-cell table:formula="of:=Spread" office:value-type="float" office:value="987.125"/>
            <table:table-cell office:value-type="float" office:value="9"/>
            <table:table-cell office:value-type="float" office:value="1"/>
            <table:table-cell office:value-type="float" office:value="5"/>
            </table:table-row></table:table>
            <table:named-expressions>
            <table:named-range table:name="Values" table:cell-range-address="$Statistics.$B$1:.$D$1"/>
            <table:named-expression table:name="Spread" table:expression="of:=STDEV(Values)+STDEVP(Values)+VAR(Values)+VARP(Values)+AVEDEV(Values)+DEVSQ(Values)+SKEW(Values)+SKEWP(Values)+KURT(Values)+VARPA(Values)"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName").ToDictionary(n => (string?)n.Attribute("name") ?? "");
            Assert.Equal("STDEV(Values)+STDEVP(Values)+VAR(Values)+VARP(Values)+AVEDEV(Values)+DEVSQ(Values)+SKEW(Values)+_xlfn.SKEW.P(Values)+KURT(Values)+VARPA(Values)", names["Spread"].Value);
            Assert.Equal("'Statistics'!$B$1:$D$1", names["Values"].Value);
            var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").Single(n => (string?)n.Attribute("r") == "A1");
            Assert.Equal("Spread", cell.Element(s + "f")?.Value); Assert.Equal("987.125", cell.Element(s + "v")?.Value);
        });
    }

    private static MemoryStream Source(string expression)
        => SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
}

public sealed class TypedStatisticsFixture() : SemanticFeatureFixture("typed-statistics.ods.xml",
    "features/typed-statistics-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetTypedStatisticsTests(TypedStatisticsFixture fixture) : IClassFixture<TypedStatisticsFixture>
{
    [Theory]
    [InlineData("C12", "MINA(", "MIN(", "calculations")]
    [InlineData("E10", "STDEVA(", "STDEVPA(", "calculations")]
    [InlineData("B6", "AVERAGEA(0,2)", "AVERAGEA(8,2)", "calculations")]
    [InlineData("B1", "211", "99", "content")]
    public Task DistinguishesSampleMembershipDispersionAndSavedValues(string address, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, address, token, replacement, changed);
}

public sealed class DistributionShapeFixture() : SemanticFeatureFixture("distribution-shape.ods.xml",
    "features/distribution-shape-expectations.json", ["content", "calculations"]);

public sealed class DistributionShapeTests(DistributionShapeFixture fixture) : IClassFixture<DistributionShapeFixture>
{
    [Theory]
    [InlineData("G1", "_xlfn.SKEW.P(B1:F1)", "calculations")]
    [InlineData("H1", "SKEW(B1:F1)", "calculations")]
    [InlineData("I9", "KURT(B9:F9)", "calculations")]
    [InlineData("G1", "99", "content")]
    public Task DistinguishesLiveStatisticsFromSavedResults(string address, string replacement, string changed)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/worksheets/sheet1.xml";
                var s = SpreadsheetPrintTests.S;
                var document = SpreadsheetConversionTests.ReadXml(zip, part);
                var cell = document.Descendants(s + "c").Single(node => (string?)node.Attribute("r") == address);
                cell.SetElementValue(s + (changed == "content" ? "v" : "f"), replacement);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/selected.xml", "worksheet", document);
            }
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in new[] { "content", "calculations" })
            {
                var differences = ContentExpectations.Check(path, expected, intent);
                if (intent == changed) { Assert.NotEmpty(differences); }
                else { Assert.Empty(differences); }
            }
        });
}

public sealed class DispersionFixture() : SemanticFeatureFixture("dispersion.ods.xml", "features/dispersion-expectations.json", ["content", "statistics"]);

public sealed class DispersionIntentTests(DispersionFixture fixture) : IClassFixture<DispersionFixture>
{
    [Theory]
    [InlineData("sample")]
    [InlineData("variance")]
    [InlineData("population")]
    [InlineData("absolute-deviation")]
    [InlineData("squared-deviation")]
    [InlineData("reference-type")]
    [InlineData("direct-type")]
    [InlineData("error-mask")]
    [InlineData("snapshot")]
    [InlineData("axis")]
    [InlineData("live-sheet")]
    [InlineData("naked-area")]
    public Task ChangedStatisticsFailIndependentlyOfStoredCells(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S;
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            var address = mutation switch
            {
                "variance" => "J1", "population" => "K1", "absolute-deviation" => "L1", "squared-deviation" => "M1",
                "reference-type" => "H13", "direct-type" => "H22", "error-mask" => "H15", _ => "H1"
            };
            var formula = document.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address).Element(s + "f") ?? throw new InvalidDataException();
            var before = formula.Value;
            formula.Value = mutation switch
            {
                "sample" or "live-sheet" => before.Replace("STDEV(", "STDEVP(", StringComparison.Ordinal),
                "variance" => before.Replace("VAR(", "STDEV(", StringComparison.Ordinal),
                "population" => before.Replace("VARP(", "VAR(", StringComparison.Ordinal),
                "absolute-deviation" => before.Replace("AVEDEV(", "DEVSQ(", StringComparison.Ordinal),
                "squared-deviation" => before.Replace("DEVSQ(", "VARP(", StringComparison.Ordinal),
                "reference-type" => "STDEV(B13:F13,TRUE())",
                "direct-type" => before.Replace("TRUE()", "FALSE()", StringComparison.Ordinal),
                "error-mask" => "IFERROR(" + before + ",0)",
                "snapshot" => before + "*0+6.099180272790763",
                "axis" => "STDEV(B1:G1)",
                _ => "B1:F1"
            };
            Assert.NotEqual(before, formula.Value);
            if (mutation == "live-sheet")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/live.xml", "worksheet", document); }
            else { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "statistics"));
    });

    [Fact]
    public Task CacheChangesFailContentWhileLiveStatisticsRemainValid() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S;
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            document.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "H1").Element(s + "v")?.SetValue("0");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "statistics"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentArithmeticRetainsOriginalAndEditedResults() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S;
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            foreach (var cell in document.Descendants(s + "c").Where(c => (string?)c.Attribute("r") is "H1" or "I1" or "J1" or "K1" or "L1" or "M1"))
            { var formula = cell.Element(s + "f") ?? throw new InvalidDataException(); formula.Value = "0+(" + formula.Value + ")"; }
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "statistics"));
    });
}
