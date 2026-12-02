using System.IO.Compression;
using System.Text.Json.Nodes;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SumProductFixture() : SemanticFeatureFixture("sumproduct.ods.xml", "features/sumproduct-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetSumProductIntentTests(SumProductFixture fixture) : IClassFixture<SumProductFixture>
{
    [Theory]
    [InlineData("first-cell", "J1")]
    [InlineData("scalar-minimum", "J1")]
    [InlineData("scalar-maximum", "J1")]
    [InlineData("logical", "J3")]
    [InlineData("numeric-text", "J3")]
    [InlineData("error", "J4")]
    [InlineData("shape", "J11")]
    [InlineData("broadcast", "J15")]
    [InlineData("nested", "J24")]
    [InlineData("snapshot", "J2")]
    [InlineData("array-kind", "J1")]
    [InlineData("array-binding", "J1")]
    [InlineData("live-sheet", "J2")]
    public Task LiveCalculationMutationsLeaveSavedContentIntact(string mutation, string address) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var cell = doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address);
            var formula = cell.Element(s + "f") ?? throw new InvalidDataException(); var before = formula.Value;
            if (mutation == "array-kind") { formula.Attribute("t")?.Remove(); formula.Attribute("ref")?.Remove(); }
            else if (mutation == "array-binding") { formula.SetAttributeValue("ref", "J2"); }
            else
            {
                formula.Value = mutation switch
                {
                    "first-cell" => "SUMPRODUCT(N(A1:B3))",
                    "scalar-minimum" => "SUMPRODUCT(MIN(A1:B3))",
                    "scalar-maximum" => "SUMPRODUCT(MAX(A1:B3))",
                    "logical" => "SUMPRODUCT(G1:G7,H1:H7)",
                    "numeric-text" => "SUMPRODUCT(IFERROR(G1:G7*1,0),H1:H7)",
                    "error" => "SUMPRODUCT(IFERROR(G1:G8*1,0),H1:H8)",
                    "shape" => before.Replace("D1:E3", "D1:D3", StringComparison.Ordinal),
                    "broadcast" => before.Replace("D1:E1", "D1", StringComparison.Ordinal),
                    "nested" => before.Replace("A1:A3", "A1", StringComparison.Ordinal),
                    "snapshot" => "SUMPRODUCT(A1:B3*0+D1:E3*0)+133",
                    _ => before.Replace("D1:E3", "D1:E2", StringComparison.Ordinal)
                };
                Assert.NotEqual(before, formula.Value);
            }
            if (mutation == "live-sheet")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/live.xml", "worksheet", doc); }
            else { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "calculations"));
        if (mutation == "snapshot")
        {
            var original = JsonNode.Parse(File.ReadAllBytes(expected)) ?? throw new InvalidDataException();
            var cases = original["spreadsheets"]?["calculations"]?["calculations"]?["cases"]?.AsArray() ?? throw new InvalidDataException();
            foreach (var item in cases) { item?.AsObject().Remove("probes"); }
            var originalOnly = Path.ChangeExtension(path, ".json");
            try { File.WriteAllText(originalOnly, original.ToJsonString()); Assert.Empty(ContentExpectations.Check(path, originalOnly, "calculations")); }
            finally { File.Delete(originalOnly); }
        }
    });

    [Fact]
    public Task CacheChangesFailOnlySavedContent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "J1").Element(s + "v")?.SetValue("0");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "calculations"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentTypedArithmeticStillPasses() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var formula = doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "J2").Element(s + "f") ?? throw new InvalidDataException();
            formula.Value = "SUMPRODUCT(A1:B3*D1:E3)";
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "calculations"));
    });
}

