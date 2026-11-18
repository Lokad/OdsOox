using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DaysFixture() : SemanticFeatureFixture(
    "day-differences.ods.xml", "features/day-differences-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetDaysTests(DaysFixture fixture) : IClassFixture<DaysFixture>
{
    private const string Sheet = "xl/worksheets/sheet1.xml";

    [Theory]
    [InlineData("reverse")]
    [InlineData("fraction")]
    [InlineData("epoch")]
    [InlineData("error")]
    [InlineData("live-part")]
    public Task WrongCalculationFailsWithOriginalContentIntact(string change) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var ns = SpreadsheetPrintTests.S;
            var xml = SpreadsheetFormulaTests.Read(zip, Sheet);
            var address = change switch { "epoch" => "D5", "error" => "D13", _ => "D1" };
            var formula = xml.Descendants(ns + "c").Single(cell => (string?)cell.Attribute("r") == address).Element(ns + "f")
                ?? throw new InvalidDataException("Missing DAYS formula.");
            var before = formula.Value;
            formula.Value = change switch
            {
                "reverse" => "-(" + before + ")",
                "fraction" => "TRUNC(" + before + ")",
                "epoch" => "DATEVALUE(B5)-DATEVALUE(C5)",
                "error" => "IFERROR(" + before + ",0)",
                _ => before.Replace("B1,", "B2,", StringComparison.Ordinal)
            };
            Assert.NotEqual(before, formula.Value);
            if (change == "live-part")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", Sheet, "xl/worksheets/active.xml", "worksheet", xml); }
            else { Write(zip, xml); }
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "calculations"));
    });

    [Fact]
    public Task WrongSavedNumberFailsContentWithoutChangingCalculation() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var ns = SpreadsheetPrintTests.S;
            var xml = SpreadsheetFormulaTests.Read(zip, Sheet);
            var cache = xml.Descendants(ns + "c").Single(cell => (string?)cell.Attribute("r") == "D1").Element(ns + "v")
                ?? throw new InvalidDataException("Missing DAYS cache.");
            cache.Value = "1.25";
            Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "calculations"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Write(ZipArchive zip, XDocument xml)
    {
        zip.GetEntry(Sheet)?.Delete();
        using var output = zip.CreateEntry(Sheet).Open();
        xml.Save(output);
    }
}

