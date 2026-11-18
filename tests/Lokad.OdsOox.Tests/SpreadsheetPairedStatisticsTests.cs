using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PairedStatisticsFixture() : SemanticFeatureFixture("paired-statistics.ods.xml",
    "features/paired-statistics-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetPairedStatisticsTests(PairedStatisticsFixture fixture) : IClassFixture<PairedStatisticsFixture>
{
    [Theory]
    [InlineData("P1", "COVAR(", "CORREL(", "calculations")]
    [InlineData("N1", "=IFERROR(ROWS(", "=IFERROR(COLUMNS(", "calculations")]
    [InlineData("N2", "H2:L2", "H2:K2", "calculations")]
    [InlineData("N1", "987.125", "99", "content")]
    public Task ChecksLivePairedCalculationsAndSavedValuesIndependently(string address, string token, string replacement, string changed)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/worksheets/sheet1.xml";
                var s = SpreadsheetPrintTests.S;
                var document = SpreadsheetConversionTests.ReadXml(zip, part);
                var cell = document.Descendants(s + "c").Single(node => (string?)node.Attribute("r") == address);
                var element = cell.Element(s + (changed == "content" ? "v" : "f")) ?? throw new InvalidDataException();
                Assert.Contains(token, element.Value, StringComparison.Ordinal);
                element.Value = element.Value.Replace(token, replacement, StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/selected.xml", "worksheet", document);
            }
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in new[] { "content", "calculations" })
            {
                var differences = ContentExpectations.Check(path, expected, intent);
                if (intent == changed) { Assert.NotEmpty(differences); }
                else { Assert.Empty(differences); }
            }
        });

    [Theory]
    [InlineData("CORREL([.B1:.C1])", ConversionFailure.InvalidInput)]
    [InlineData("COVAR([.B1:.C1];;[.D1:.E1])", ConversionFailure.InvalidInput)]
    [InlineData("PEARSON([.B1:.C1];[.D1:.E1];[.F1:.G1])", ConversionFailure.InvalidInput)]
    [InlineData("CORREL(([.B1]~[.C1]);[.D1:.E1])", ConversionFailure.UnsupportedContent)]
    [InlineData("PEARSON([$North.$B$2:$South.$D$4];[.H1:.J3])", ConversionFailure.UnsupportedContent)]
    public async Task RejectsMalformedCallsAndDiagnosesNonrectangularOperands(string expression, ConversionFailure failure)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "5"), "");
        using var target = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, target, budget, sink, CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(0, budget.Current);
        if (failure != ConversionFailure.UnsupportedContent) { return; }

        source.Position = 0;
        target.SetLength(0);
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var s = SpreadsheetPrintTests.S;
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "f"));
        Assert.Equal("5", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "v")).Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task NamedRangesRemainLiveOperandsOfPairedStatistics()
    {
        using var source = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Pairs"><table:table-row>
            <table:table-cell table:formula="of:=Correlation" office:value-type="float" office:value="5"/>
            </table:table-row></table:table>
            <table:named-expressions>
            <table:named-range table:name="LeftValues" table:cell-range-address="$Pairs.$B$1:.$B$4"/>
            <table:named-range table:name="RightValues" table:cell-range-address="$Pairs.$C$1:.$C$4"/>
            <table:named-expression table:name="Correlation" table:expression="of:=CORREL(LeftValues;RightValues)"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var definitions = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName")
                .ToDictionary(node => (string?)node.Attribute("name") ?? "");
            Assert.Equal("'Pairs'!$B$1:$B$4", definitions["LeftValues"].Value);
            Assert.Equal("'Pairs'!$C$1:$C$4", definitions["RightValues"].Value);
            var formula = definitions["Correlation"].Value;
            Assert.Contains(",LeftValues,", formula, StringComparison.Ordinal);
            Assert.Contains(",RightValues,", formula, StringComparison.Ordinal);
            Assert.Contains("CORREL(", formula, StringComparison.Ordinal);
        });
    }
}
