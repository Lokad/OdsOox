using System.IO.Compression;
using System.Security;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetRelativeNameTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("[.$F$6]", "!$F$6")]
    [InlineData("[.$A$1:.$B$2]", "!$A$1:$B$2")]
    [InlineData("[.$A:.$B]", "!$A:$B")]
    [InlineData("[.$1:.$2]", "!$1:$2")]
    public async Task AbsoluteAxesOnTheCallerSheetNeedNoRebasingAnchor(string expression, string native)
    {
        using var input = Source(expression, null); using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(native, SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").Single().Value);
    }

    [Theory]
    [InlineData("[$Entry.$A:.B]", "0,1")]
    [InlineData("[$Entry.$1:.2]", "1,0")]
    public async Task MixedWholeAxisRangesKeepBothEndpointsAsReferences(string expression, string fixedEndpoint)
    {
        using var input = Source(expression, "$Entry.$C$3"); using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").Single().Value;
        Assert.StartsWith("INDEX('Entry'!$A$1:$XFD$1048576," + fixedEndpoint + "):INDEX(", formula);
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("[$Entry.B2]", "[$Entry.B2]")]
    [InlineData("=SUM([$Entry.B2])", "SUM([$Entry.B2])")]
    [InlineData("LEN(\"https://example.invalid/a:b\")", "LEN(\"https://example.invalid/a:b\")")]
    [InlineData("IF(1;\"q:=value\";\"tail\")", "IF(1;\"q:=value\";\"tail\")")]
    [InlineData("LeftChoice:RightChoice", "LeftChoice:RightChoice")]
    [InlineData("calc:=[$Entry.B2]", "[$Entry.B2]")]
    public async Task DefaultAndAliasedNamedExpressionsKeepTheSameMeaning(string expression, string qualifiedBody)
    {
        using var input = Source(expression, "$Entry.$C$3", false); using var control = Source(qualifiedBody, "$Entry.$C$3");
        using var actual = await SpreadsheetFormulaTests.Convert(input); using var expected = await SpreadsheetFormulaTests.Convert(control);
        Assert.Equal(expected.ToArray(), actual.ToArray());
    }

    [Fact]
    public async Task DiscardedWhitespaceDoesNotBecomeANativeFormulaLengthQuota()
    {
        using var input = Source(new string(' ', 40_000) + "=42", null, false); using var control = Source("42", null);
        using var actual = await SpreadsheetFormulaTests.Convert(input); using var expected = await SpreadsheetFormulaTests.Convert(control);
        Assert.Equal(expected.ToArray(), actual.ToArray());
    }

    [Theory]
    [InlineData("$Entry.D4", 61, true)]
    [InlineData("$Entry.D4", 62, false)]
    [InlineData("$Entry.C3", 62, true)]
    [InlineData("$Entry.C3", 63, false)]
    public async Task NativeFunctionDepthIncludesRebasedReferenceFunctions(string reference, int sourceDepth, bool supported)
    {
        var formula = string.Concat(Enumerable.Repeat("ABS(", sourceDepth)) + "[" + reference + "]" + new string(')', sourceDepth);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(formula, "$Entry.$C$3"); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var task = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            if (supported)
            {
                await task; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                var definition = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").Single();
                Assert.Equal(64, FunctionDepth(definition.Value));
            }
            else
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => task);
                Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
            }
            Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
        }
    }

    [Theory]
    [InlineData("[$Entry.B2:$entry.C2]")]
    [InlineData("[Entry.B2:entry.C2]")]
    public async Task SameWorksheetIdentityIsCaseInsensitiveAcrossRebasedEndpoints(string expression)
    {
        using var input = Source(expression, "Entry.C3"); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").Single().Value;
        Assert.Contains("):INDEX(", formula);
    }

    [Theory]
    [InlineData(45, true)]
    [InlineData(100, false)]
    public async Task NativeLengthIncludesEveryExpandedReference(int count, bool supported)
    {
        var expression = "SUM(" + string.Join(';', Enumerable.Repeat("[$Entry.B2]", count)) + ")";
        Assert.True(expression.Length < 8192);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(expression, "$Entry.$C$3"); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var task = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            if (supported) { await task; }
            else { var error = await Assert.ThrowsAsync<ConversionException>(() => task); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); }
            Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Entry.C3:Entry.D4")]
    [InlineData(".C3")]
    [InlineData("Entry.A0")]
    [InlineData("Missing.C3")]
    public async Task RelativeDefinitionsRequireAValidSingleCellBase(string? address)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("[$Entry.B2]", address); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    private static MemoryStream Source(string expression, string? baseAddress) => Source(expression, baseAddress, true);

    private static MemoryStream Source(string expression, string? baseAddress, bool prefix)
    {
        var basis = baseAddress is null ? "" : " table:base-cell-address=\"" + SecurityElement.Escape(baseAddress) + "\"";
        var definitions = "<table:named-expressions><table:named-expression xmlns:calc=\"urn:oasis:names:tc:opendocument:xmlns:of:1.2\" table:name=\"Relative\" table:expression=\"" + (prefix ? "of:=" : "")
            + SecurityElement.Escape(expression) + "\"" + basis + "/></table:named-expressions>";
        return SpreadsheetStyleTests.Package("", "", definitions + "<table:table table:name=\"Entry\"><table:table-column/><table:table-row><table:table-cell table:formula=\"of:=Relative\" office:value-type=\"float\" office:value=\"99\"/></table:table-row></table:table>");
    }

    private static int FunctionDepth(string expression)
    {
        var stack = new Stack<bool>(); var depth = 0; var maximum = 0;
        for (var i = 0; i < expression.Length; i++)
        {
            if (expression[i] == '(')
            {
                var function = i > 0 && char.IsLetter(expression[i - 1]); stack.Push(function);
                if (function) { maximum = Math.Max(maximum, ++depth); }
            }
            else if (expression[i] == ')' && stack.Pop()) { depth--; }
        }
        return maximum;
    }
}