public sealed class SpreadsheetDaysBoundaryTests
{
    [Theory]
    [InlineData("DAYS((+6.5);(-(2.25)))", "number", "8.75")]
    [InlineData("2*DAYS(DATE(1900;3;1);DATE(1900;2;28))+3", "number", "5")]
    [InlineData("DAYS(DAYS(DATE(1900;3;1);DATE(1900;2;28));-0.5)", "number", "1.5")]
    [InlineData("DAYS(DATE(NA();1;1);DATE(1/0;1;1))", "error", "#N/A")]
    [InlineData("DAYS(DATE(1/0;1;1);DATE(NA();1;1))", "error", "#DIV/0!")]
    public async Task NumericOperandsNeedNoDateTextConversion(string formula, string type, string value)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "");
        await CheckCalculationAsync(source, 0, new { cell = "A1", type, value, ranges = Array.Empty<object>() });
    }

    [Theory]
    [InlineData("DAYS(DATE(1900;3;1);[.B1])", "1900-02-28T23:00:00", "0.75")]
    [InlineData("DAYS([.B1];DATE(1900;2;28))", "1900-03-01T02:00:00", "0.25")]
    public async Task OnlyTheOperandThatCanChangeTypeNeedsCoercion(string formula, string operand, string edited)
    {
        using var source = SpreadsheetFormulaTests.Input([
            SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"),
            new XElement("table-cell", new XAttribute("value-type", "string"), new XAttribute("string-value", operand))], "");
        var range = new { sheet = "Formulas", bounds = new[] { 1, 2, 1, 2 } };
        await CheckCalculationAsync(source, 2, new
        {
            cell = "A1", type = "number", value = "1", ranges = new[] { range },
            probes = new[]
            {
                new { changes = new[] { new { sheet = "Formulas", cell = "B1", type = "number", value = "60.25" } }, type = "number", value = edited },
                new { changes = new[] { new { sheet = "Formulas", cell = "B1", type = "error", value = "#N/A" } }, type = "error", value = "#N/A" }
            }
        });
    }

    [Fact]
    public async Task NumericDateResultKeepsItsDependencies()
    {
        using var source = SpreadsheetFormulaTests.Input([
            SpreadsheetFormulaTests.Cell("of:=DAYS((DATE([.B1];3;1));DATE(1900;2;28))", "float", "987.125"),
            new XElement("table-cell", new XAttribute("value-type", "float"), new XAttribute("value", "1900"))], "");
        var range = new { sheet = "Formulas", bounds = new[] { 1, 2, 1, 2 } };
        await CheckCalculationAsync(source, 0, new
        {
            cell = "A1", type = "number", value = "1", ranges = new[] { range },
            probes = new[]
            {
                new { changes = new[] { new { sheet = "Formulas", cell = "B1", type = "number", value = "1904" } }, type = "number", value = "1462" },
                new { changes = new[] { new { sheet = "Formulas", cell = "B1", type = "string", value = "bad" } }, type = "error", value = "#VALUE!" }
            }
        });
    }

    [Theory]
    [InlineData("DAYS()")]
    [InlineData("DAYS(1)")]
    [InlineData("DAYS(;1)")]
    [InlineData("DAYS(1;)")]
    [InlineData("DAYS(1;2;3)")]
    [InlineData("DAYS360(1)")]
    [InlineData("DAYS360(;2)")]
    [InlineData("DAYS360(1;;0)")]
    [InlineData("DAYS360(1;2;0;1)")]
    public async Task MalformedArgumentsFailUnderBothPolicies(string formula)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                source, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public Task AreaArgumentRequiresLossPermission()
        => AreaArgumentRequiresLossPermissionAsync("DAYS([.B1:.B2];1)");

    [Theory]
    [InlineData("DAYS360([.B1:.B2];1)")]
    [InlineData("DAYS360(1;[.B1:.B2])")]
    [InlineData("DAYS360(1;2;[.B1:.B2])")]
    public Task DayCountAreaArgumentsRequireLossPermission(string formula)
        => AreaArgumentRequiresLossPermissionAsync(formula);

    private static async Task AreaArgumentRequiresLossPermissionAsync(string formula)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "");
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, strict, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        source.Position = 0;
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("987.125", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
    }

    [Fact]
    public async Task RefusalAndCancellationRefundBothOperandBindings()
    {
        using var source = SpreadsheetFormulaTests.Input(
            SpreadsheetFormulaTests.Cell("of:=DAYS(\"1900-03-01\";60.75)", "float", "987.125"), "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static async Task CheckCalculationAsync(MemoryStream source, int dateValueCalls, object calculation)
    {
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true))
        {
            var ns = SpreadsheetPrintTests.S;
            var cell = SpreadsheetFormulaTests.Cells(zip).Single(cell => (string?)cell.Attribute("r") == "A1");
            var formula = cell.Element(ns + "f")?.Value ?? throw new InvalidDataException("Missing DAYS formula.");
            Assert.Equal(dateValueCalls, formula.Split("DATEVALUE(", StringSplitOptions.None).Length - 1);
            Assert.Equal("987.125", cell.Element(ns + "v")?.Value);
        }
        var intent = JsonSerializer.SerializeToElement(new { sheet = "Formulas" });
        var expectations = JsonSerializer.SerializeToElement(new
        {
            data = new[] { new { sheet = "Formulas", bounds = new[] { 1, 2, 1, 2 } } },
            cases = new[] { calculation }
        });
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ArrayCalculationExpectations.Check(path, intent, expectations));
        });
    }
}
