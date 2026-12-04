using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetProbabilityTests
{
    [Theory]
    [InlineData("[.D2]", "D2")]
    [InlineData("[.D2];[.E2]", "D2,E2")]
    [InlineData("-2;3", "-2,3")]
    public async Task EditableProbabilityKeepsTheNativeCalcRangeAndAOneCellVector(string bounds, string nativeBounds)
    {
        using var source = Input($"PROB([.A2:.A5];[.B2:.B5];{bounds})", true);
        using var destination = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, destination, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Err:502", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);

        source.Position = 0;
        using var output = new MemoryStream();
        sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("probability sums", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var s = SpreadsheetPrintTests.S;
        var formula = Assert.IsType<System.Xml.Linq.XElement>(cell.Element(s + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains($",PROB(A2:A5,B2:B5,{nativeBounds}),_xlfn.LET(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.IFNA(MATCH(TRUE,_xlpm.prob.bad,0),0)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("STANDARDIZE(--_xlpm.prob.data", formula.Value, StringComparison.Ordinal);
        Assert.Equal("0.75", cell.Element(s + "v")?.Value);
    }

    [Theory]
    [InlineData("PROB([.A2:.B5];[.C2:.D5];[.E2])", true, "explicit local columns")]
    [InlineData("PROB([.A2:.A5];[.B2:.B6];[.D2])", true, "equal height")]
    [InlineData("PROB([$Other.$A$2:$Other.$A$5];[.B2:.B5];[.D2])", true, "explicit local columns")]
    [InlineData("PROB([.A2:.A5];[.B2:.B5];[.D2]+1)", true, "local cell or numeric literal")]
    [InlineData("IFERROR(PROB([.A2:.A5];[.B2:.B5];[.D2]);0)", true, "complete scalar worksheet formula")]
    [InlineData("PROB([.A2:.A5];[.B2:.B5];[.D2])", false, "authored by Calc")]
    public async Task UnqualifiedProbabilityKeepsOnlyTheSavedCache(string expression, bool calc, string reason)
    {
        using var source = Input(expression, calc);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(reason, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var s = SpreadsheetPrintTests.S;
        Assert.Null(cell.Element(s + "f"));
        Assert.Equal("0.75", cell.Element(s + "v")?.Value);
    }

    private static MemoryStream Input(string expression, bool calc)
    {
        var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "0.75"), "", "Other");
        if (calc) { MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        return source;
    }
}
