using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class WeeknumFixture() : SemanticFeatureFixture("weeknum.ods.xml", "features/weeknum-expectations.json", ["content", "weeks"]);

public sealed class WeeknumIntentTests(WeeknumFixture fixture) : IClassFixture<WeeknumFixture>
{
    [Theory]
    [InlineData("native-forward")] [InlineData("floor")] [InlineData("mode")] [InlineData("limb")]
    [InlineData("power")] [InlineData("sign")] [InlineData("ISO-rule")] [InlineData("January-rule")]
    [InlineData("ISO-alias")] [InlineData("snapshot")] [InlineData("axis")] [InlineData("error-mask")]
    [InlineData("live-sheet")]
    public Task ChangedCalculationFailsWhileAuthoredContentSurvives(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var address = mutation switch { "floor" => "D350", "limb" or "power" => "D222", "sign" => "D185", "ISO-rule" or "ISO-alias" => "D111", "January-rule" => "D11", "error-mask" => "D342", _ => "D1" };
            var formula = xml.Descendants(SpreadsheetPrintTests.S + "c").Single(c => (string?)c.Attribute("r") == address).Element(SpreadsheetPrintTests.S + "f") ?? throw new InvalidDataException();
            var before = formula.Value; const string p = "_xlpm.OdsOox.Calendar.";
            formula.Value = mutation switch
            {
                "floor" => before.Replace("QUOTIENT(" + p + "number,1)+MIN(0,SIGN(" + p + "number-QUOTIENT(" + p + "number,1)))", "TRUNC(" + p + "number)", StringComparison.Ordinal),
                "mode" => before.Replace(p + "rawMode,C1", p + "rawMode,1", StringComparison.Ordinal),
                "limb" => before.Replace("*7690+", "*7691+", StringComparison.Ordinal),
                "power" => before.Replace(p + "wordResidue*" + p + "powerResidue9", p + "wordResidue", StringComparison.Ordinal),
                "sign" => before.Replace("SIGN(" + p + "whole)", "1", StringComparison.Ordinal),
                "ISO-rule" => before.Replace(p + "thursday-DATE(YEAR(" + p + "thursday),1,1)", p + "shifted-DATE(YEAR(" + p + "shifted),1,1)", StringComparison.Ordinal),
                "January-rule" => before.Replace(p + "shifted-" + p + "january+MOD(" + p + "january+5-" + p + "firstDay,7)", p + "shifted-" + p + "january", StringComparison.Ordinal),
                "ISO-alias" => before.Replace("OR(" + p + "mode=21," + p + "mode=150)", p + "mode=21", StringComparison.Ordinal),
                "snapshot" => "IF(B1=B1,53,53)",
                "axis" => before.Replace("B1", "C1", StringComparison.Ordinal),
                "error-mask" => "IFERROR(" + before + ",0)",
                _ => "WEEKNUM(B1,C1)"
            };
            Assert.NotEqual(before, formula.Value);
            if (mutation == "live-sheet") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/live.xml", "worksheet", xml); }
            else { Save(zip, xml); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "weeks"));
    });

    [Fact]
    public Task ChangedCacheFailsOnlyStoredContent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            xml.Descendants(SpreadsheetPrintTests.S + "c").Single(c => (string?)c.Attribute("r") == "D1").Element(SpreadsheetPrintTests.S + "v")?.SetValue("53"); Save(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "weeks"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentLexicalBindingsKeepBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var formula in xml.Descendants(SpreadsheetPrintTests.S + "f")) { formula.Value = "((" + formula.Value.Replace("_xlpm.OdsOox.Calendar.", "_xlpm.Equivalent.", StringComparison.Ordinal) + "))"; }
            Save(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "weeks"));
    });

    private static void Save(ZipArchive zip, XDocument xml)
    { zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); xml.Save(stream); }
}

public sealed class WeeknumConversionTests
{
    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsWeekCompilationStorage()
    {
        using var source = SpreadsheetFormulaTests.Input([SpreadsheetFormulaTests.Cell("of:=WEEKNUM(1e308;150)", "float", "987.125"), SpreadsheetFormulaTests.Cell("of:=ISOWEEKNUM(-1e308)", "float", "987.125")], "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("WEEKNUM", false)] [InlineData("WEEKNUM", true)]
    [InlineData("ISOWEEKNUM", false)] [InlineData("ISOWEEKNUM", true)]
    public async Task NativeLengthAndDepthBoundsStillApply(string function, bool depth)
    {
        var expression = depth ? string.Concat(Enumerable.Repeat("ABS(", 62)) + function + "(60)" + new string(')', 62) : function + "(LEN(\"" + new string('x', 8000) + "\"))";
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("WEEKNUM")] [InlineData("ISOWEEKNUM")]
    public async Task NamedOperandsBindOnceAndRepeatedCallsKeepTheirBindings(string function)
    {
        var call = function + "(OdsOoxCalendarraw" + (function == "WEEKNUM" ? ";WeekMode" : "") + ")";
        using var source = SpreadsheetStyleTests.Package("", "", """
            <table:named-expressions>
              <table:named-expression table:name="OdsOoxCalendarraw" table:expression="of:=44197"/>
              <table:named-expression table:name="WeekMode" table:expression="of:=150"/>
              <table:named-expression table:name="WeekValue" table:expression="of:={CALL}"/>
            </table:named-expressions>
            <table:table table:name="Weeks"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:number-columns-repeated="2" table:formula="of:={CALL}" office:value-type="float" office:value="987.125"/>
            </table:table-row></table:table>
            """.Replace("{CALL}", call, StringComparison.Ordinal));
        using var output = await SpreadsheetFormulaTests.Convert(source); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(SpreadsheetPrintTests.S + "definedName");
        var mapped = names.Single(n => (string?)n.Attribute("name") == "WeekValue").Value;
        Assert.Equal(2, mapped.Split("OdsOoxCalendarraw", StringSplitOptions.None).Length); Assert.Equal(function == "WEEKNUM" ? 2 : 1, mapped.Split("WeekMode", StringSplitOptions.None).Length);
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "c").ToArray(); Assert.Equal(4, cells.Length);
        Assert.All(cells, c => { Assert.Equal(mapped, c.Element(SpreadsheetPrintTests.S + "f")?.Value); Assert.Equal("987.125", c.Element(SpreadsheetPrintTests.S + "v")?.Value); });
    }
}
