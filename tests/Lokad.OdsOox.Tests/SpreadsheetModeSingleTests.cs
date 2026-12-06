using System.IO.Compression;
using System.Security;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetModeSingleTests
{
    [Fact]
    public async Task CalcFirstModeUsesOneEditableArrayAnchor()
    {
        using var source = Input("COM.MICROSOFT.MODE.SNGL([.D2:.D9])", true, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip);
        var ns = SpreadsheetPrintTests.S;
        Assert.Equal(2, cells.Length);
        var mode = Assert.IsType<System.Xml.Linq.XElement>(cells[0].Element(ns + "f"));
        Assert.Equal("array", mode.Attribute("t")?.Value);
        Assert.Equal("A1", mode.Attribute("ref")?.Value);
        Assert.Contains(",_xlfn.MODE.SNGL(D2:D9),", mode.Value, StringComparison.Ordinal);
        Assert.Contains("MATCH(TRUE,ISERROR(_xlpm.mode.data),0)", mode.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.IFNA(_xlfn.MODE.SNGL(_xlpm.mode.values),#VALUE!)", mode.Value, StringComparison.Ordinal);
        var dependent = Assert.IsType<System.Xml.Linq.XElement>(cells[1].Element(ns + "f"));
        Assert.Equal("A1+1", dependent.Value);
        Assert.Null(dependent.Attribute("t"));
        Assert.Equal(new[] { "6", "7" }, cells.Select(cell => cell.Element(ns + "v")?.Value));
    }

    [Fact]
    public async Task CalcFirstModeKeepsAnExplicitSingletonRangeLive()
    {
        using var source = Input("COM.MICROSOFT.MODE.SNGL([.D2:.D2])", true, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var formula = Assert.IsType<System.Xml.Linq.XElement>(SpreadsheetFormulaTests.Cells(zip)[0].Element(ns + "f"));
        Assert.Equal("array", formula.Attribute("t")?.Value);
        Assert.Equal("A1", formula.Attribute("ref")?.Value);
        Assert.Contains(",_xlfn.MODE.SNGL(D2:D2),", formula.Value, StringComparison.Ordinal);
        Assert.Contains("IF(ROWS(D2:D2)=1,IF(ISERROR(D2:D2),D2:D2,#VALUE!),", formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("5+COM.MICROSOFT.MODE.SNGL([.D2:.D9])", "D2:D9", true)]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.D2:.D9])+5", "D2:D9", false)]
    [InlineData("5+COM.MICROSOFT.MODE.SNGL([.D2:.D2])", "D2:D2", true)]
    public async Task CalcFirstModeWithNumericAdditionKeepsTheArrayAnchor(string expression, string sample, bool literalFirst)
    {
        using var source = Input(expression, true, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip)[0];
        var formula = Assert.IsType<System.Xml.Linq.XElement>(cell.Element(ns + "f"));
        Assert.Equal("array", formula.Attribute("t")?.Value);
        Assert.Equal("A1", formula.Attribute("ref")?.Value);
        Assert.Contains($",_xlfn.MODE.SNGL({sample}),", formula.Value, StringComparison.Ordinal);
        Assert.Contains("MATCH(TRUE,ISERROR(_xlpm.mode.data),0)", formula.Value, StringComparison.Ordinal);
        if (literalFirst) { Assert.StartsWith("5+IF(", formula.Value, StringComparison.Ordinal); }
        else { Assert.EndsWith(")+5", formula.Value, StringComparison.Ordinal); }
        Assert.Equal("6", cell.Element(ns + "v")?.Value);
    }

    [Theory]
    [InlineData("IFERROR(COM.MICROSOFT.MODE.SNGL([.D2:.D9]);0)", "D2:D9", "0")]
    [InlineData("IFERROR(COM.MICROSOFT.MODE.SNGL([.D2:.D9]); -12.5 )", "D2:D9", "-12.5")]
    [InlineData("IFERROR(COM.MICROSOFT.MODE.SNGL([.D2:.D2]);0)", "D2:D2", "0")]
    public async Task CalcFirstModeWithNumericFallbackKeepsTheArrayAnchor(string expression, string sample, string fallback)
    {
        using var source = Input(expression, true, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip)[0];
        var formula = Assert.IsType<System.Xml.Linq.XElement>(cell.Element(ns + "f"));
        Assert.Equal("array", formula.Attribute("t")?.Value);
        Assert.Equal("A1", formula.Attribute("ref")?.Value);
        Assert.StartsWith("IFERROR(IF(", formula.Value, StringComparison.Ordinal);
        Assert.EndsWith($",{fallback})", formula.Value, StringComparison.Ordinal);
        Assert.Contains($",_xlfn.MODE.SNGL({sample}),", formula.Value, StringComparison.Ordinal);
        Assert.Contains("MATCH(TRUE,ISERROR(_xlpm.mode.data),0)", formula.Value, StringComparison.Ordinal);
        Assert.Equal("6", cell.Element(ns + "v")?.Value);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.D2])", true, false, "one explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.$D$2:.$D$2])", true, false, "one explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.D2:.$D$2])", true, false, "one explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.D2:.E2])", true, false, "one explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([$Other.$D$2:$Other.$D$2])", true, false, "one explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.D2:.D9])", false, false, "authored by Calc")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.D2:.D9])", true, true, "complete scalar worksheet formula")]
    [InlineData("IFERROR(COM.MICROSOFT.MODE.SNGL([.D2:.D9]);[.B2])", true, false, "complete scalar worksheet formula")]
    [InlineData("IFERROR(COM.MICROSOFT.MODE.SNGL([.D2:.D9]);[$Other.B2])", true, false, "complete scalar worksheet formula")]
    [InlineData("IFERROR(COM.MICROSOFT.MODE.SNGL([.D2:.D9]);TRUE())", true, false, "complete scalar worksheet formula")]
    [InlineData("IFERROR(COM.MICROSOFT.MODE.SNGL([.D2:.D9]);0)+5", true, false, "complete scalar worksheet formula")]
    [InlineData("IFERROR(COM.MICROSOFT.MODE.SNGL([.D2:.D9])+5;0)", true, false, "complete scalar worksheet formula")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.D2:.D9])+COM.MICROSOFT.MODE.SNGL([.D2:.D9])", true, false, "complete scalar worksheet formula")]
    [InlineData("5-COM.MICROSOFT.MODE.SNGL([.D2:.D9])", true, false, "complete scalar worksheet formula")]
    [InlineData("5+COM.MICROSOFT.MODE.SNGL([.D2])", true, false, "one explicit local sample column")]
    [InlineData("5+COM.MICROSOFT.MODE.SNGL([$Other.$D$2:$Other.$D$9])", true, false, "one explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.D2:.E9])", true, false, "one explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([$Other.$D$2:$Other.$D$9])", true, false, "one explicit local sample column")]
    [InlineData("COM.MICROSOFT.MODE.SNGL([.D2:.D9];7)", true, false, "one explicit local sample column")]
    public async Task UnqualifiedFirstModeKeepsOnlyTheSavedCache(string expression, bool calc, bool matrix, string reason)
    {
        using var source = Input(expression, calc, matrix);
        using var target = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(reason, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var cells = SpreadsheetFormulaTests.Cells(zip);
        Assert.Null(cells[0].Element(ns + "f"));
        Assert.Equal("6", cells[0].Element(ns + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Input(string expression, bool calc, bool matrix)
    {
        var attrs = matrix ? """ table:number-matrix-columns-spanned="1" table:number-matrix-rows-spanned="2" """ : "";
        var follower = matrix ? """<table:table-row><table:table-cell office:value-type="float" office:value="6"/></table:table-row>""" : "";
        var source = SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Samples">
              <table:table-row>
                <table:table-cell table:formula="of:={SecurityElement.Escape(expression)}"{attrs} office:value-type="float" office:value="6"/>
                <table:table-cell table:formula="of:=[.A1]+1" office:value-type="float" office:value="7"/>
              </table:table-row>
              {follower}
            </table:table>
            <table:table table:name="Other"/>
            """);
        if (calc) { MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        return source;
    }
}
