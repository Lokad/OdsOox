using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetTrendTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1])", "TREND(A1:A5,B1:B5,C1)", ",ISREF(C1)")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1];FALSE())", "TREND(A1:A5,B1:B5,C1,FALSE())", ",ISREF(C1)")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];2;TRUE())", "TREND(A1:A5,B1:B5,2,TRUE())", "")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B5];[.C1])", "GROWTH(A1:A5,B1:B5,C1)", ",ISREF(C1)")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B5];2;FALSE())", "GROWTH(A1:A5,B1:B5,2,FALSE())", "")]
    public async Task SinglePredictionRetainsNativeFitAndReferencesWithLossPermission(string source, string native, string point)
    {
        using var input = Input(source);
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, strict, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Err:502", Assert.Single(sink.Diagnostics).Message);
        using var output = await ConvertLossy(source, "Err:502");
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal($"IF(IFERROR(AND(ISREF(A1:A5),ISREF(B1:B5){point}),FALSE()),{native},INDEX(0,2,1))", cell.Element(S + "f")?.Value);
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("TREND([.A1:.A5];[.B1:.B4];[.C1])", "TREND")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1:.C2])", "TREND")]
    [InlineData("TREND([.A1:.A5];[.B1:.C5];[.D1])", "TREND")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1];[.D1])", "TREND")]
    [InlineData("1+TREND([.A1:.A5];[.B1:.B5];[.C1])", "TREND")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B4];[.C1])", "GROWTH")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B5];[.C1:.C2])", "GROWTH")]
    [InlineData("1+GROWTH([.A1:.A5];[.B1:.B5];[.C1])", "GROWTH")]
    public async Task OtherRegressionShapesRetainOnlyTheSavedValue(string source, string function)
    {
        using var output = await ConvertLossy(source, $"Unsupported formula function: {function}.");
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1:.C2])", 1, 2, "TREND", "A1:A5", "B1:B5", "C1:C2", "")]
    [InlineData("GROWTH([.$A$1:.$E$1];[.A2:.E2];[.A3:.C3];FALSE())", 3, 1, "GROWTH", "$A$1:$E$1", "A2:E2", "A3:C3", ",FALSE()")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.F1];[.C1:.C2])", 1, 2, "GROWTH", null, null, null, "")]
    [InlineData("TREND([.A1:.A5];[.B1:.B4];[.C1:.C2])", 1, 2, "TREND", null, null, null, "")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.C5];[.D1:.D2])", 1, 2, "GROWTH", null, null, null, "")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1:.C2])", 1, 3, "TREND", null, null, null, "")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B5];[Fit.C1:Fit.C2])", 1, 2, "GROWTH", null, null, null, "")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1:.C2];)", 1, 2, "TREND", null, null, null, "")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B5];[.C1:.C2];[.D1])", 1, 2, "GROWTH", null, null, null, "")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];;FALSE())", 1, 2, "TREND", null, null, null, "")]
    public async Task PredictionVectorUsesTheAuthoredOrientationAndExtent(string source, int columns, int rows,
        string function, string? knownY, string? knownX, string? points, string flags)
    {
        var savedValues = Enumerable.Range(2, columns * rows).Select(value => value.ToString(CultureInfo.InvariantCulture)).ToArray();
        var message = points is null ? $"Unsupported formula function: {function}."
            : $"{function} retains the native fit, whose results can differ between editors for singular or nonnumeric data. A deleted training range can retain #REF! where Calc reopens the ODS with Err:502 or Err:504. A deleted prediction range retains #REF! through reopening.";

        using var strictInput = MatrixResultInput(source, columns, rows, savedValues);
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            strictInput, strict, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(message, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);

        using var input = MatrixResultInput(source, columns, rows, savedValues);
        using var output = new MemoryStream();
        sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(message, Assert.Single(sink.Diagnostics).Message);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip).ToArray();
        Assert.Equal(savedValues, cells.Select(cell => cell.Element(S + "v")?.Value));
        Assert.All(cells, cell => Assert.Equal("n", (string?)cell.Attribute("t")));
        var formula = cells[0].Element(S + "f");
        if (points is null) { Assert.Null(formula); }
        else
        {
            Assert.NotNull(formula);
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal($"A10:{(string?)cells[^1].Attribute("r")}", (string?)formula.Attribute("ref"));
            Assert.Equal($"IF(IFERROR(AND(ISREF({knownY}),ISREF({knownX}),ISREF({points})),FALSE()),{function}({knownY},{knownX},{points}{flags}),INDEX(0,2,1))", formula.Value);
        }
        Assert.All(cells.Skip(1), cell => Assert.Null(cell.Element(S + "f")));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("TREND([.A1:.A5];[.B1:.C5];[.E1:.F3])", 1, 3,
        "TREND(A1:A5,B1:C5,E1:F3)", "AND(ISREF(A1:A5),ISREF(B1:C5),ISREF(E1:F3))", "reopens the ODS with Err:502.")]
    [InlineData("GROWTH([.A1:.F1];[.A2:.F4];[.A6:.B8];FALSE())", 2, 1,
        "GROWTH(A1:F1,A2:F4,A6:B8,FALSE())", "AND(ISREF(A1:F1),ISREF(A2:F4),ISREF(A6:B8))", "reopens the ODS with Err:502.")]
    [InlineData("TREND([.A1:.A70];[.B1:.BM70];[.B80:.BM81])", 1, 2,
        "TREND(A1:A70,B1:BM70,B80:BM81)", "AND(ISREF(A1:A70),ISREF(B1:BM70),ISREF(B80:BM81))", "64 predictors.")]
    [InlineData("GROWTH([.A1:.A70];[.B1:.BN70];[.B80:.BN81])", 1, 2, null, null, "64-predictor limit")]
    [InlineData("TREND([.A1:.A5];[.B1:.C5];[.B6:.D7])", 1, 2, null, null, "Unsupported formula function")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.C5])", 1, 5, null, null, "Unsupported formula function")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.A6:.B6])", 2, 1,
        "TREND(A1:A5,B1:B5,A6:B6)", "AND(ISREF(A1:A5),ISREF(B1:B5),ISREF(A6:B6))", "reopens the ODS with Err:502.")]
    [InlineData("GROWTH([.A1:.E1];[.A2:.E2];[.F1:.F3];FALSE())", 1, 3,
        "GROWTH(A1:E1,A2:E2,F1:F3,FALSE())", "AND(ISREF(A1:E1),ISREF(A2:E2),ISREF(F1:F3))", "reopens the ODS with Err:502.")]
    [InlineData("TREND([.A1:.A5];;[.D1:.F1])", 3, 1, null, null, "Unsupported formula function")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.C5];[.D1:.F2])", 3, 1, null, null, "Unsupported formula function")]
    public async Task PredictionMatricesMatchTrainingAndPredictionAxes(string source, int columns, int rows,
        string? native, string? guard, string diagnostic)
    {
        var values = Enumerable.Range(1, columns * rows).Select(value => value.ToString(CultureInfo.InvariantCulture)).ToArray();
        using var input = MatrixResultInput(source, columns, rows, values);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip);
        Assert.Equal(values, cells.Select(cell => cell.Element(S + "v")?.Value));
        var formulas = cells.SelectMany(cell => cell.Elements(S + "f"));
        if (native is null) { Assert.Empty(formulas); }
        else
        {
            var formula = Assert.Single(formulas);
            Assert.Equal($"IF(IFERROR({guard},FALSE()),{native},INDEX(0,2,1))", formula.Value);
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal($"A10:{(string?)cells[^1].Attribute("r")}", (string?)formula.Attribute("ref"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("TREND([.A1:.A4];;[.C1:.C2])", 1, 2, "AND(ISREF(A1:A4),ISREF(C1:C2))", "TREND(A1:A4,,C1:C2)")]
    [InlineData("GROWTH([.A1:.D1];[.A2:.D2])", 4, 1, "AND(ISREF(A1:D1),ISREF(A2:D2))", "GROWTH(A1:D1,A2:D2)")]
    [InlineData("TREND([.A1:.A4])", 1, 4, "ISREF(A1:A4)", "TREND(A1:A4)")]
    [InlineData("GROWTH([.A1:.D1];;;FALSE())", 4, 1, "ISREF(A1:D1)", "GROWTH(A1:D1,,,FALSE())")]
    [InlineData("TREND([.A1:.A4];[.B1:.B4];;TRUE())", 1, 4, "AND(ISREF(A1:A4),ISREF(B1:B4))", "TREND(A1:A4,B1:B4,,TRUE())")]
    [InlineData("TREND([.A1:.A4];;[.C1:.C2];)", 1, 2, null, null)]
    [InlineData("TREND([.A1:.A4];[.B1:.B4])", 1, 2, null, null)]
    [InlineData("GROWTH([.A1:.D1];[.A2:.D2];)", 4, 1, null, null)]
    public async Task PredictionVectorUsesGuardsForAuthoredOptionalOperands(string source, int columns, int rows,
        string? guard, string? native)
    {
        var savedValues = Enumerable.Range(2, columns * rows).Select(value => value.ToString(CultureInfo.InvariantCulture)).ToArray();
        using var input = MatrixResultInput(source, columns, rows, savedValues);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(native is null ? "Unsupported formula function:" : "A deleted training range", Assert.Single(sink.Diagnostics).Message);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip).ToArray();
        Assert.Equal(savedValues, cells.Select(cell => cell.Element(S + "v")?.Value));
        var formula = cells[0].Element(S + "f");
        if (native is null) { Assert.Null(formula); }
        else
        {
            Assert.NotNull(formula);
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal($"A10:{(string?)cells[^1].Attribute("r")}", (string?)formula.Attribute("ref"));
            Assert.Equal($"IF(IFERROR({guard},FALSE()),{native},INDEX(0,2,1))", formula.Value);
        }
        Assert.All(cells.Skip(1), cell => Assert.Null(cell.Element(S + "f")));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("LINEST", "", 2, "LINEST(A1:A5,B1:B5)")]
    [InlineData("LOGEST", ";FALSE();FALSE()", 2, "LOGEST(A1:A5,B1:B5,FALSE(),FALSE())")]
    [InlineData("LINEST", ";TRUE();TRUE()", 2, null)]
    [InlineData("LOGEST", ";[.C1]", 2, null)]
    [InlineData("LINEST", "", 1, null)]
    public async Task RegressionCoefficientsKeepBothCachedValues(string function, string flags, int width, string? native)
    {
        var source = $"{function}([.A1:.A5];[.B1:.B5]{flags})";
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Fit"><table:table-row table:number-rows-repeated="9"/><table:table-row>
              <table:table-cell table:formula="of:={SecurityElement.Escape(source)}" table:number-matrix-columns-spanned="{width}"
                table:number-matrix-rows-spanned="1" office:value-type="float" office:value="2"/>
              <table:table-cell office:value-type="float" office:value="3"/>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(native is null ? $"Unsupported formula function: {function}." : "Err:502", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip).ToArray();
        Assert.Equal(new[] { "2", "3" }, cells.Select(cell => cell.Element(S + "v")?.Value));
        var formula = cells[0].Element(S + "f");
        if (native is null) { Assert.Null(formula); }
        else
        {
            Assert.NotNull(formula);
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("A10:B10", (string?)formula.Attribute("ref"));
            Assert.Equal($"IF(IFERROR(AND(ISREF(A1:A5),ISREF(B1:B5)),FALSE()),{native},INDEX(0,2,1))", formula.Value);
        }
        Assert.Null(cells[1].Element(S + "f"));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("LINEST([.A1:.A6];[.B1:.C6])", 3, 1, "A1:A6", "B1:C6", "LINEST(A1:A6,B1:C6)", "Err:502")]
    [InlineData("LOGEST([.A1:.A6];[.B1:.D6];FALSE();FALSE())", 4, 1, "A1:A6", "B1:D6", "LOGEST(A1:A6,B1:D6,FALSE(),FALSE())", "Err:502")]
    [InlineData("LINEST([.A1:.F1];[.A2:.F4];TRUE())", 4, 1, "A1:F1", "A2:F4", "LINEST(A1:F1,A2:F4,TRUE())", "Err:502")]
    [InlineData("LOGEST([.A1:.F1];[.A2:.F3])", 3, 1, "A1:F1", "A2:F3", "LOGEST(A1:F1,A2:F3)", "Err:502")]
    [InlineData("LINEST([.A1:.A70];[.B1:.BM70])", 65, 1, "A1:A70", "B1:BM70", "LINEST(A1:A70,B1:BM70)", "Err:502")]
    [InlineData("LINEST([.A1:.A70];[.B1:.BN70])", 66, 1, null, null, null, "64-predictor limit")]
    [InlineData("LOGEST([.A1:.BN1];[.A2:.BN66])", 66, 1, null, null, null, "64-predictor limit")]
    [InlineData("LINEST([.A1:.A6];[.B1:.D6])", 3, 1, null, null, null, "Unsupported formula function:")]
    [InlineData("LINEST([.A1:.A6];[.B1:.D6])", 4, 2, null, null, null, "Unsupported formula function:")]
    [InlineData("LOGEST([.A1:.A6];[.B1:.D5])", 4, 1, null, null, null, "Unsupported formula function:")]
    [InlineData("LINEST([.A1:.B6];[.C1:.E6])", 4, 1, null, null, null, "Unsupported formula function:")]
    [InlineData("LOGEST([.A1:.A6];[Fit.B1:Fit.D6])", 4, 1, null, null, null, "Unsupported formula function:")]
    [InlineData("LINEST([.A1:.A6];[.B1:.D6];;TRUE())", 4, 5, "A1:A6", "B1:D6", "LINEST(A1:A6,B1:D6,TRUE(),TRUE())", "Err:502")]
    [InlineData("LOGEST([.A1:.F1];[.A2:.F4];FALSE();TRUE())", 4, 5, "A1:F1", "A2:F4", "LOGEST(A1:F1,A2:F4,FALSE(),TRUE())", "Err:502")]
    [InlineData("LINEST([.A1:.A6];;;TRUE())", 2, 5, "A1:A6", null, "LINEST(A1:A6,,TRUE(),TRUE())", "deleted response range")]
    [InlineData("LOGEST([.A1:.F1];;FALSE();TRUE())", 2, 5, "A1:F1", null, "LOGEST(A1:F1,,FALSE(),TRUE())", "deleted response range")]
    [InlineData("LINEST([.A1:.A6])", 2, 1, "A1:A6", null, "LINEST(A1:A6)", "deleted response range")]
    [InlineData("LINEST([.A1:.A6];[.B1:.C6];TRUE();TRUE())", 3, 4, null, null, null, "Unsupported formula function:")]
    [InlineData("LOGEST([.A1:.A6];[.B1:.C6];TRUE();)", 3, 5, null, null, null, "Unsupported formula function:")]
    [InlineData("LINEST([.A1:.A6];;;TRUE())", 3, 5, null, null, null, "Unsupported formula function:")]
    public async Task RegressionCoefficientRowUsesTheAuthoredPredictorCount(string source, int columns, int rows,
        string? knownY, string? knownX, string? native, string message)
    {
        var savedValues = Enumerable.Range(2, columns * rows).Select(value => value.ToString(CultureInfo.InvariantCulture)).ToArray();
        using var input = MatrixResultInput(source, columns, rows, savedValues);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Contains(message, diagnostic.Message, StringComparison.Ordinal);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip).ToArray();
        Assert.Equal(savedValues, cells.Select(cell => cell.Element(S + "v")?.Value));
        var formula = cells[0].Element(S + "f");
        if (native is null) { Assert.Null(formula); }
        else
        {
            Assert.NotNull(formula);
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal($"A10:{(string?)cells[^1].Attribute("r")}", (string?)formula.Attribute("ref"));
            var guard = knownX is null ? $"ISREF({knownY})" : $"AND(ISREF({knownY}),ISREF({knownX}))";
            Assert.Equal($"IF(IFERROR({guard},FALSE()),{native},INDEX(0,2,1))", formula.Value);
        }
        Assert.All(cells.Skip(1), cell => Assert.Null(cell.Element(S + "f")));
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream MatrixResultInput(string source, int columns, int rows, IReadOnlyList<string> savedValues)
    {
        var followers = Cells(savedValues.Skip(1).Take(columns - 1));
        var remainingRows = string.Concat(savedValues.Skip(columns).Chunk(columns)
            .Select(row => $"<table:table-row>{Cells(row)}</table:table-row>"));
        return SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Fit"><table:table-row table:number-rows-repeated="9"/><table:table-row>
              <table:table-cell table:formula="of:={SecurityElement.Escape(source)}" table:number-matrix-columns-spanned="{columns}"
                table:number-matrix-rows-spanned="{rows}" office:value-type="float" office:value="{savedValues[0]}"/>
              {followers}
            </table:table-row>{remainingRows}</table:table>
            """);

        static string Cells(IEnumerable<string> values) => string.Concat(values.Select(value =>
            $"<table:table-cell office:value-type=\"float\" office:value=\"{value}\"/>"));
    }

    private static MemoryStream Input(string source)
        => SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Fit\"><table:table-row table:number-rows-repeated=\"9\"/><table:table-row><table:table-cell"
            + " table:formula=\"of:=" + SecurityElement.Escape(source) + "\" office:value-type=\"float\" office:value=\"999\"/>"
            + "</table:table-row></table:table>");

    private static async Task<MemoryStream> ConvertLossy(string source, string diagnostic)
    {
        using var input = Input(source);
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        return output;
    }
}
