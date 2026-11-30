using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class StudentTestFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task StudentTestAliasesKeepLiveTypedSamplesAndSavedResults()
    {
        using var input = Source(
            "TTEST({1;TRUE;\"3\";5};{2;FALSE();5;6};[.A1];[.B1])",
            "COM.MICROSOFT.T.TEST({1;TRUE;\"3\";5};{2;FALSE();5;6};[.A1];[.B1])");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(package).Where(c => c.Element(S + "f") is not null).ToArray();
        Assert.Equal(2, cells.Length);
        var formulas = cells.Select(c => c.Element(S + "f") ?? throw new InvalidOperationException()).ToArray();
        Assert.Equal(formulas[0].Value, formulas[1].Value);
        Assert.All(formulas, f => Assert.Equal("array", (string?)f.Attribute("t")));
        Assert.Contains("{1,TRUE,\"3\",5}", formulas[0].Value);
        Assert.Contains("{2,FALSE,5,6}", formulas[0].Value);
        Assert.Contains("TTEST(", formulas[0].Value);
        Assert.All(cells, c => Assert.Equal("0.25", (string?)c.Element(S + "v")));
    }

    [Fact]
    public async Task ADefinedProbabilityBindsTheSourceSamples()
    {
        using var input = Source("""
            <table:named-expressions>
              <table:named-expression table:name="Paired_Result" table:base-cell-address="$Test.$A$1"
                table:expression="of:=TTEST([$Test.$A$1:.$A$3];[$Test.$B$1:.$B$3];2;1)"/>
            </table:named-expressions>
            """, ["Paired_Result+1"]);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var definition = Assert.Single(SpreadsheetConversionTests.ReadXml(package, "xl/workbook.xml")
            .Descendants(S + "definedName"), n => (string?)n.Attribute("name") == "Paired_Result");
        Assert.StartsWith("SUMPRODUCT(", definition.Value);
        Assert.Contains("TTEST(", definition.Value);
        Assert.Contains("$A$1:$A$3", definition.Value);
        Assert.Contains("$B$1:$B$3", definition.Value);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(package), c => c.Element(S + "f") is not null);
        Assert.Equal("Paired_Result+1", (string?)cell.Element(S + "f"));
    }

    [Fact]
    public async Task AConditionalCallerAndAConditionalSampleShareTheComparisonScope()
    {
        using var input = Source(
            "IF([.A1]>1;TTEST([.A1:.A3];[.B1:.B3];2;1);-10)",
            "TTEST(IF([.A1]>1;[.A1:.A3];[.B1:.B3]);[.B1:.B3];2;2)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formulas = SpreadsheetFormulaTests.Cells(package).Select(c => c.Element(S + "f")).OfType<XElement>().ToArray();
        Assert.Equal(2, formulas.Length);
        Assert.All(formulas, formula =>
        {
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.StartsWith("_xlfn.LET(", formula.Value);
            Assert.DoesNotContain("_xlfn.LET(", formula.Value["_xlfn.LET(".Length..]);
            Assert.Contains("STANDARDIZE(", formula.Value);
            Assert.Contains("TTEST(", formula.Value);
        });
    }

    [Fact]
    public async Task AReferenceUnionRequiresLossPermissionAndKeepsTheSavedProbability()
    {
        using var input = Source("TTEST([.A1:.A2]~[.A3];[.B1:.B3];2;1)");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("Reference unions", Assert.Single(diagnostics.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(package), c => (string?)c.Attribute("r") == "A4");
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("0.25", (string?)cell.Element(S + "v"));
    }

    private static MemoryStream Source(params string[] formulas) => Source("", formulas);

    private static MemoryStream Source(string names, IReadOnlyList<string> formulas)
    {
        const string inputRows = """
            <table:table-row><table:table-cell office:value-type="float" office:value="2"/><table:table-cell office:value-type="float" office:value="1"/></table:table-row>
            <table:table-row><table:table-cell office:value-type="float" office:value="4"/><table:table-cell office:value-type="float" office:value="3"/></table:table-row>
            <table:table-row><table:table-cell office:value-type="float" office:value="9"/><table:table-cell office:value-type="float" office:value="6"/></table:table-row>
            """;
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var sheet = new XElement(table + "table", new XAttribute(table + "name", "Test"),
            XElement.Parse("<rows xmlns:table=\"" + table + "\" xmlns:office=\"" + office + "\">" + inputRows + "</rows>").Elements());
        foreach (var formula in formulas)
        {
            sheet.Add(new XElement(table + "table-row", new XElement(table + "table-cell",
                new XAttribute(table + "formula", "of:=" + formula), new XAttribute(office + "value-type", "float"),
                new XAttribute(office + "value", "0.25"))));
        }
        return SpreadsheetStyleTests.Package("", "", names + sheet.ToString(SaveOptions.DisableFormatting));
    }
}
