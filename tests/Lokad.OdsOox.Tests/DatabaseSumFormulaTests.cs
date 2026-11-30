using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DatabaseSumFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(false, "DSUM([.$A$2:.$C$12];[.$F$1];[.$G$2:.$I$5])")]
    [InlineData(true, "IF([.$F$2];DSUM([.$A$2:.$C$12];[.$F$1];[.$G$2:.$I$5]);0)")]
    public async Task LiveDatabaseSelectorsAndCriteriaRetainTheirCellBindings(bool wildcard, string source)
    {
        using var input = Input(source, $"table:use-regular-expressions=\"false\" table:use-wildcards=\"{(wildcard ? "true" : "false")}\"");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("27", cell.Element(S + "v")?.Value);
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("$A$2:$C$12", formula.Value);
        Assert.Contains("$F$1", formula.Value);
        Assert.Contains("$G$2:$I$5", formula.Value);
        Assert.Equal(wildcard, formula.Value.Contains("_xlfn.REGEXTEST(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("DSUM([.A2:.C12];2;[.G2:.I5])", "", "regular-expression criteria")]
    [InlineData("DSUM([.A2:.C12];2;[.G2:.I2])", "table:use-regular-expressions=\"false\"", "condition row")]
    [InlineData("DSUM([.A2:.C12];2;[.G2:.G16387])", "table:use-regular-expressions=\"false\"", "array column bound")]
    [InlineData("DSUM([.A2:.C12];[.F1:.F2];[.G2:.I5])", "table:use-regular-expressions=\"false\"", "scalar values")]
    public async Task UnqualifiedCriteriaAndSelectorsReportTheSourceCell(string source, string settings, string message)
    {
        using var input = Input(source, settings);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var diagnostic = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Contains(message, diagnostic.Message);
        Assert.Equal(0, budget.Current);
    }

    internal static MemoryStream Input(string source, string settings)
    {
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var cell = new XElement(table + "table-cell", new XAttribute(table + "formula", "of:=" + source),
            new XAttribute(office + "value-type", "float"), new XAttribute(office + "value", "27"));
        return SpreadsheetStyleTests.Package("", "", $"<table:calculation-settings {settings}/>"
            + "<table:table table:name=\"Data\"><table:table-row>" + cell + "</table:table-row></table:table>");
    }
}
