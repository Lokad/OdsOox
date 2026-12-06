using System.IO.Compression;
using System.Security;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetModeVectorTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task CalcModeVectorKeepsAllAuthoredRowsAndCachedValues(int rows)
    {
        using var source = Input("COM.MICROSOFT.MODE.MULT([.A2:.A9])", 1, rows, true);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip);
        var ns = SpreadsheetPrintTests.S;
        Assert.Equal(rows, cells.Length);
        var f = Assert.Single(cells.SelectMany(cell => cell.Elements(ns + "f")));
        Assert.Equal("array", f.Attribute("t")?.Value);
        Assert.Equal($"A10:A{9 + rows}", f.Attribute("ref")?.Value);
        Assert.StartsWith("IF(IFERROR(ISREF(A2:A9),FALSE()),IF(IFERROR(ISTEXT(_xlfn.BASE", f.Value, StringComparison.Ordinal);
        Assert.Contains(",_xlfn.MODE.MULT(A2:A9),IF(ROWS(A2:A9)=1,", f.Value, StringComparison.Ordinal);
        Assert.Contains("_xlpm.mode.pos,{" + string.Join(';', Enumerable.Range(1, rows)) + "}", f.Value, StringComparison.Ordinal);
        Assert.EndsWith(",INDEX({0},2,1))", f.Value, StringComparison.Ordinal);
        Assert.All(cells, cell => Assert.Equal("6", cell.Element(ns + "v")?.Value));
    }

    [Fact]
    public async Task CalcModeVectorKeepsAnExplicitSingletonRangeLive()
    {
        using var source = Input("COM.MICROSOFT.MODE.MULT([.A2:.A2])", 1, 5, true);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var cells = SpreadsheetFormulaTests.Cells(zip);
        Assert.Equal(5, cells.Length);
        var formula = Assert.Single(cells.SelectMany(cell => cell.Elements(ns + "f")));
        Assert.Equal("array", formula.Attribute("t")?.Value);
        Assert.Equal("A10:A14", formula.Attribute("ref")?.Value);
        Assert.Contains(",_xlfn.MODE.MULT(A2:A2),IF(ROWS(A2:A2)=1,IF({1;2;3;4;5}>0,IF(ISERROR(A2:A2),A2:A2,#VALUE!),NA()),",
            formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(960, true)]
    [InlineData(961, false)]
    public async Task LegacyOrdinalProjectionUsesTheSerializedFormulaBound(int rows, bool editable)
    {
        using var source = Input("COM.MICROSOFT.MODE.MULT([.A2:.A9])", 1, rows, true);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formulas = SpreadsheetFormulaTests.Cells(zip).SelectMany(cell => cell.Elements(SpreadsheetPrintTests.S + "f"));
        if (editable)
        {
            Assert.Empty(sink.Diagnostics);
            Assert.Equal(8187, Assert.Single(formulas).Value.Length);
        }
        else
        {
            Assert.Contains("formula-size bound", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            Assert.Empty(formulas);
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.MODE.MULT([.A2])", 1, 2, true, "explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.MULT([.A2:.A2])", 2, 1, true, "authored vertical array")]
    [InlineData("COM.MICROSOFT.MODE.MULT([.A2:.A9])", 0, 1, true, "authored vertical array")]
    [InlineData("COM.MICROSOFT.MODE.MULT([.A2:.A9])", 2, 1, true, "authored vertical array")]
    [InlineData("COM.MICROSOFT.MODE.MULT([.A2:.A9])", 1, 2, false, "complete Calc formula")]
    [InlineData("COM.MICROSOFT.MODE.MULT([.A2:.B9])", 1, 2, true, "explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.MULT([$Other.$A$2:$Other.$A$9])", 1, 2, true, "explicit local sample column")]
    [InlineData("IFERROR(COM.MICROSOFT.MODE.MULT([.A2:.A9]);0)", 1, 2, true, "complete Calc formula")]
    public async Task UnqualifiedModeVectorKeepsItsCacheOnly(string expression, int columns, int rows, bool calc, string reason)
    {
        using var source = Input(expression, columns, rows, calc);
        using var target = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(reason, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var cells = SpreadsheetFormulaTests.Cells(zip);
        Assert.Equal(Math.Max(1, columns) * rows, cells.Length);
        Assert.All(cells, cell => Assert.Equal("6", cell.Element(ns + "v")?.Value));
        Assert.Empty(cells.SelectMany(cell => cell.Elements(ns + "f")));
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Input(string expression, int columns, int rows, bool calc)
    {
        const string cell = """<table:table-cell office:value-type="float" office:value="6"/>""";
        var matrix = columns == 0 ? "" : $" table:number-matrix-columns-spanned=\"{columns}\" table:number-matrix-rows-spanned=\"{rows}\"";
        var followers = string.Concat(Enumerable.Repeat(cell, Math.Max(0, columns - 1)));
        var remainingRows = string.Concat(Enumerable.Repeat($"<table:table-row>{cell}</table:table-row>", rows - 1));
        var source = SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Samples">
              <table:table-row table:number-rows-repeated="9"/>
              <table:table-row>
                <table:table-cell table:formula="of:={SecurityElement.Escape(expression)}"{matrix} office:value-type="float" office:value="6"/>
                {followers}
              </table:table-row>
              {remainingRows}
            </table:table>
            <table:table table:name="Other"/>
            """);
        if (calc) { MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        return source;
    }
}
