using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationDefaultBaseTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("[.B2:.B4]")]
    [InlineData("[.A1:.A2]")]
    [InlineData("[$Other.B2:.B4]")]
    [InlineData("[.B2:.C4]")]
    [InlineData("[Entry.B2:.B4]")]
    [InlineData("[.$A$1:.$A$3]")]
    public async Task OmittedBaseMatchesAnExplicitFirstSheetA1Base(string expression)
    {
        using var implicitSource = SpreadsheetValidationSourceTests.SourceWithoutBase(expression);
        using var explicitSource = Source(expression, "$Entry.$A$1", "<table:table-cell table:content-validation-name=\"Rule\"/>");
        using var actual = await SpreadsheetFormulaTests.Convert(implicitSource); using var expected = await SpreadsheetFormulaTests.Convert(explicitSource);
        await SpreadsheetFormulaTests.Validate(actual);
        using var a = new ZipArchive(actual, ZipArchiveMode.Read, true); using var b = new ZipArchive(expected, ZipArchiveMode.Read, true);
        var native = Assert.Single(SpreadsheetFormulaTests.Read(a, "xl/workbook.xml").Descendants(S + "definedName"));
        Assert.Equal(Assert.Single(SpreadsheetFormulaTests.Read(b, "xl/workbook.xml").Descendants(S + "definedName")).Value, native.Value);
        Assert.Single(SpreadsheetPrintTests.Sheet(a).Descendants(S + "dataValidation"));
    }

    [Theory]
    [InlineData("[$Other.B2:.B4]")]
    [InlineData("[Entry.B2:.B4]")]
    public async Task AFirstBindingOnAnotherSheetStillUsesTheFirstSourceSheet(string expression)
    {
        using var implicitSource = Source(expression, null, "<table:table-cell/>");
        using var explicitSource = Source(expression, "$Entry.$A$1", "<table:table-cell/>");
        using var actual = await SpreadsheetFormulaTests.Convert(implicitSource); using var expected = await SpreadsheetFormulaTests.Convert(explicitSource);
        Assert.Equal(expected.ToArray(), actual.ToArray()); await SpreadsheetFormulaTests.Validate(actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnusedDefinitionsAreCompiledAndDisplacementStillRequiresPermission(bool bound)
    {
        var cell = bound ? "<table:table-cell table:content-validation-name=\"Rule\"/>" : "<table:table-cell/>";
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("[Other.B2:.B4]", null, cell, bound); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var task = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { var error = await Assert.ThrowsAsync<ConversionException>(() => task); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); }
            else
            {
                await task; Assert.Equal(bound ? 3 : 1, sink.Diagnostics.Count); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
                Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("[.$XFE$1]", ConversionDiagnosticCode.FormatLimit, false)]
    [InlineData("[.$A$1048577]", ConversionDiagnosticCode.FormatLimit, false)]
    [InlineData("[.$A$0]", ConversionDiagnosticCode.InvalidContent, false)]
    [InlineData("[.$XFE$1]", ConversionDiagnosticCode.FormatLimit, true)]
    [InlineData("[.$A$1048577]", ConversionDiagnosticCode.FormatLimit, true)]
    [InlineData("[.$A$0]", ConversionDiagnosticCode.InvalidContent, true)]
    public async Task DeferredBoundsAreCheckedForUsedAndUnusedDefinitions(string expression, ConversionDiagnosticCode code, bool bound)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetValidationSourceTests.SourceWithoutBase(expression, bound); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(code, error.Diagnostic.Code); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
        }
    }

    private static MemoryStream Source(string expression, string? basis, string firstCell)
        => Source(expression, basis, firstCell, true);

    [Theory]
    [InlineData(".D4")]
    [InlineData("Entry.D0")]
    [InlineData("Entry.D4:Entry.E5")]
    [InlineData("Missing.D4")]
    [InlineData("_OdsOoxValidation.D4")]
    public async Task SpecifiedAreaBasesMustNameOneOriginalCellEvenWhenTheAreaIsAbsolute(string basis)
    {
        foreach (var expression in new[] { "[.$A$1:.$A$3]", "[$Entry.$A$1:.$A$3]", "[$Other.A1:.A3]" })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(expression, basis, "<table:table-cell table:content-validation-name=\"Rule\"/>"); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
            }
        }
    }

    private static MemoryStream Source(string expression, string? basis, string firstCell, bool bindOther)
    {
        var attributes = basis is null ? "" : "table:base-cell-address=\"" + System.Security.SecurityElement.Escape(basis) + "\"";
        var rule = SpreadsheetValidationTests.Rule("cell-content-is-in-list(" + expression + ")", attributes, "");
        var body = "<table:content-validations>" + rule + "</table:content-validations>" + SpreadsheetValidationTests.Table("<table:table-row>" + firstCell + "</table:table-row>")
            + "<table:table table:name=\"Other\"><table:table-column/><table:table-row>" + (bindOther ? "<table:table-cell table:content-validation-name=\"Rule\"/>" : "<table:table-cell/>") + "</table:table-row></table:table>";
        return SpreadsheetStyleTests.Package("", "", body);
    }
}
