using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SubtotalFixture() : SemanticFeatureFixture("subtotal.ods.xml", "features/subtotal-expectations.json",
    ["content", "calculations", "nested"]);

public sealed class SpreadsheetSubtotalIntentTests(SubtotalFixture fixture) : IClassFixture<SubtotalFixture>
{
    [Theory]
    [InlineData("B9", "SUBTOTAL(9,", "SUBTOTAL(109,", "calculations")]
    [InlineData("C9", "$B$2:$B$6", "$B$3:$B$6", "calculations")]
    [InlineData("B9", "909", "42", "content")]
    public Task FormulaAndCacheChangesAreIndependent(string cell, string before, string after, string intent)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, before, after, intent);
}

public sealed class SpreadsheetSubtotalTests
{
    private static readonly XNamespace S = SpreadsheetFilterTests.S;

    [Theory]
    [InlineData("SUBTOTAL(9)", ConversionFailure.InvalidInput)]
    [InlineData("SUBTOTAL(9;;[.B1])", ConversionFailure.InvalidInput)]
    [InlineData("SUBTOTAL([.B1];[.B2])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUBTOTAL(9.5;[.B1])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUBTOTAL(100;[.B1])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUBTOTAL(9;1+2)", ConversionFailure.UnsupportedContent)]
    [InlineData("SUBTOTAL(9;[.B1]~[.B2])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUBTOTAL(109;[$North.$B$2:$South.$D$4])", ConversionFailure.UnsupportedContent)]
    public async Task UnqualifiedCodesAndOperandsAreDiagnosed(string expression, ConversionFailure failure)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "5"), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(failure, error.Failure);
    }

    [Theory]
    [InlineData("[.B4]", false, true, false)]
    [InlineData("[.B5]", true, true, false)]
    [InlineData("[.B2:.B3]", false, true, false)]
    [InlineData("[.B4]", false, false, false)]
    [InlineData("[.B1]", false, true, true)]
    public async Task IncludeModeChecksTheExactIntersectionOfRepeatedCollapsedRowsAndFilterRange(string reference, bool supported, bool active, bool hideHeader)
    {
        var formula = SavedSubtotal(9, reference);
        var headerVisibility = hideHeader ? " table:visibility=\"collapse\"" : "";
        var header = "<table:table-row" + headerVisibility + "><table:table-cell office:value-type=\"string\"><text:p>State</text:p></table:table-cell>"
            + "<table:table-cell/>" + formula + "</table:table-row>";
        var collapsed = SpreadsheetFilterTests.Data("keep", "7", "table:visibility=\"collapse\" table:number-rows-repeated=\"3\"");
        var condition = active ? SpreadsheetFilterTests.Term(0, "=", "keep", "text") : "";
        using var source = SpreadsheetFilterTests.Source(header + SpreadsheetFilterTests.Data("keep", "5", "") + collapsed,
            condition, "table:display-filter-buttons=\"true\"", "Entry.A1:.B4");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!supported)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal("C1", error.Diagnostic.Cell);
            Assert.Contains("manual and filter-hidden rows", error.Diagnostic.Message, StringComparison.Ordinal);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        var output = await Convert(source, supported ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink);
        using var zip = new ZipArchive(new MemoryStream(output));
        var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Single(cell => (string?)cell.Attribute("r") == "C1");
        Assert.Equal("61", cell.Element(S + "v")?.Value);
        Assert.Equal(supported ? "SUBTOTAL(9,B5)" : null, cell.Element(S + "f")?.Value);
        Assert.Equal(supported ? 0 : 1, sink.Diagnostics.Count);
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(109, true)]
    public async Task OrphanFilterHiddenRowsKeepOnlyTheCompatibleModeInLossyConversion(int operation, bool retained)
    {
        var formula = SavedSubtotal(operation, "[.B2]");
        var sheet = "<table:table table:name=\"Entry\"><table:table-row>" + formula + "</table:table-row>"
            + SpreadsheetFilterTests.Data("drop", "99", "table:visibility=\"filter\"") + "</table:table>";
        using var source = SpreadsheetStyleTests.Package("", "", sheet);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(source, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Equal(retained ? "SUBTOTAL(109,B2)" : null, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").SingleOrDefault()?.Value);
        Assert.Equal(retained ? 1 : 2, sink.Diagnostics.Count);
    }

    private static string SavedSubtotal(int operation, string reference)
        => SpreadsheetConditionalTests.Cell($"table:formula=\"of:=SUBTOTAL({operation};{reference})\" office:value-type=\"float\" office:value=\"61\"");

    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream();
        using var memory = new TrackingBudget(16 * 1024 * 1024);
        try
        {
            await SpreadsheetConverter.ConvertAsync(input, output, new(policy), memory, sink, CancellationToken.None);
            return output.ToArray();
        }
        finally { Assert.Equal(0, memory.Current); }
    }
}
