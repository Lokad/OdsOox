using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetOrderStatisticTests
{
    [Theory]
    [InlineData("SMALL([.B1:.F1];[.H1])", "SMALL(B1:F1,INT(H1))")]
    [InlineData("LARGE([.B1:.F1];[.H1])", "LARGE(B1:F1,ROUNDUP(H1,0))")]
    [InlineData("SMALL(([.B1:.C1]~[.E1:.F1]);2.1)", "SMALL((B1:C1,E1:F1),INT(2.1))")]
    [InlineData("LARGE([.B1:.F1]![.C1:.E1];2)", "LARGE(B1:F1 C1:E1,ROUNDUP(2,0))")]
    [InlineData("SMALL([.$B:.$F];2)", "SMALL($B:$F,INT(2))")]
    [InlineData("LARGE([$First.$B$1:$Last.$F$1];2)", "LARGE('First:Last'!$B$1:$F$1,ROUNDUP(2,0))")]
    [InlineData("SMALL([.B1:.F1];SUM([.H1:.H2]))", "SMALL(B1:F1,INT(SUM(H1:H2)))")]
    [InlineData("LARGE([.B1:.F1];SMALL([.H1:.H2];1))", "LARGE(B1:F1,ROUNDUP(SMALL(H1:H2,INT(1)),0))")]
    [InlineData("TRIMMEAN(([.B1:.C1]~[.E1:.F1]);0.5)", "TRIMMEAN((B1:C1,E1:F1),0.5)")]
    [InlineData("TRIMMEAN([.B1:.F1]![.C1:.E1];0.5)", "TRIMMEAN(B1:F1 C1:E1,0.5)")]
    [InlineData("TRIMMEAN({1;2|3;4};0.5)", "TRIMMEAN({1,2;3,4},0.5)")]
    [InlineData("TRIMMEAN([$First.$A$1:$Last.$A$5];0.5)", "TRIMMEAN('First:Last'!$A$1:$A$5,0.5)")]
    public async Task ArgumentsRetainGroupingAndScalarReductions(string source, string expected)
    {
        using var input = Source(source);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c"));
            Assert.Equal(expected, cell.Element(s + "f")?.Value); Assert.Equal("987.125", cell.Element(s + "v")?.Value);
        });
    }

    [Theory]
    [InlineData("SMALL")]
    [InlineData("LARGE")]
    [InlineData("TRIMMEAN")]
    public async Task ExactlyTwoNonemptyArgumentsAreRequired(string function)
    {
        foreach (var arguments in new[] { "", "1", ";1", "1;", "1;2;3", "1;;2" })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(function + "(" + arguments + ")"); using var output = new MemoryStream();
                using var budget = new TrackingBudget(8 * 1024 * 1024);
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                    new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData("[.H1:.H2]")]
    [InlineData("([.H1:.H2])+0")]
    [InlineData("ABS([.H1:.H2])")]
    [InlineData("([.H1]~[.H2])")]
    [InlineData("[$First.H1:$Last.H1]")]
    public async Task ArrayRanksHaveAnExplicitLossPolicy(string rank)
    {
        foreach (var function in new[] { "SMALL", "LARGE", "TRIMMEAN" })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(function + "([.B1:.F1];" + rank + ")"); using var output = new MemoryStream();
                using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
                var operation = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
                if (policy == UnsupportedContentHandling.Strict)
                { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
                else
                {
                    await operation; output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                    Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f"));
                    Assert.Equal("987.125", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "v")).Value);
                }
                Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Fact]
    public async Task TrimmedMeanDiagnosesStacksBeyondTheNativeRowLimit()
    {
        using var input = Source("TRIMMEAN(([.$A:.$A]~[$Last.A1]);0.5)");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData(62)]
    [InlineData(63)]
    public async Task AddedRoundingCountsTowardNativeFunctionNesting(int outer)
    {
        foreach (var function in new[] { "SMALL", "LARGE" })
        {
            var expression = string.Concat(Enumerable.Repeat("ABS(", outer)) + function + "(7;1)" + new string(')', outer);
            using var input = Source(expression); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var operation = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            if (outer == 63)
            { Assert.Equal(ConversionFailure.UnsupportedInput, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
            else { await operation; }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedRanksRefundRefusedAndCanceledAdmissions(bool cancel)
    {
        using var input = Source("SMALL([.B1:.F1];LARGE([.H1:.H2];1))");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Fact]
    public async Task NamedRanksAndRepeatedCellsUseTheSharedCompiler()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Order"><table:table-row table:number-rows-repeated="2">
            <table:table-cell table:number-columns-repeated="2" table:formula="of:=Measure" office:value-type="float" office:value="987.125"/>
            </table:table-row></table:table><table:named-expressions>
            <table:named-range table:name="Values" table:cell-range-address="$Order.$C$1:.$G$1"/>
            <table:named-expression table:name="Rank" table:expression="of:=1.9"/>
            <table:named-expression table:name="Measure" table:expression="of:=SMALL(Values;Rank)+LARGE(Values;Rank)"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName")
                .ToDictionary(n => (string?)n.Attribute("name") ?? "", n => n.Value);
            Assert.Equal("SMALL(Values,INT(Rank))+LARGE(Values,ROUNDUP(Rank,0))", names["Measure"]);
            var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").ToArray(); Assert.Equal(4, cells.Length);
            Assert.All(cells, c => { Assert.Equal("Measure", c.Element(s + "f")?.Value); Assert.Equal("987.125", c.Element(s + "v")?.Value); });
        });
    }

    private static MemoryStream Source(string expression)
        => SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "", "First", "Last");
}

public sealed class OrderStatisticFixture() : SemanticFeatureFixture("order-statistics.ods.xml", "features/order-statistics-expectations.json", ["content", "calculations"]);

public sealed class OrderStatisticIntentTests(OrderStatisticFixture fixture) : IClassFixture<OrderStatisticFixture>
{
    [Theory]
    [InlineData("small-rounding")]
    [InlineData("large-rounding")]
    [InlineData("wrong-direction")]
    [InlineData("data-axis")]
    [InlineData("rank-binding")]
    [InlineData("error-mask")]
    [InlineData("snapshot")]
    [InlineData("constant")]
    [InlineData("live-sheet")]
    public Task ChangedRankingsFailWithoutRelyingOnCaches(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S;
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var address = mutation switch { "small-rounding" => "I6", "large-rounding" => "J5", "wrong-direction" => "I3", "error-mask" => "I7", "constant" => "I36", _ => "I1" };
            var formula = doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address).Element(s + "f") ?? throw new InvalidDataException();
            var before = formula.Value;
            formula.Value = mutation switch
            {
                "small-rounding" => "SMALL(B6:F6,H6)",
                "large-rounding" => "LARGE(B5:F5,H5)",
                "wrong-direction" => "SMALL(B3:F3,ROUNDUP(H3,0))",
                "data-axis" => before.Replace("B1:F1", "B1:E1", StringComparison.Ordinal),
                "rank-binding" => before.Replace("H1", "G1", StringComparison.Ordinal),
                "error-mask" => "IFERROR(" + before + ",0)",
                "snapshot" => "1",
                "constant" => before.Replace("(7,", "(8,", StringComparison.Ordinal),
                _ => before.Replace("SMALL(", "LARGE(", StringComparison.Ordinal)
            };
            Assert.NotEqual(before, formula.Value);
            if (mutation == "live-sheet")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/live.xml", "worksheet", doc); }
            else { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "calculations"));
    });

    [Fact]
    public Task CacheChangesFailContentWhileRankingsStillPass() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "I1").Element(s + "v")?.SetValue("0");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "calculations"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });
}
