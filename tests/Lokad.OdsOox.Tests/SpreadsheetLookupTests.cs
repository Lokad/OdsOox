using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ExtendedLookupFixture() : SemanticFeatureFixture("extended-lookups.ods.xml",
    "features/extended-lookups-expectations.json", ["content", "calculations"]) { }

public sealed class ExtendedLookupTests(ExtendedLookupFixture fixture) : IClassFixture<ExtendedLookupFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("A2", "f", "calculations")]
    [InlineData("A5", "f", "calculations")]
    [InlineData("A7", "f", "calculations")]
    [InlineData("A8", "f", "calculations")]
    [InlineData("A11", "f", "calculations")]
    [InlineData("A12", "f", "calculations")]
    [InlineData("A3", "v", "content")]
    public Task LiveModesAndResultsAreIndependentOfSavedValues(string address, string field, string intent)
        => fixture.WithCopyAsync((path, expected) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expected, address, field, value => address switch
            {
                "A2" => value.Replace("_xlfn.AGGREGATE(14,6,", "_xlfn.AGGREGATE(15,6,", StringComparison.Ordinal),
                "A5" => $"_xlfn.IFNA({value},'Prices O''Brien'!D3)",
                "A7" or "A8" => value.Replace(">=", "<=", StringComparison.Ordinal),
                "A11" => value.Replace("_xlfn.AGGREGATE(14,6,", "_xlfn.AGGREGATE(15,6,", StringComparison.Ordinal),
                "A12" => value.Replace("(?i)a", "(?i)b", StringComparison.Ordinal),
                _ => "3"
            }, intent));

    [Theory]
    [InlineData("XMATCH([.C1];[.B1:.B2];2;2)", "require a linear search")]
    [InlineData("XLOOKUP([.C1];[.B1:.B2];[.D1:.D2];;3)", "requires an authored pattern")]
    [InlineData("XMATCH(1;[.B1:.B2];[.C1])", "match mode requires a literal")]
    [InlineData("XMATCH(1;[.B1:.B2];;0)", "search mode requires a literal")]
    [InlineData("XMATCH(1;[.B1:.C2])", "one bounded worksheet row or column")]
    [InlineData("XMATCH(1;[.B1]~[.B2])", "one bounded worksheet row or column")]
    [InlineData("XMATCH(1+[.C1:.C2];[.B1:.B2])", "keys and fallbacks require scalar values")]
    [InlineData("XMATCH(KeyName;[.B1:.B2])", "named operands")]
    [InlineData("XMATCH(1;MissingKeys)", "fixed cell range in its visible scope")]
    [InlineData("XLOOKUP(1;[.B1:.B2];[.C1:.D1])", "the same dimensions")]
    [InlineData("XLOOKUP(1;[.B1:.B2];[.C1:.D2])", "one bounded worksheet row or column")]
    [InlineData("XLOOKUP(1;[.B1:.B2];[.C1:.C2];ABS([.D1:.D2]))", "keys and fallbacks require scalar values")]
    public async Task UnsupportedLookupUsesTheSourceCacheOnlyWithLossPermission(string formula, string diagnostic)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=COM.MICROSOFT." + formula, "float", "999"), "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var operation = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => operation);
                Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            }
            else
            {
                await operation;
                using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
                var cell = Assert.Single(SpreadsheetFormulaTests.Cells(package));
                Assert.Null(cell.Element(S + "f"));
                Assert.Equal("999", cell.Element(S + "v")?.Value);
            }
            Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("XMATCH", "[.F2];[.A2:.A11];0;IF([.F3];1;-1)", "IF(F3*1,1,-1)")]
    [InlineData("XLOOKUP", "[.F2];[.A2:.A11];[.B2:.B11];[.G2];0;IF([.F3];-1;1)", "IF(F3*1,-1,1)")]
    public Task CalcExactLookupKeepsTheLocalFirstOrLastControlLive(string name, string operands, string mode)
        => AssertLiveDirection(name, operands, mode, "A2:A11", null);

    [Theory]
    [InlineData("XMATCH", "[.F2];[.B14:.K14];0;IF([.F3];1;-1)", "IF(F3*1,1,-1)", null)]
    [InlineData("XLOOKUP", "[.F2];[.B14:.K14];[.B15:.K15];[.G2];0;IF([.F3];-1;1)", "IF(F3*1,-1,1)",
        "INDEX(B15:K15,1,_xlpm.lookup.ordinal)")]
    public Task CalcExactLookupKeepsTheLocalHorizontalFirstOrLastControlLive(string name, string operands, string mode,
        string? selection)
        => AssertLiveDirection(name, operands, mode, "B14:K14", selection);

    private static async Task AssertLiveDirection(string name, string operands, string mode, string keys, string? selection)
    {
        var formula = SpreadsheetFormulaTests.Cell($"of:=COM.MICROSOFT.{name}({operands})", "float", "999");
        using var input = SpreadsheetFormulaTests.Input(formula, "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("keeps the direction cell editable", Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var expression = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)expression.Attribute("t"));
        Assert.Contains($"_xlpm.lookup.direction,{mode},IF(ISERROR(_xlpm.lookup.direction)", expression.Value);
        Assert.Contains("AGGREGATE(IF(_xlpm.lookup.direction=1,15,14),6,", expression.Value);
        Assert.Contains($"_xlfn.{name}(F2,{keys}", expression.Value);
        if (selection is not null) { Assert.Contains(selection, expression.Value); }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.XMATCH([.F2];[.A2:.A11];0;IF([.F3];2;-2))")]
    [InlineData("1+COM.MICROSOFT.XMATCH([.F2];[.A2:.A11];0;IF([.F3];1;-1))")]
    [InlineData("COM.MICROSOFT.XLOOKUP([.F2];[.B14:.K14];[.B15:.B24];[.G2];0;IF([.F3];1;-1))")]
    public async Task CalcExactLookupKeepsUnqualifiedDynamicSearchModesCached(string formula)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "999"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Contains("search mode requires a literal", Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData("XMATCH(;[.B1:.B2])")]
    [InlineData("XLOOKUP(1;[.B1:.B2];)")]
    [InlineData("XLOOKUP(1;[.B1:.B2];[.C1:.C2];;0;1;1)")]
    public async Task MissingRequiredOperandsAndExcessArityFailEitherPolicy(string formula)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=COM.MICROSOFT." + formula, "float", "999"), "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task LookupVectorsInsideScalarBranchesKeepOrdinaryFormulaBindings()
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=COM.MICROSOFT.IFS(TRUE();COM.MICROSOFT.XLOOKUP([.D1];[.B1:.B3];[.C1:.C3]))", "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "table:number-rows-repeated=\"2\"");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(package);
        Assert.Equal(2, cells.Length);
        Assert.All(cells, item =>
        {
            var expression = Assert.IsType<XElement>(item.Element(S + "f"));
            Assert.StartsWith("_xlfn.IFS(TRUE(),IF(ISERROR(D1),", expression.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.XLOOKUP(IF(OR(ISNUMBER(D1),ISLOGICAL(D1)),", expression.Value, StringComparison.Ordinal);
            Assert.Null(expression.Attribute("t"));
            Assert.Null(expression.Attribute("ref"));
        });
    }

    [Theory]
    [InlineData("XLOOKUP(\"Éclair\";[.B1:.B3];[.C1:.C3];;1;1)")]
    [InlineData("XMATCH((\"Éclair\");[.B1:.B3];-1;-1)")]
    public async Task LiteralTextLookupsEvaluateTheWholeVectorInScalarFormulas(string lookup)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=COM.MICROSOFT." + lookup, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(package));
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Null(formula.Attribute("t"));
        Assert.Null(formula.Attribute("ref"));
        Assert.Contains("_xlfn._xlws.FILTER(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("ISTEXT(B1:B3)", formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(2, false)]
    public async Task ErrorKeyNearestSearchOnlyConsidersBlankCellsInLinearMode(int search, bool includesBlank)
    {
        var formula = $"of:=COM.MICROSOFT.XLOOKUP([.A2];[.B2:.B4];[.C2:.C4];\"missing\";1;{search})";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(formula, "float", "999"), "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var translated = Assert.IsType<XElement>(Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(S + "f"));
        Assert.Contains("*(B2:B4*1>=(0))", translated.Value, StringComparison.Ordinal);
        Assert.Equal(includesBlank, translated.Value.Contains("+ISBLANK(B2:B4)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ForwardLookupNamesUseTheAuthoredScopesAndStayLive()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Entry">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.XLOOKUP(2;kEyS;[$Lists.$B$6:.$B$7])"/>
                <table:table-cell table:formula="of:=COM.MICROSOFT.XMATCH(2;Lists.Keys)"/>
                <table:table-cell table:formula="of:=COM.MICROSOFT.XMATCH(2;'Other Lists'.Keys)"/>
                <table:table-cell table:formula="of:=COM.MICROSOFT.XLOOKUP(2;Pairs;Choices)" table:number-matrix-columns-spanned="2" table:number-matrix-rows-spanned="1"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.XLOOKUP((Lists.KeyCell);Keys;[$Lists.$B$6:.$B$7];'Other Lists'.Fallback)"/>
                <table:table-cell table:formula="of:=COM.MICROSOFT.XLOOKUP(;Keys;[$Lists.$B$6:.$B$7];'Other Lists'.Fallback)"/>
              </table:table-row>
              <table:named-expressions>
                <table:named-range table:name="Keys" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Lists.$A$6:.$A$7"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Lists"><table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="Keys" table:base-cell-address="$Lists.$A$1" table:cell-range-address="$Lists.$A$4:.$A$6"/>
                <table:named-range table:name="KeyCell" table:base-cell-address="$Lists.$A$1" table:cell-range-address="$Lists.$C$4"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Other Lists"><table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="Keys" table:base-cell-address="$'Other Lists'.$A$1" table:cell-range-address="$Lists.$A$4:.$A$6"/>
                <table:named-range table:name="Fallback" table:base-cell-address="$'Other Lists'.$A$1" table:cell-range-address="$Lists.$C$5"/>
              </table:named-expressions>
            </table:table>
            <table:named-expressions>
              <table:named-range table:name="Keys" table:base-cell-address="$Lists.$A$1" table:cell-range-address="$Lists.$A$4:.$A$7"/>
              <table:named-range table:name="Pairs" table:base-cell-address="$Lists.$A$1" table:cell-range-address="$Lists.$A$4:.$A$7"/>
              <table:named-range table:name="Choices" table:base-cell-address="$Lists.$A$1" table:cell-range-address="$Lists.$B$4:.$C$7"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formulas = SpreadsheetFormulaTests.Cells(zip).SelectMany(cell => cell.Elements(S + "f")).ToArray();
            Assert.Equal(6, formulas.Length);
            Assert.EndsWith(",_xlfn.SEQUENCE(ROWS(kEyS),COLUMNS(kEyS),1,1),'Lists'!$B$6:$B$7)", formulas[0].Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.SEQUENCE(ROWS('Lists'!Keys),COLUMNS('Lists'!Keys),1,1)", formulas[1].Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.SEQUENCE(ROWS('Other Lists'!Keys),COLUMNS('Other Lists'!Keys),1,1)", formulas[2].Value, StringComparison.Ordinal);
            Assert.Contains(",_xlfn.SEQUENCE(ROWS(Pairs),COLUMNS(Pairs),1,1),Choices)", formulas[3].Value, StringComparison.Ordinal);
            Assert.Equal("D1:E1", (string?)formulas[3].Attribute("ref"));
            Assert.StartsWith("IF(ISERROR('Lists'!KeyCell),", formulas[4].Value, StringComparison.Ordinal);
            Assert.Contains("IF(IF(ISERROR('Lists'!KeyCell),NOT(ISNUMBER(_xlfn.AGGREGATE(14,6,1/(((ISNUMBER(Keys)+ISLOGICAL(Keys))>0)*(Keys*1=(0))),1))),FALSE()),", formulas[4].Value, StringComparison.Ordinal);
            Assert.EndsWith(",_xlfn.SEQUENCE(ROWS(Keys),COLUMNS(Keys),1,1),'Lists'!$B$6:$B$7,'Other Lists'!Fallback))", formulas[4].Value, StringComparison.Ordinal);
            Assert.Equal("_xlfn.XLOOKUP(,Keys,'Lists'!$B$6:$B$7,'Other Lists'!Fallback)", formulas[5].Value);
            var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName")
                .Where(name => (string?)name.Attribute("name") == "Keys");
            Assert.Equal([null, "0", "1", "2"], names.Select(name => (string?)name.Attribute("localSheetId")).Order());
        });
    }

    [Theory]
    [InlineData("ROW", "", "")]
    [InlineData("ROW", "[.D3]", "D3")]
    [InlineData("ROW", "&quot;missing&quot;", "IF(TRUE(),\"missing\",INDEX(C3:C4,1,1))")]
    [InlineData("COLUMN", "", "")]
    [InlineData("COLUMN", "[.D3]", "D3")]
    [InlineData("COLUMN", "&quot;missing&quot;", "IF(TRUE(),\"missing\",INDEX(C3:C4,1,1))")]
    public async Task ReferenceCoordinatesCanReturnTheKeyErrorBeforeEvaluatingTheLookup(string query, string fallback, string operand)
    {
        var optional = fallback.Length == 0 ? "" : ";" + fallback;
        var miss = operand.Length == 0 ? "NA()" : $"{query}({operand})";
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Entry"><table:table-row>
                <table:table-cell table:formula="of:={query}((COM.MICROSOFT.XLOOKUP([.A3];[.B3:.B4];[.C3:.C4]{optional})))"/>
            </table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(S + "f")!.Value;
            if (fallback.Length > 0)
            {
                Assert.StartsWith("IF(ISERROR(A3),IF(ISNUMBER(_xlfn.AGGREGATE(", formula, StringComparison.Ordinal);
                Assert.Contains($",(A3)*1,{miss}),IF(OR(ISNUMBER(A3),ISLOGICAL(A3)),_xlfn.LET(", formula, StringComparison.Ordinal);
            }
            else
            { Assert.StartsWith("IF(ISERROR(A3),(A3)*1,IF(OR(ISNUMBER(A3),ISLOGICAL(A3)),_xlfn.LET(", formula, StringComparison.Ordinal); }
            Assert.Contains($".ordinal=0,{miss},{query}(_xlfn.XLOOKUP(", formula, StringComparison.Ordinal);
            Assert.Contains($"{query}(INDEX(C3:C4,1,1))", formula, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("XMATCH(1;Shadowed)")]
    [InlineData("XMATCH(1;Other.GlobalKeys)")]
    [InlineData("XMATCH(1;WholeColumn)")]
    [InlineData("XMATCH(1;RangeInTwoAxes)")]
    [InlineData("XMATCH(GlobalKeys;[.B1:.B2])")]
    [InlineData("XLOOKUP(1;[.B1:.B2];[.C1:.C2];GlobalKeys)")]
    public async Task LookupNamesRequireAVisibleRangeOfTheRightShape(string formula)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Entry">
              <table:table-row><table:table-cell table:formula="of:=COM.MICROSOFT.{formula}"/></table:table-row>
              <table:named-expressions><table:named-expression table:name="Shadowed" table:base-cell-address="$Entry.$A$1" table:expression="of:=1"/></table:named-expressions>
            </table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Shadowed" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Other.$A$1:.$A$2"/>
              <table:named-range table:name="GlobalKeys" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Other.$A$1:.$A$2"/>
              <table:named-range table:name="WholeColumn" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Other.$A:.$A"/>
              <table:named-range table:name="RangeInTwoAxes" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Other.$A$1:.$B$2"/>
            </table:named-expressions>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }
}

public sealed class SpreadsheetLookupIndexFixture() : SemanticFeatureFixture("live-lookup-indexes.ods.xml",
    "features/live-lookup-indexes-expectations.json", ["content", "calculations"]) { }

public sealed class SpreadsheetLookupIndexTests(SpreadsheetLookupIndexFixture fixture) : IClassFixture<SpreadsheetLookupIndexFixture>
{
    [Theory]
    [InlineData("binding", "calculations")]
    [InlineData("rounding", "calculations")]
    [InlineData("last-index", "calculations")]
    [InlineData("cache", "content")]
    public Task LookupIndexEditsAreCheckedSeparatelyFromSavedValues(string mutation, string changed) => fixture.WithCopyAsync((path, expected) =>
    {
        const string part = "xl/worksheets/sheet1.xml";
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            var cell = sheet.Descendants(s + "c").Single(item => (string?)item.Attribute("r") == "F4");
            if (mutation == "cache") { Assert.IsType<XElement>(cell.Element(s + "v")).Value = "99"; }
            else
            {
                var formula = Assert.IsType<XElement>(cell.Element(s + "f"));
                var original = formula.Value;
                formula.Value = mutation switch
                {
                    "binding" => original.Replace("INT(E4)", "INT(E3)", StringComparison.Ordinal),
                    "rounding" => original.Replace("INT(E4)", "E4", StringComparison.Ordinal),
                    _ => original.Replace("<=COLUMNS(", "<COLUMNS(", StringComparison.Ordinal)
                };
                Assert.NotEqual(original, formula.Value);
            }
            SpreadsheetChartTests.Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, changed));
        Assert.Empty(ContentExpectations.Check(path, expected, changed == "content" ? "calculations" : "content"));
    });
}

public sealed class SpreadsheetLookupTests(SpreadsheetLookupFixture fixture) : IClassFixture<SpreadsheetLookupFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/lookup-expectations.json");

    [Fact]
    public void IndependentCalculationAndOriginalCellsKeepTheirSeparateContracts()
        => Inspect(fixture.CopyOutput(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expectations, "lookups"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "lookup-horizontal"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "regexLookups"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "sortedLookups"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "lookupModes"));
        });

    [Fact]
    public void LookupArrayStateDoesNotLeakIntoOtherSourceFormulas()
    {
        using var bytes = new MemoryStream(fixture.CopyOutput(), false);
        using var zip = new ZipArchive(bytes, ZipArchiveMode.Read);
        foreach (var part in new[] { "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml" })
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var scalar = xml.Descendants(S + "f").Where(f => f.Value is "NA()" or "\"\"").ToArray();
            Assert.Equal(3, scalar.Length);
            Assert.All(scalar, f => { Assert.Null(f.Attribute("t")); Assert.Null(f.Attribute("ref")); });
        }
    }

    [Theory]
    [InlineData("first-match")]
    [InlineData("logical-type")]
    [InlineData("text-type")]
    [InlineData("literal")]
    [InlineData("wildcard")]
    [InlineData("error-mask")]
    [InlineData("result-column")]
    [InlineData("result-row")]
    [InlineData("array-kind")]
    [InlineData("array-binding")]
    public void SchemaValidMutationsCannotHideBehindUnchangedNumberStringAndLogicalCaches(string mutation)
    {
        using var bytes = new MemoryStream();
        bytes.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var address = mutation switch
            {
                "logical-type" => "D2", "text-type" => "D7", "literal" => "D10", "wildcard" => "D11",
                "error-mask" => "D17", "result-column" => "E7", "result-row" => "F7", _ => "D1"
            };
            var formula = Assert.IsType<XElement>(xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address).Element(S + "f"));
            var original = formula.ToString();
            if (mutation == "array-kind") { formula.Attribute("t")?.Remove(); formula.Attribute("ref")?.Remove(); }
            else if (mutation == "array-binding") { formula.SetAttributeValue("ref", "D2"); }
            else
            {
                formula.Value = mutation switch
                {
                    "first-match" => formula.Value.Replace("MATCH(1,", "MATCH(0,", StringComparison.Ordinal),
                    "logical-type" => formula.Value.Replace("ISLOGICAL($A$1:$A$21)", "ISNUMBER($A$1:$A$21)", StringComparison.Ordinal),
                    "text-type" => formula.Value.Replace("ISTEXT($A$1:$A$21)", "ISNUMBER($A$1:$A$21)", StringComparison.Ordinal),
                    "literal" => formula.Value.Replace("a~b", "ab", StringComparison.Ordinal),
                    "wildcard" => formula.Value.Replace("=\"*\"", "<>\"\"", StringComparison.Ordinal),
                    "error-mask" => formula.Value.Replace(",0),0)", ",1),0)", StringComparison.Ordinal),
                    "result-column" => formula.Value[..^2] + "1)",
                    _ => formula.Value.Replace("$U$2,2,MATCH", "$U$2,1,MATCH", StringComparison.Ordinal)
                };
            }
            Assert.NotEqual(original, formula.ToString());
            Write(zip, "xl/worksheets/sheet1.xml", xml);
        }
        Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "lookups")));
    }

    [Fact]
    public void EquivalentFunctionCaseAndGroupingRetainCalculatedIntent()
    {
        using var bytes = new MemoryStream();
        bytes.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var f in xml.Descendants(S + "f").Where(f => (string?)f.Attribute("t") == "array"))
            { f.Value = "(" + f.Value.Replace("MATCH(", "match(", StringComparison.Ordinal).Replace("INDEX(", "index(", StringComparison.Ordinal) + ")"; }
            Write(zip, "xl/worksheets/sheet1.xml", xml);
        }
        Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "lookups")));
    }

    [Theory]
    [InlineData("IFERROR(MATCH(1;[.A1:.A2];0);0)")]
    [InlineData("SUM(VLOOKUP(1;[.A1:.B2];2;FALSE());1)")]
    [InlineData("IFNA(VLOOKUP(1;[.A1:.B2];2;0);-1)")]
    [InlineData("HLOOKUP(\"a~b\";[.A1:.B2];2;0)")]
    [InlineData("MATCH((+1);([.A1:.A2]);(0))")]
    [InlineData("VLOOKUP(1;[.A1:.B2];+2;0e0)")]
    [InlineData("VLOOKUP(1;[.$A$1:.$B$2];[.C1];0)")]
    [InlineData("HLOOKUP(1;[.$A$1:.$B$2];SUM([.$C$1:.$D$1]);0)")]
    public async Task ArrayRequirementsFollowCompositionAndRepeatedCellBindings(string formula)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "999");
        cell.SetAttributeValue("number-columns-repeated", "2");
        using var input = SpreadsheetFormulaTests.Input(cell, "table:number-rows-repeated=\"2\"");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip);
        Assert.Equal(4, cells.Length);
        foreach (var c in cells)
        {
            var f = Assert.IsType<XElement>(c.Element(S + "f"));
            Assert.Equal("array", (string?)f.Attribute("t"));
            Assert.Equal((string?)c.Attribute("r"), (string?)f.Attribute("ref"));
            Assert.Equal("999", c.Element(S + "v")?.Value);
        }
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("VLOOKUP(1;[.$B$3:.D9];2;0)", "$B$3:$B9")]
    [InlineData("VLOOKUP(1;[.D9:.$B$3];2;0)", "$B$3:$B9")]
    [InlineData("HLOOKUP(1;[.$B$3:.D9];2;0)", "$B$3:D$3")]
    [InlineData("HLOOKUP(1;[.D9:.$B$3];2;0)", "$B$3:D$3")]
    public async Task GeneratedKeyVectorsKeepTheAuthoredEndpointAxes(string source, string vector)
    {
        using var input = Input(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains("ISNUMBER(" + vector + ")", SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f")?.Value ?? "");
    }

    [Theory]
    [InlineData("MATCH()")]
    [InlineData("MATCH(1)")]
    [InlineData("MATCH(1;[.A1];0;1)")]
    [InlineData("MATCH(;[.A1];0)")]
    [InlineData("VLOOKUP(1;[.A1])")]
    [InlineData("VLOOKUP(1;[.A1];;0)")]
    [InlineData("HLOOKUP(1;[.A1];1;0;0)")]
    public async Task MalformedCallsAreInvalidInBothPolicies(string source)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        { await Failure(source, policy, ConversionFailure.InvalidInput); }
    }

    [Theory]
    [InlineData("MATCH(2;[.A1:.A2];)", "MATCH(2;[.A1:.A2];0)")]
    [InlineData("VLOOKUP(2;[.A1:.B2];2;)", "VLOOKUP(2;[.A1:.B2];2;0)")]
    [InlineData("HLOOKUP(2;[.A1:.B2];2;)", "HLOOKUP(2;[.A1:.B2];2;0)")]
    [InlineData("MATCH(2;[.A1:.A2];0.9)", "MATCH(2;[.A1:.A2];0)")]
    [InlineData("MATCH(2;[.A1:.A2];-1.9)", "MATCH(2;[.A1:.A2];-1)")]
    [InlineData("MATCH(2;[.A1:.A2];TRUE())", "MATCH(2;[.A1:.A2];1)")]
    [InlineData("HLOOKUP(2;[.A1:.B2];2;-1)", "HLOOKUP(2;[.A1:.B2];2;TRUE())")]
    public async Task BlankAndNumericModesMatchTheirCanonicalValue(string formula, string canonical)
    {
        using var input = Input(formula);
        using var expected = Input(canonical);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var baseline = await SpreadsheetFormulaTests.Convert(expected);
        Assert.Equal(baseline.ToArray(), output.ToArray());
    }

    [Theory]
    [InlineData("MATCH(\"alfa\";[.A1:.A2])")]
    [InlineData("MATCH([.B1];[.A1:.A2];1)")]
    [InlineData("MATCH(1;[.A1:.A2];2)")]
    [InlineData("VLOOKUP(1;[.A1:.B2];2;[.B1:.B2])")]
    [InlineData("HLOOKUP(1;[.A1:.B2];2;([.B1]~[.B2]))")]
    [InlineData("MATCH([.B1];[.A1:.A2];0)")]
    [InlineData("MATCH(\"1\";[.A1:.A2];0)")]
    [InlineData("MATCH(\"TRUE\";[.A1:.A2];0)")]
    [InlineData("MATCH(\"FALSE\";[.A1:.A2];0)")]
    [InlineData("MATCH(\"#N/A\";[.A1:.A2];0)")]
    [InlineData("MATCH(\"1,5\";[.A1:.A2];0)")]
    [InlineData("MATCH(\"1ABC\";[.A1:.A2];0)")]
    [InlineData("MATCH(\"(?x:a)\";[.A1:.A2];0)")]
    [InlineData("MATCH(\"\\Kx\";[.A1:.A2];0)")]
    [InlineData("MATCH(1;[.A1:.B2];0)")]
    [InlineData("MATCH(1;[.A:.A];0)")]
    [InlineData("MATCH(1;[$First.$A$1:$Last.$A$2];0)")]
    [InlineData("VLOOKUP(1;[.A1:.B2];[.C1:.C2];0)")]
    [InlineData("HLOOKUP(1;[.A1:.B2];([.C1]~[.D1]);0)")]
    [InlineData("VLOOKUP(1;[.A1:.B2];3;0)")]
    [InlineData("LOOKUP(1;[.A2:.A6];[.C2])")]
    [InlineData("LOOKUP(1;[.A2:.A6];[.C1048575:.C1048576])")]
    [InlineData("LOOKUP(1;[.A2:.A6];[.XFC2:.XFD2])")]
    public async Task UnqualifiedModesKeysAndAreasNeedExplicitLossPermission(string source)
    {
        await Failure(source, UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedContent);
        using var input = Input(source);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics);
        Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("LOOKUP(2;[.C2:.D3];[.F2:.G2])", "ISNUMBER(C2:C3)", "INDEX(F2:G2,1,")]
    [InlineData("LOOKUP(2;[.C2:.F3])", "ISNUMBER(C2:F2)", "INDEX(C3:F3,1,")]
    [InlineData("LOOKUP(2;[.C2:.C5];)", "ISNUMBER(C2:C5)", "LOOKUP(2,C2:C5,0)")]
    [InlineData("SUM(13;LOOKUP(2;[.C2:.C3];[.F2:.F3]))", "ISNUMBER(C2:C3)", "IF(ISTEXT(IF(ISERROR(")]
    [InlineData("LOOKUP(2;[.C2:.C5];[.F2:.F3])", "ISNUMBER(C2:C5)", "ROW(INDEX(F2:F3,1,1))+")]
    [InlineData("LOOKUP(2;[.C2:.C5];[.F2:.G2])", "ISNUMBER(C2:C5)", "COLUMN(INDEX(F2:G2,1,1))+")]
    public async Task NumericLookupBindsSearchAndResultRangesIndependently(string source, string search, string result)
    {
        using var input = Input(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Contains(search, formula.Value, StringComparison.Ordinal);
        Assert.Contains(result, formula.Value, StringComparison.Ordinal);
        Assert.Equal("999", cell.Element(S + "v")?.Value);
    }

    [Fact]
    public async Task NumericLookupUsesLiveNamesInTheirVisibleScopes()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Matrix">
              <table:table-row>
                <table:table-cell table:formula="of:=LOOKUP(2;SearchBank;ScopedReturns)"/>
                <table:table-cell table:formula="of:=LOOKUP(2;SearchBank;Values.ScopedReturns)"/>
                <table:table-cell table:formula="of:=LOOKUP(2;SearchBank)"/>
              </table:table-row>
              <table:named-expressions><table:named-range table:name="ScopedReturns" table:cell-range-address="$Values.$B$1:.$B$2"/></table:named-expressions>
            </table:table>
            <table:table table:name="Values">
              <table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions><table:named-range table:name="ScopedReturns" table:cell-range-address="$Values.$D$1:.$D$4"/></table:named-expressions>
            </table:table>
            <table:named-expressions>
              <table:named-range table:name="SearchBank" table:cell-range-address="$Values.$A$1:.$B$4"/>
              <table:named-range table:name="ScopedReturns" table:cell-range-address="$Values.$C$1:.$C$4"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formulas = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "f").Select(f => f.Value).ToArray();
        Assert.Equal(3, formulas.Length);
        Assert.Contains("OFFSET(INDEX(ScopedReturns,1,1)", formulas[0], StringComparison.Ordinal);
        Assert.Contains("OFFSET(INDEX('Values'!ScopedReturns,1,1)", formulas[1], StringComparison.Ordinal);
        Assert.Contains("COLUMNS(SearchBank)>ROWS(SearchBank)", formulas[2], StringComparison.Ordinal);
        var definitions = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "definedName")
            .Where(name => name.Attribute("name")?.Value == "ScopedReturns")
            .ToDictionary(name => name.Attribute("localSheetId")?.Value ?? "workbook", name => name.Value);
        Assert.Equal("'Values'!$B$1:$B$2", definitions["0"]);
        Assert.Equal("'Values'!$D$1:$D$4", definitions["1"]);
        Assert.Equal("'Values'!$C$1:$C$4", definitions["workbook"]);
    }

    [Fact]
    public async Task LegacyLookupsUseScopedNamesAndCurrentTableDimensions()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Matrix">
              <table:table-row>
                <table:table-cell table:formula="of:=MATCH(2;ScopedKeys)"/>
                <table:table-cell table:formula="of:=VLOOKUP(2;Inputs.OwnBank;2;0)"/>
                <table:table-cell table:formula="of:=HLOOKUP(2;ScopedBank;[.D2])"/>
                <table:table-cell table:formula="of:=TYPE(MATCH(2;ScopedKeys;0))"/>
              </table:table-row>
              <table:named-expressions>
                <table:named-range table:name="ScopedKeys" table:cell-range-address="$Inputs.$A$1:.$B$1"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Inputs">
              <table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="OwnBank" table:cell-range-address="$Inputs.$A$1:.$B$4"/>
              </table:named-expressions>
            </table:table>
            <table:named-expressions>
              <table:named-range table:name="ScopedKeys" table:cell-range-address="$Inputs.$A$1:.$B$4"/>
              <table:named-range table:name="ScopedBank" table:cell-range-address="$Inputs.$A$1:.$D$4"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formulas = SpreadsheetFormulaTests.Cells(zip).Select(c => c.Element(S + "f")?.Value).ToArray();
        Assert.Equal(4, formulas.Length);
        Assert.Contains("MATCH(2,ScopedKeys,1)", formulas[0], StringComparison.Ordinal);
        Assert.Contains("ROWS(ScopedKeys)>1,COLUMNS(ScopedKeys)>1", formulas[0], StringComparison.Ordinal);
        Assert.Contains("INDEX('Inputs'!OwnBank,0,1)", formulas[1], StringComparison.Ordinal);
        Assert.Contains("COLUMNS('Inputs'!OwnBank)", formulas[1], StringComparison.Ordinal);
        Assert.Contains("INDEX(ScopedBank,1,0)", formulas[2], StringComparison.Ordinal);
        Assert.Contains("ROWS(ScopedBank)", formulas[2], StringComparison.Ordinal);
        Assert.Contains("TYPE(MATCH(2,ScopedKeys,0))", formulas[3], StringComparison.Ordinal);
    }

    [Fact]
    public async Task LookupReportsAnUnqualifiedLocalNameThatShadowsAFixedGlobalRange()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetStyleTests.Package("", "", """
                <table:table table:name="Names">
                  <table:table-row><table:table-cell table:formula="of:=LOOKUP(2;Numbers)" office:value-type="float" office:value="999"/></table:table-row>
                  <table:named-expressions><table:named-expression table:name="Numbers" table:expression="of:=1"/></table:named-expressions>
                </table:table>
                <table:named-expressions><table:named-range table:name="Numbers" table:cell-range-address="$Names.$B$1:.$B$4"/></table:named-expressions>
                """);
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var run = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => run)).Failure); }
            else
            {
                await run;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                var cell = SpreadsheetFormulaTests.Cells(zip).Single();
                Assert.Null(cell.Element(S + "f"));
                Assert.Equal("999", cell.Element(S + "v")?.Value);
            }
            Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("fixed cell range in its visible scope", StringComparison.Ordinal));
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("MATCH(1;[.A1:.A2];0)", 61)]
    [InlineData("VLOOKUP(1;[.A1:.B2];2;0)", 60)]
    public async Task NativeExpansionHonorsFunctionNesting(string source, int wrappers)
    {
        var formula = string.Concat(Enumerable.Repeat("SUM(", wrappers)) + source + new string(')', wrappers);
        using var input = Input(formula);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await Failure("SUM(" + formula + ")", UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedInput);
    }

    [Fact]
    public async Task NativeExpansionHonorsTheFormulaLengthBound()
        => await Failure("MATCH(\"" + new string('a', 8170) + "\";[.A1];0)", UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedInput);

    [Fact]
    public async Task ExplicitDefaultCalculationSettingsRetainDependentLookupsAndTheirCaches()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings/>
            <table:table table:name="Lookup"><table:table-row>
            <table:table-cell table:formula="of:=MATCH(1;[.B1];0)" office:value-type="float" office:value="999"/>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.NotNull(SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f"));
        Assert.Equal("999", SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "v")?.Value);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task NamedLookupArraysRemainAnExplicitExclusion()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetStyleTests.Package("", "", """
                <table:named-expressions><table:named-expression table:name="LookupName" table:expression="of:=MATCH(1;[$Lookup.$A$1:.$A$2];0)"/></table:named-expressions>
                <table:table table:name="Lookup"><table:table-row><table:table-cell office:value-type="float" office:value="999"/></table:table-row></table:table>
                """);
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var operation = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
            else
            {
                await operation;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                Assert.Empty(SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "definedName"));
                Assert.Equal("999", SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "v")?.Value);
                Assert.NotEmpty(sink.Diagnostics);
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LookupsRefundEveryAdmissionRefusalAndCancellation(bool cancel)
        => await ConversionAdmissionAssertions.SweepAsync(fixture.CopyInput(), SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);

    private static MemoryStream Input(string formula)
        => SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "999"), "");

    private static async Task Failure(string formula, UnsupportedContentHandling policy, ConversionFailure failure)
    {
        using var input = Input(formula);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    private static void Inspect(byte[] bytes, Action<string> verify)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try { File.WriteAllBytes(path, bytes); Assert.Empty(TargetValidation.Validate(path)); verify(path); }
        finally { File.Delete(path); }
    }

    private static void Write(ZipArchive zip, string path, XDocument xml)
    {
        zip.GetEntry(path)?.Delete();
        using var stream = zip.CreateEntry(path).Open();
        xml.Save(stream);
    }
}

public sealed class SpreadsheetLookupFixture : IAsyncLifetime
{
    private byte[] input = [];
    private byte[] output = [];
    public byte[] CopyInput() => input.ToArray();
    public byte[] CopyOutput() => output.ToArray();
    public async Task InitializeAsync() => (input, output) = await FeatureFixtureSource.CreateAsync("lookups.ods.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}
