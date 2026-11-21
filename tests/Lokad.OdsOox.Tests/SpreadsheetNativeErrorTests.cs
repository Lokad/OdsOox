using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetNativeErrorTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("#DIV/0!")] [InlineData("#NAME?")] [InlineData("#N/A")] [InlineData("#NULL!")]
    [InlineData("#NUM!")] [InlineData("#REF!")] [InlineData("#VALUE!")]
    public async Task NativeConstantsAndFormulaCachesShareTheExistingExplicitErrorMapping(string code)
    {
        var cells = Cell("error", code, "") + Cell("error", code, "table:formula=\"of:=[.A1]\"")
            + Cell("string", code, "") + Cell("string", code, "table:formula=\"of:=&quot;" + code + "&quot;\"");
        using var input = Source(cells); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true))
        {
            var values = SpreadsheetFormulaTests.Cells(zip); Assert.Equal(4, values.Length);
            Assert.Equal("e", (string?)values[0].Attribute("t")); Assert.Equal(code, values[0].Element(S + "v")?.Value); Assert.Null(values[0].Element(S + "f"));
            Assert.Equal("e", (string?)values[1].Attribute("t")); Assert.Equal(code, values[1].Element(S + "v")?.Value); Assert.Equal("A1", values[1].Element(S + "f")?.Value);
            Assert.Equal("inlineStr", (string?)values[2].Attribute("t")); Assert.Equal(code, values[2].Descendants(S + "t").Single().Value);
            Assert.Equal("str", (string?)values[3].Attribute("t")); Assert.Equal(code, values[3].Element(S + "v")?.Value);
        }
        using var legacy = Source(cells.Replace("office:value-type=\"error\"", "office:value-type=\"string\" calcext:value-type=\"error\"", StringComparison.Ordinal));
        using var control = await SpreadsheetFormulaTests.Convert(legacy); Assert.Equal(control.ToArray(), output.ToArray());
        using var displayed = Source(LegacyError("", code, "") + LegacyError("", code, "table:formula=\"of:=[.A1]\"")
            + Cell("string", code, "") + Cell("string", code, "table:formula=\"of:=&quot;" + code + "&quot;\""));
        using var fromDisplay = await SpreadsheetFormulaTests.Convert(displayed); Assert.Equal(control.ToArray(), fromDisplay.ToArray());
    }

    [Theory]
    [InlineData("#SPILL!")] [InlineData("#n/a")] [InlineData("Err:532")] [InlineData("")] [InlineData("text")]
    public Task UnqualifiedErrorPayloadsFailUnderBothPolicies(string code)
        => Reject(Cell("error", code, ""), "1.4", ConversionFailure.UnsupportedContent);

    [Theory]
    [InlineData("1.2")] [InlineData("1.3")]
    public Task OnlyTheContentVersionCanAuthorizeTheNativeErrorDomain(string version)
        => Reject(Cell("error", "#N/A", ""), version, ConversionFailure.UnsupportedContent);

    [Theory]
    [InlineData("office:value=\"1\"")] [InlineData("office:boolean-value=\"true\"")]
    [InlineData("office:date-value=\"2026-01-01\"")] [InlineData("office:time-value=\"PT1H\"")]
    [InlineData("office:currency=\"EUR\"")]
    public Task NativeErrorValuesCannotCarryConflictingScalarAttributes(string attribute)
        => Reject(Cell("error", "#N/A", attribute), "1.4", ConversionFailure.InvalidInput);

    [Theory]
    [InlineData("<table:table-cell office:value-type=\"error\"><text:p>#N/A</text:p></table:table-cell>")]
    [InlineData("<table:table-cell office:value-type=\"error\" office:error=\"#N/A\"/>")]
    [InlineData("<table:table-cell office:value-type=\"error\" office:error=\"#N/A\" office:string-value=\"#N/A\"/>")]
    public Task AmbiguousDisplayOnlyAndProseAttributeEncodingsAreNotGuessed(string cell)
        => Reject(cell, "1.4", ConversionFailure.UnsupportedContent);

    [Theory]
    [InlineData("caption")]
    [InlineData("#SPILL!")]
    [InlineData("Err:529")]
    [InlineData("#DIV/0!</text:p><text:p>#N/A")]
    [InlineData("")]
    public Task LegacyEmptyScalarsNeedOneRecognizedErrorResult(string display)
        => Reject(LegacyError("", display, "table:formula=\"of:=NA()\""), "1.3", ConversionFailure.UnsupportedContent);

    [Fact]
    public Task NativeErrorStillRequiresANonemptyScalarWhenAnExtensionAndDisplayArePresent()
        => Reject("""
            <table:table-cell office:value-type="error" calcext:value-type="error" office:string-value=""><text:p>#N/A</text:p></table:table-cell>
            """, "1.4", ConversionFailure.UnsupportedContent);

    [Theory]
    [InlineData("", "Err:502", "#VALUE!")] [InlineData("", "Err:504", "#VALUE!")]
    [InlineData("", "Err:508", "#VALUE!")] [InlineData("", "Err:509", "#VALUE!")]
    [InlineData("", "Err:510", "#VALUE!")] [InlineData("", "Err:511", "#VALUE!")]
    [InlineData("", "Err:518", "#N/A")]
    [InlineData("", "Err:522", "#VALUE!")]
    [InlineData("", "Err:523", "#NUM!")]
    [InlineData("", "#ADDIN?", "#NAME?")] [InlineData("", "#MACRO?", "#NAME?")]
    [InlineData("#REF!", "Err:502", "#REF!")]
    public async Task CalcSpecificErrorOrConflictingDisplayRequiresDiagnosedLoss(string scalar, string display, string code)
    {
        using var input = Source(LegacyError(scalar, display, "table:formula=\"of:=NA()\""));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal("A1", warning.Cell);
        if (scalar.Length == 0)
        {
            Assert.Contains(display, warning.Message, StringComparison.Ordinal);
            Assert.Contains(code, warning.Message, StringComparison.Ordinal);
        }
        else { Assert.Contains("differs from its scalar", warning.Message, StringComparison.Ordinal); }
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("e", (string?)cell.Attribute("t"));
        Assert.Equal(code, cell.Element(S + "v")?.Value);
        Assert.Equal("NA()", cell.Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData("<text:p>different caption</text:p>", "differs from its scalar")]
    [InlineData("<text:p><text:span text:style-name=\"Rich\">#N/A</text:span></text:p>", "Rich formatting")]
    public async Task DisplayLossNeedsPermissionAndRetainsTheTypedValueFormulaAndCellStyle(string display, string message)
    {
        var cell = "<table:table-cell office:value-type=\"error\" office:string-value=\"#N/A\" table:style-name=\"Cell\" table:formula=\"of:=[.B1]\">" + display + "</table:table-cell>";
        using var input = Source(cell); await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var value = SpreadsheetFormulaTests.Cells(zip).Single();
        Assert.Equal("e", (string?)value.Attribute("t")); Assert.Equal("#N/A", value.Element(S + "v")?.Value); Assert.Equal("B1", value.Element(S + "f")?.Value);
        var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var format = styles.Descendants(S + "cellXfs").Single().Elements().ElementAt((int?)value.Attribute("s") ?? 0);
        var fill = styles.Descendants(S + "fills").Single().Elements().ElementAt((int?)format.Attribute("fillId") ?? 0);
        Assert.Equal("FF12AB34", (string?)fill.Descendants(S + "fgColor").Single().Attribute("rgb")); Assert.Empty(value.Descendants(S + "r"));
    }

    [Fact]
    public async Task RepeatedStyledErrorsAndMatchingExtensionKeepTheirNativeIdentities()
    {
        using var input = Source(Cell("error", "#REF!", "calcext:value-type=\"error\" table:style-name=\"Cell\" table:number-columns-repeated=\"2\""));
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var values = SpreadsheetFormulaTests.Cells(zip);
        Assert.Equal(new[] { "A1", "B1" }, values.Select(c => (string?)c.Attribute("r")));
        Assert.All(values, value => { Assert.Equal("e", (string?)value.Attribute("t")); Assert.Equal("#REF!", value.Element(S + "v")?.Value); Assert.NotEqual("0", (string?)value.Attribute("s")); Assert.Null(value.Element(S + "f")); });
    }

    [Fact]
    public async Task NativeErrorInputAdmissionsAndCancellationRefundTheBorrowedRoot()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("native-errors.ods.xml");
        using (var source = new ZipArchive(new MemoryStream(fixture.Input, false), ZipArchiveMode.Read))
        {
            XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            var manifest = SpreadsheetConversionTests.ReadXml(source, "META-INF/manifest.xml");
            Assert.Equal("1.4", (string?)manifest.Root?.Attribute(m + "version"));
            Assert.Equal("1.4", (string?)manifest.Descendants(m + "file-entry").Single(e => (string?)e.Attribute(m + "full-path") == "/").Attribute(m + "version"));
        }
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    private static string Cell(string type, string code, string attributes)
        => "<table:table-cell office:value-type=\"" + type + "\" office:string-value=\"" + code + "\" " + attributes + "/>";

    private static string LegacyError(string scalar, string display, string attributes)
        => "<table:table-cell office:value-type=\"string\" calcext:value-type=\"error\" office:string-value=\"" + scalar + "\" "
            + attributes + "><text:p>" + display + "</text:p></table:table-cell>";

    private static MemoryStream Source(string cells)
    {
        const string styles = "<office:automatic-styles><style:style style:name=\"Cell\" style:family=\"table-cell\"><style:table-cell-properties fo:background-color=\"#12AB34\"/></style:style><style:style style:name=\"Rich\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style></office:automatic-styles>";
        using var original = SpreadsheetStyleTests.Package("", styles, "<table:table xmlns:calcext=\"urn:org:documentfoundation:names:experimental:calc:xmlns:calcext:1.0\" table:name=\"Errors\"><table:table-column table:number-columns-repeated=\"4\"/><table:table-row>" + cells + "</table:table-row></table:table>");
        return OdfVersionTests.Versioned(original.ToArray());
    }

    private static async Task Reject(string cell, string version, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(cell);
            if (version != "1.4")
            {
                using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
                {
                    const string part = "content.xml"; XNamespace o = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
                    var content = SpreadsheetConversionTests.ReadXml(zip, part); content.Root?.SetAttributeValue(o + "version", version);
                    zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); content.Save(stream);
                }
                input.Position = 0;
            }
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
            Assert.Equal(failure, error.Failure); Assert.Equal("content.xml", error.Diagnostic.Part); Assert.Equal("Errors", error.Diagnostic.Sheet); Assert.Equal("A1", error.Diagnostic.Cell);
            Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        }
    }
}