public sealed class SpreadsheetSumProductConversionTests
{
    [Theory]
    [InlineData("")]
    [InlineData(";1")]
    [InlineData("1;")]
    [InlineData("1;;2")]
    public async Task ArgumentsMustBeNonempty(string arguments)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("SUMPRODUCT(" + arguments + ")"); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(126, "1", "1", 1)]
    [InlineData(127, "1", "1", 0)]
    [InlineData(128, "1", "1", 0)]
    [InlineData(255, "1", "1", 0)]
    [InlineData(255, "[.B1:.B2]", "IF(ISTEXT(B1:B2),0,B1:B2*1)", 0)]
    public async Task WideCallsKeepEveryFactor(int count, string operand, string nativeOperand, int scopes)
    {
        using var input = Source("SUMPRODUCT(" + string.Join(';', Enumerable.Repeat(operand, count)) + ")");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var s = SpreadsheetPrintTests.S;
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "f"));
        Assert.Equal(scopes, formula.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length - 1);
        if (scopes == 0) { Assert.Equal("SUMPRODUCT(" + string.Join(',', Enumerable.Repeat(nativeOperand, count)) + ")", formula.Value); }
        Assert.Equal("array", (string?)formula.Attribute("t"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WideComputedCallsKeepSiblingScopes(bool nested)
    {
        const int count = 128;
        var expression = "SUMPRODUCT(" + string.Join(';', Enumerable.Repeat("([.B1]+0)", count)) + ")";
        if (nested) { expression = "SUMPRODUCT(" + expression + ";2)"; }
        using var input = Source(expression);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f"));
        Assert.StartsWith("SUMPRODUCT(", formula.Value, StringComparison.Ordinal);
        Assert.Equal(count, formula.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length - 1);
        Assert.Equal("array", (string?)formula.Attribute("t"));
    }

    [Theory]
    [InlineData("@+1;2", "SUMPRODUCT((SUMPRODUCT(", ")*1,2)")]
    [InlineData("2;@+1", "SUMPRODUCT(2,(SUMPRODUCT(", ")*1)")]
    [InlineData("IF(TRUE();@;0);2", "SUMPRODUCT((IF(TRUE(),SUMPRODUCT(", ")*1,2)")]
    [InlineData("IF([.C1]>0;@;NA());2", "SUMPRODUCT((IF(C1>0,SUMPRODUCT(", ",NA()))*1,2)")]
    [InlineData("IF([.C1]>0;@;\"2\");2", "_xlfn.LET(", null)]
    [InlineData("@+1;[.C1]", "_xlfn.LET(", null)]
    [InlineData("IF([.C1:.C2]>0;@;0);2", "_xlfn.LET(", null)]
    public async Task WideComputedWrappersPreserveNumericScopeAndTypedExclusions(string operands, string prefix, string? suffix)
    {
        var wide = "SUMPRODUCT(" + string.Join(';', Enumerable.Repeat("([.B1]+0)", 128)) + ")";
        using var input = Source("SUMPRODUCT(" + operands.Replace("@", wide, StringComparison.Ordinal) + ")");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f"));
        Assert.StartsWith(prefix, formula.Value, StringComparison.Ordinal);
        if (suffix is not null) { Assert.EndsWith(suffix, formula.Value, StringComparison.Ordinal); }
        Assert.Equal(suffix is null ? 129 : 128, formula.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length - 1);
        Assert.Equal("array", (string?)formula.Attribute("t"));
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public async Task GeneratedCallsShareTheNativeNestingLimit(int depth, bool supported)
    {
        using var input = Source(string.Concat(Enumerable.Repeat("ABS(", depth)) + "SUMPRODUCT(2;3)" + new string(')', depth));
        if (supported) { using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); }
        else
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(input));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        }
    }

    [Theory]
    [InlineData(255, "IF(TRUE();1;0)")]
    [InlineData(256, "1")]
    public async Task FormulaLengthAndArgumentBoundsNeverEmitApparentSuccess(int count, string operand)
    {
        using var input = Source("SUMPRODUCT(" + string.Join(';', Enumerable.Repeat(operand, count)) + ")");
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(input));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
    }

    [Fact]
    public async Task ArrayExpressionsAlsoReduceToScalarValidationPredicates()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations><table:content-validation table:name="V" table:condition="of:is-true-formula(SUMPRODUCT(IF([.$A$1:.$A$3]&gt;0;[.$A$1:.$A$3];0))&gt;0)" table:allow-empty-cell="false"/></table:content-validations>
            <table:table table:name="First"><table:table-row><table:table-cell office:value-type="float" office:value="1"/></table:table-row>
            <table:table-row><table:table-cell office:value-type="float" office:value="2"/></table:table-row>
            <table:table-row><table:table-cell office:value-type="float" office:value="3"/><table:table-cell table:content-validation-name="V" office:value-type="float" office:value="0"/></table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var s = SpreadsheetPrintTests.S;
        Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
        Assert.Contains(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"), name => name.Value.Contains("SUMPRODUCT(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MatrixStateRefundsEveryRefusedOrCancelledAdmission(bool cancel)
    {
        var prepared = await FeatureFixtureSource.CreateAsync("sumproduct.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(prepared.Input, SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task MatrixStateRemainsOwnedThroughCancelledSheetIo()
    {
        var prepared = await FeatureFixtureSource.CreateAsync("sumproduct.ods.xml"); using var input = new MemoryStream(prepared.Input, false);
        using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "xl/worksheets/sheet1.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0); cancellation.Cancel();
        Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); Assert.False(output.Disposed); Assert.True(input.CanRead);
    }

    private static MemoryStream Source(string expression)
        => SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
}
