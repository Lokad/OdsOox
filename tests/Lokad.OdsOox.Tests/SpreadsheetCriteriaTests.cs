using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCriteriaTests(SpreadsheetCriteriaFixture fixture) : IClassFixture<SpreadsheetCriteriaFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/criteria-expectations.json");

    [Fact]
    public void OriginalOperandsStaleCachesAndRecalculatedResultsHaveIndependentChecks()
        => Inspect(fixture.CopyOutput(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "criteria")));

    [Theory]
    [InlineData("numeric-type")]
    [InlineData("logical-type")]
    [InlineData("text-spelling")]
    [InlineData("literal-escape")]
    [InlineData("blank")]
    [InlineData("error-mask")]
    [InlineData("sum-reference")]
    [InlineData("constant")]
    [InlineData("live-sheet")]
    [InlineData("array-kind")]
    [InlineData("array-binding")]
    public void SchemaValidFormulaChangesCannotHideBehindUnchangedCaches(string mutation)
    {
        using var bytes = new MemoryStream();
        bytes.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var address = mutation switch
            {
                "text-spelling" => "D20", "literal-escape" => "D16", "blank" => "D11",
                "error-mask" or "sum-reference" => "E21", _ => "D2"
            };
            var formula = Assert.IsType<XElement>(xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address).Element(S + "f"));
            var original = formula.ToString();
            if (mutation == "array-kind") { formula.Attribute("t")?.Remove(); formula.Attribute("ref")?.Remove(); }
            else if (mutation == "array-binding") { formula.SetAttributeValue("ref", "D3"); }
            else { formula.Value = mutation switch
            {
                "numeric-type" => formula.Value.Replace("ISNUMBER($A$1:$A$18)", "ISTEXT($A$1:$A$18)", StringComparison.Ordinal),
                "logical-type" => formula.Value.Replace("ISLOGICAL($A$1:$A$18)", "ISNUMBER($A$1:$A$18)", StringComparison.Ordinal),
                "text-spelling" => formula.Value.Replace("=\"1\"", "=\"01\"", StringComparison.Ordinal),
                "literal-escape" => formula.Value.Replace("=\"a~b\"", "=\"ab\"", StringComparison.Ordinal),
                "blank" => formula.Value.Replace("=\"\"", "=0", StringComparison.Ordinal),
                "error-mask" => formula.Value.Replace(",0))", ",1))", StringComparison.Ordinal),
                "sum-reference" => formula.Value.Replace("$B$1:$B$18", "$A$1:$A$18", StringComparison.Ordinal),
                "constant" => "SUMPRODUCT(2+0*$A$1:$A$18)",
                _ => formula.Value.Replace("$A$1:$A$18", "'Absent'!$A$1:$A$18", StringComparison.Ordinal)
            }; }
            Assert.NotEqual(original, formula.ToString());
            Write(zip, "xl/worksheets/sheet1.xml", xml);
        }
        Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "criteria")));
    }

    [Fact]
    public void EquivalentNativeGroupingAndFunctionCasePreserveCalculatedIntent()
    {
        using var bytes = new MemoryStream();
        bytes.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var f in xml.Descendants(S + "f").Where(f => f.Value.StartsWith("SUMPRODUCT(", StringComparison.Ordinal)))
            { f.Value = "sumproduct((" + f.Value[11..^1] + "))"; }
            Write(zip, "xl/worksheets/sheet1.xml", xml);
        }
        Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "criteria")));
    }

    [Theory]
    [InlineData("SUMIF([.A1:.A3];1;[.B1])", "B1:B3", "A1:A3")]
    [InlineData("SUMIF([.A3:.A1];1;[.B3:.B1])", "B1:B3", "A1:A3")]
    [InlineData("SUMIF([.A1:.C1];1;[.XFD1])", "XFD1:XFD1", "A1:A1")]
    [InlineData("SUMIF([.A1:.A3];1;[.B1048576])", "B1048576:B1048576", "A1:A1")]
    [InlineData("SUMIF([.$A$1:.$A$3];1;[.$B$1:.$D$6])", "$B$1:$B$3", "$A$1:$A$3")]
    [InlineData("SUMIF([.A1:.A3];1)", "A1:A3", "A1:A3")]
    public async Task SumAreaUsesTopLeftAndCriteriaGeometryWithinTheNativeGrid(string source, string sum, string range)
    {
        using var input = Input(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f")?.Value ?? "";
        Assert.Contains("ISTEXT(" + sum + ")", formula);
        Assert.Contains("ISNUMBER(" + range + ")", formula);
    }

    [Theory]
    [InlineData("COUNTIF(([.A1:.A3]);(+1))")]
    [InlineData("SUM(COUNTIF([.A1:.A3];1);COUNTIF([.A1:.A3];-1))")]
    [InlineData("IF(TRUE();SUMIF([.A1:.A3];\">0\");0)")]
    [InlineData("COUNTIF([.A1];TRUE())")]
    [InlineData("COUNTIF([.A1];FALSE())")]
    [InlineData("COUNTIFS(([.A1:.A3]);(+1))")]
    [InlineData("SUM(COUNTIFS([.A1:.A3];1;[.B1:.B3];TRUE()))")]
    [InlineData("IF(TRUE();SUMIFS([.C1:.C3];[.A1:.A3];\">0\";[.B1:.B3];\"red\");0)")]
    [InlineData("COUNTIFS([.A3:.A1];1;[.B1:.B3];1)")]
    [InlineData("COUNTIFS([.A:.A];1;[.B:.B];1)")]
    [InlineData("SUMIFS([.1:.1];[.2:.2];1)")]
    [InlineData("SMALL([.C1:.C3];COUNTIFS([.A1:.A3];1;[.B1:.B3];1))")]
    [InlineData("AVERAGEIF(([.A1:.A3]);(+1))")]
    [InlineData("IF(TRUE();AVERAGEIF([.A1:.A3];\">0\";[.B1]);0)")]
    [InlineData("AVERAGEIFS([.C1:.C3];[.A1:.A3];1;[.B1:.B3];TRUE())")]
    [InlineData("SMALL([.C1:.C3];AVERAGEIF([.A1:.A3];1))")]
    [InlineData("SMALL([.C1:.C3];COM.MICROSOFT.MINIFS([.C1:.C3];[.B1:.B3];1))")]
    public async Task CriteriaFunctionsComposeWithExistingFormulaTokens(string source)
    {
        using var input = Input(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("COUNTIF([.A1:.B3];1)", "A1:B3", true)]
    [InlineData("""COUNTIF([.A1:.C1];"")""", "A1:C1", true)]
    [InlineData("COUNTIF([.A1];TRUE())", "A1", true)]
    [InlineData("1+COUNTIF([.A1:.B3];1)", "A1:B3", false)]
    [InlineData("COUNTIF([.A:.A];1)", "A:A", false)]
    [InlineData("SUMIF([.A1:.B3];1)", "A1:B3", false)]
    public async Task StandaloneCountIfDistinguishesDeletedLocalAreasFromZeroMatches(string source, string range, bool guarded)
    {
        using var input = Input(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(guarded, formula.Value.StartsWith($"IF(IFERROR(ISREF({range}),FALSE()),SUMPRODUCT(", StringComparison.Ordinal));
        if (guarded) { Assert.EndsWith(",INDEX(0,2,1))", formula.Value, StringComparison.Ordinal); }
    }

    [Theory]
    [InlineData("COUNTIF([.A1:.B3];[.F1])", "AND(ISREF(F1),ISREF(A1:B3)),FALSE()),COUNTIF(A1:B3,F1)")]
    [InlineData("COUNTIF([.A1:.C1];([.$F$1]))", "AND(ISREF($F$1),ISREF(A1:C1)),FALSE()),COUNTIF(A1:C1,$F$1)")]
    [InlineData("COUNTIF([.A1];[.F1])", "AND(ISREF(F1),ISREF(A1)),FALSE()),COUNTIF(A1,F1)")]
    [InlineData("SUMIF([.A1:.A3];[.F1])", "AND(ISREF(F1),ISREF(A1:A3)),FALSE()),SUMIF(A1:A3,F1)")]
    [InlineData("SUMIF([.A1:.B3];[.F1];[.C1:.D3])", "AND(ISREF(F1),ISREF(A1:B3),ISREF(C1:D3)),FALSE()),SUMIF(A1:B3,F1,C1:D3)")]
    [InlineData("SUMIF([.A1:.A3];[.F1];[.C1])", null)]
    [InlineData("1+COUNTIF([.A1:.A3];[.F1])", null)]
    [InlineData("COUNTIF([.A:.A];[.F1])", null)]
    public async Task EditableCriteriaKeepNativeReferencesInWholeCellWildcardMode(string source, string? native)
    {
        using var input = EditableCriterionInput(source);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (native is null) { Assert.Null(cell.Element(S + "f")); return; }
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Null(formula.Attribute("t"));
        Assert.Equal($"IF(IFERROR({native},INDEX(0,2,1))", formula.Value);
        Assert.Contains("editable", warning.Message);
    }

    [Fact]
    public async Task EditableCriterionRequiresLossPermission()
    {
        using var input = EditableCriterionInput("COUNTIF([.A1:.A3];[.F1])");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream EditableCriterionInput(string source)
    {
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var cell = new XElement(table + "table-cell", new XAttribute(table + "formula", "of:=" + source),
            new XAttribute(office + "value-type", "float"), new XAttribute(office + "value", "999"));
        return SpreadsheetStyleTests.Package("", "", "<table:calculation-settings table:use-wildcards=\"true\" table:use-regular-expressions=\"false\"/>"
            + "<table:table table:name=\"Criteria\"><table:table-row>" + cell + "</table:table-row></table:table>");
    }

    [Theory]
    [InlineData("COUNTIF", ">=")]
    [InlineData("COUNTIF", ">")]
    [InlineData("COUNTIF", "<=")]
    [InlineData("COUNTIF", "<")]
    [InlineData("SUMIF", ">=")]
    [InlineData("SUMIF", ">")]
    [InlineData("SUMIF", "<=")]
    [InlineData("SUMIF", "<")]
    public async Task LiveNumericThresholdKeepsRangeAndThresholdBindings(string function, string comparison)
    {
        var sourceValues = function == "SUMIF" ? ";[.B1:.B3]" : "";
        var nativeValues = function == "SUMIF" ? ",B1:B3" : "";
        var source = $"""{function}([.A1:.A3];"{comparison}"&N([.C1]){sourceValues})""";
        var native = $"""{function}(A1:A3,"{comparison}"&N(C1){nativeValues})""";
        using var input = Input(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains(native, formula.Value);
        Assert.Contains("""MID(1.5&"",2,1)""", formula.Value);
        Assert.Contains("RIGHT(_xlpm.criteria.0.parse.sci,5)=\"E+308\"", formula.Value);
        Assert.Contains("TEXT(5*VALUE(_xlpm.criteria.0.parse.d)", formula.Value);
        Assert.Contains("""&"E+307")),VALUE(_xlpm.criteria.0.t.text)))""", formula.Value);
        Assert.Contains("STANDARDIZE(", formula.Value);
        Assert.Contains("POWER(2,-48)", formula.Value);
        Assert.Contains("ISLOGICAL(A1:A3)", formula.Value);
        Assert.Contains($".p{comparison}0,SIGN(", formula.Value);
        Assert.Contains($".key){comparison}SIGN(", formula.Value);
    }

    [Theory]
    [InlineData("""COUNTIFS([.A1:.A3];">="&N([.D1]);[.B1:.B3];0)""", """COUNTIFS(A1:A3,">="&N(D1),B1:B3,0)""")]
    [InlineData("""SUMIFS([.C1:.C3];[.B1:.B3];1;[.A1:.A3];"<"&N([.D1]))""", """SUMIFS(C1:C3,B1:B3,1,A1:A3,"<"&N(D1))""")]
    [InlineData("""COM.MICROSOFT.MINIFS([.C1:.C3];[.A1:.A3];">="&N([.D1]);[.B1:.B3];0)""", """_xlfn.MINIFS(C1:C3,A1:A3,">="&N(D1),B1:B3,0)""")]
    [InlineData("""COM.MICROSOFT.MAXIFS([.C1:.C3];[.B1:.B3];1;[.A1:.A3];"<"&N([.D1]))""", """_xlfn.MAXIFS(C1:C3,B1:B3,1,A1:A3,"<"&N(D1))""")]
    public async Task CombinedLiveCriteriaAreDiagnosedAndRetainNativeReferences(string source, string native)
    {
        await AssertFailure(source, UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedContent);
        using var input = Input(source);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("Err:504", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.StartsWith("IF(IFERROR(ISREF(D1),FALSE()),IF(ISERROR(N(D1)),N(D1),", formula.Value, StringComparison.Ordinal);
        Assert.Contains(native, formula.Value);
        if (native.StartsWith("_xlfn.", StringComparison.Ordinal))
        {
            Assert.Contains(native[6..9] + "(IF(", formula.Value);
            Assert.Contains("ISTEXT(C1:C3)+ISBLANK(C1:C3)", formula.Value);
        }
        Assert.Contains("ISREF(B1:B3),ISREF(A1:A3)", formula.Value);
        Assert.Contains("ROWS(B1:B3)=ROWS(A1:A3)", formula.Value);
        Assert.Contains("ISLOGICAL(B1:B3)", formula.Value);
        Assert.Contains("POWER(2,-48)", formula.Value);
        Assert.EndsWith(",INDEX(0,2,1))", formula.Value, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""AVERAGEIFS([.C1:.C3];[.A1:.A3];">="&N([.D1]);[.B1:.B3];0)""", """AVERAGEIFS(C1:C3,A1:A3,">="&N(D1),B1:B3,0)""")]
    [InlineData("""AVERAGEIFS([.C1:.C3];[.B1:.B3];1;[.A1:.A3];"<"&N([.D1]))""", """AVERAGEIFS(C1:C3,B1:B3,1,A1:A3,"<"&N(D1))""")]
    public async Task OrderedAverageIfsKeepsCompensatedSelectedSamples(string source, string native)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("AVERAGEIFS formula retains #REF!", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Contains(native, formula.Value);
        Assert.Contains("""IF(ISBLANK(C1:C3),"",C1:C3),"")""", formula.Value);
        Assert.Contains("IF(ROWS(C1:C3)=1,IF(ISERROR(_xlpm.c.0.sv),1,#N/A),MATCH(1,--ISERROR(_xlpm.c.0.sv),0))", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""COUNTIFS([.A2:.A9];">="&N([.F2]);[.B2:.B9];"<="&N([.F3]))""", true)]
    [InlineData("""COUNTIFS([.A2:.A9];">="&N([.F2]);[.B2:.B9];"<="&N([$Other.$F$3]))""", false)]
    public async Task CalcCountIfsSharesTheOrderedPredicateForTwoLocalThresholds(string source, bool editable)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains(editable ? "retains both live criteria" : "dynamic criteria are omitted", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!editable)
        {
            Assert.Null(cell.Element(S + "f"));
            return;
        }

        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.StartsWith("IF(IFERROR(ISREF(F3),FALSE()),IF(ISERROR(N(F3)),N(F3),IF(ISREF(B2:B9),IF(IFERROR(ISREF(F2),FALSE()),IF(ISERROR(N(F2)),N(F2),", formula.Value, StringComparison.Ordinal);
        Assert.Contains("""COUNTIFS(A2:A9,">="&N(F2),B2:B9,"<="&N(F3))""", formula.Value);
        Assert.Contains("_xlpm.matcher,_xlfn.LAMBDA(", formula.Value);
        Assert.Contains("IFERROR(A2:A9*1,0),N(F2),1,0)", formula.Value);
        Assert.Contains("IFERROR(B2:B9*1,0),N(F3),-1,0)", formula.Value);
    }

    [Theory]
    [InlineData("""COUNTIFS([.A2:.A9];">="&N([.F2]);[.B2:.B9];"<="&N([$Other.$F$3]))""",
        """COUNTIFS(A2:A9,">="&N(F2),B2:B9,"<="&N('Other'!$F$3))""")]
    [InlineData("""COUNTIFS(['First keys'.D5:.F7];">="&N(['First keys'.H2]);['Second keys'.B9:.D11];"<"&N([.J3]))""",
        """COUNTIFS('First keys'!D5:F7,">="&N('First keys'!H2),'Second keys'!B9:D11,"<"&N(J3))""")]
    [InlineData("""COUNTIFS(['Second keys'.B9:.D9];"<"&N(['Other'.I2]);['First keys'.D5:.F5];">="&N(['First keys'.H2]))""",
        """COUNTIFS('Second keys'!B9:D9,"<"&N('Other'!I2),'First keys'!D5:F5,">="&N('First keys'!H2))""")]
    [InlineData("""COUNTIFS(['First keys'.D5:.F7];">="&N(['First keys'.H2]);['Second keys'.B9:.C11];"<"&N([.J3]))""", null)]
    [InlineData("""COUNTIFS(['First keys'.D5];">="&N(['First keys'.H2]);['Second keys'.B9];"<"&N([.J3]))""", null)]
    [InlineData("""COUNTIFS([.B13:.D15];">="&N(['Param''s window'.B2]);[.F13:.H15];"<="&N(['Second inputs'.C3]))""",
        """COUNTIFS(B13:D15,">="&N('Param''s window'!B2),F13:H15,"<="&N('Second inputs'!C3))""")]
    [InlineData("""IFERROR(COUNTIFS(['First keys'.D5:.F7];">="&N(['First keys'.H2]);['Second keys'.B9:.D11];"<"&N([.J3]));42)""", null)]
    public async Task CalcCountIfsKeepsAlignedAreasLiveWithQualifiedOrderedThresholds(string source, string? native)
    {
        var inputCell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(inputCell, "", "First keys", "Second keys", "Other", "Param's window", "Second inputs");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        var message = Assert.Single(sink.Diagnostics).Message;
        if (native is null)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", message);
            return;
        }

        Assert.Contains("retains both live criteria", message);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains(native, formula.Value);
        Assert.Contains("SUM(_xlfn.MAP(", formula.Value);
        Assert.Contains("IF(ISBLANK(INDEX(", formula.Value);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""COUNTIFS([.D5:.F5];">="&N([.J2]);[.B9:.D9];0)""",
        """COUNTIFS(D5:F5,">="&N(J2),B9:D9,0)""", "_xlfn.MAP(")]
    [InlineData("""SUMIFS(['Values'.G5:.I7];['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];1)""",
        """SUMIFS('Values'!G5:I7,'Left keys'!D5:F7,">="&N('Order limits'!H2),'Right keys'!B9:D11,1)""", "_xlfn.REDUCE(")]
    [InlineData("""AVERAGEIFS(['Values'.G5:.G7];['Right keys'.B9:.B11];-0.5;['Left keys'.D5:.D7];"<"&N(['Order limits'.H2]))""",
        """AVERAGEIFS('Values'!G5:G7,'Right keys'!B9:B11,-0.5,'Left keys'!D5:D7,"<"&N('Order limits'!H2))""", "_xlfn.REDUCE(")]
    [InlineData("""COM.MICROSOFT.MINIFS(['Values'.G5:.I7];['Right keys'.B9:.D11];1;['Left keys'.D5:.F7];">"&N(['Order limits'.H2]))""",
        """_xlfn.MINIFS('Values'!G5:I7,'Right keys'!B9:D11,1,'Left keys'!D5:F7,">"&N('Order limits'!H2))""", "MATCH(1,--ISERROR(")]
    [InlineData("""COM.MICROSOFT.MAXIFS(['Values'.G5:.I7];['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];0)""",
        """_xlfn.MAXIFS('Values'!G5:I7,'Left keys'!D5:F7,">="&N('Order limits'!H2),'Right keys'!B9:D11,0)""", "MATCH(1,--ISERROR(")]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.C11];1)""",
        """COUNTIFS('Left keys'!D5:F7,">="&N('Order limits'!H2),'Right keys'!B9:C11,1)""", "SUM(_xlfn.MAP(")]
    [InlineData("""COUNTIFS(['Right keys'.B9:.D10];"1";['Left keys'.D5:.F7];">="&N(['Order limits'.H2]))""",
        """COUNTIFS('Right keys'!B9:D10,"1",'Left keys'!D5:F7,">="&N('Order limits'!H2))""", "EXACT(")]
    [InlineData("""SUMIFS(['Values'.G5:.H7];['Right keys'.B9:.D11];"-1";['Left keys'.D5:.F7];"<"&N(['Order limits'.H2]))""",
        """SUMIFS('Values'!G5:H7,'Right keys'!B9:D11,"-1",'Left keys'!D5:F7,"<"&N('Order limits'!H2))""", "EXACT(")]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];"1")""",
        """COUNTIFS('Left keys'!D5:F7,">="&N('Order limits'!H2),'Right keys'!B9:D11,"1")""", "EXACT(")]
    [InlineData("""SUMIFS(['Values'.G5:.I7];['Right keys'.B9:.D11];"-1";['Left keys'.D5:.F7];"<"&N(['Order limits'.H2]))""",
        """SUMIFS('Values'!G5:I7,'Right keys'!B9:D11,"-1",'Left keys'!D5:F7,"<"&N('Order limits'!H2))""", "EXACT(")]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];"01")""",
        """COUNTIFS('Left keys'!D5:F7,">="&N('Order limits'!H2),'Right keys'!B9:D11,"01")""", "--EXACT(")]
    [InlineData("""SUMIFS(['Values'.G5:.I7];['Right keys'.B9:.C11];"+1";['Left keys'.D5:.F7];"<"&N(['Order limits'.H2]))""",
        """SUMIFS('Values'!G5:I7,'Right keys'!B9:C11,"+1",'Left keys'!D5:F7,"<"&N('Order limits'!H2))""", "--EXACT(")]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];"-")""", null, null)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];1;['Right keys'.B9:.D11];1)""", null, null)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D10];"+050%")""",
        """COUNTIFS('Left keys'!D5:F7,">="&N('Order limits'!H2),'Right keys'!B9:D10,"+050%")""", "--EXACT(")]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];"50.0%")""", null, null)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];"+%")""", null, null)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D10];NUMBERVALUE("1,5";",";"."))""",
        """COUNTIFS('Left keys'!D5:F7,">="&N('Order limits'!H2),'Right keys'!B9:D10,_xlfn.NUMBERVALUE("1,5",",","."))""", "COLUMNS(")]
    [InlineData("""SUMIFS(['Values'.G5:.I7];['Right keys'.B9:.D11];NUMBERVALUE("-01.50";".";",");['Left keys'.D5:.F7];"<"&N(['Order limits'.H2]))""",
        """SUMIFS('Values'!G5:I7,'Right keys'!B9:D11,_xlfn.NUMBERVALUE("-01.50",".",","),'Left keys'!D5:F7,"<"&N('Order limits'!H2))""", "_xlfn.REDUCE(")]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE("1.234,5";",";"."))""",
        """COUNTIFS('Left keys'!D5:F7,">="&N('Order limits'!H2),'Right keys'!B9:D11,_xlfn.NUMBERVALUE("1.234,5",",","."))""", "COLUMNS(")]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE("1.234";",";"."))""",
        """COUNTIFS('Left keys'!D5:F7,">="&N('Order limits'!H2),'Right keys'!B9:D11,_xlfn.NUMBERVALUE("1.234",",","."))""", "COLUMNS(")]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE("12.34,5";",";"."))""", null, null)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE("1.234,5.0";",";"."))""", null, null)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE("1.234.,5";",";"."))""", null, null)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];">="&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE([.A8];",";"."))""", null, null)]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"1 234,5\";\",\";\" \"))",
        "COUNTIFS('Left keys'!D5:F7,\">=\"&N('Order limits'!H2),'Right keys'!B9:D11,_xlfn.NUMBERVALUE(\"1 234,5\",\",\",\" \"))", "COLUMNS(")]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"1\u00a0234,5\";\",\";\"\u00a0\"))",
        "COUNTIFS('Left keys'!D5:F7,\">=\"&N('Order limits'!H2),'Right keys'!B9:D11,_xlfn.NUMBERVALUE(\"1\u00a0234,5\",\",\",\"\u00a0\"))", "COLUMNS(")]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"-001\u202f234,5\";\",\";\"\u202f\"))",
        "COUNTIFS('Left keys'!D5:F7,\">=\"&N('Order limits'!H2),'Right keys'!B9:D11,_xlfn.NUMBERVALUE(\"-001\u202f234,5\",\",\",\"\u202f\"))", "COLUMNS(")]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"1'234.5\";\".\";\"'\"))",
        "COUNTIFS('Left keys'!D5:F7,\">=\"&N('Order limits'!H2),'Right keys'!B9:D11,_xlfn.NUMBERVALUE(\"1'234.5\",\".\",\"'\"))", "COLUMNS(")]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"1\u2019234.5\";\".\";\"\u2019\"))",
        "COUNTIFS('Left keys'!D5:F7,\">=\"&N('Order limits'!H2),'Right keys'!B9:D11,_xlfn.NUMBERVALUE(\"1\u2019234.5\",\".\",\"\u2019\"))", "COLUMNS(")]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"1\u066c234\u066b5\";\"\u066b\";\"\u066c\"))",
        "COUNTIFS('Left keys'!D5:F7,\">=\"&N('Order limits'!H2),'Right keys'!B9:D11,_xlfn.NUMBERVALUE(\"1\u066c234\u066b5\",\"\u066b\",\"\u066c\"))", "COLUMNS(")]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"12\u202f34,5\";\",\";\"\u202f\"))",
        null, null)]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"1\u00a0234,5\";\",\";\"\u202f\"))",
        null, null)]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"1\u202f234,5\";\",\";\"\u202f \"))",
        null, null)]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"1234,5\";\",\";\"\u202f\"))",
        null, null)]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"1a234,5\";\",\";\"a\"))",
        null, null)]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];\">=\"&N(['Order limits'.H2]);['Right keys'.B9:.D11];NUMBERVALUE(\"\u0661\u066c\u0662\u0663\u0664\u066b\u0665\";\"\u066b\";\"\u066c\"))",
        null, null)]
    public async Task CalcKeepsOrderedThresholdAndLiteralLiveAcrossAlignedAreas(string source, string? native, string? reducer)
    {
        var inputCell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(inputCell, "", "Left keys", "Right keys", "Values", "Order limits");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        var message = Assert.Single(sink.Diagnostics).Message;
        if (native is null)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("omitted", message);
            return;
        }

        var expectedLiteral = native.Contains("_xlfn.NUMBERVALUE(", StringComparison.Ordinal) ? "numeric criterion with explicit decimal separators"
            : native.Contains("%\"", StringComparison.Ordinal) ? "quoted integer percentage" : reducer switch
        {
            "EXACT(" => "quoted canonical integer",
            "--EXACT(" => "quoted integer with an explicit sign or padding",
            _ => "numeric literal"
        };
        Assert.Contains($"retains one live ordered criterion and a {expectedLiteral}", message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains(native, formula.Value);
        Assert.Contains(Assert.IsType<string>(reducer), formula.Value);
        Assert.Contains("COLUMNS(", formula.Value);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("COUNTIF", false)]
    [InlineData("SUMIF", false)]
    [InlineData("SUMIF", true)]
    [InlineData("AVERAGEIF", false)]
    [InlineData("AVERAGEIF", true)]
    public async Task CalcKeepsExplicitLocalizedNumericCriterionLiveAcrossDirectAreas(string name, bool values)
    {
        var criterion = "NUMBERVALUE(\"1\u202f234,50\";\",\";\"\u202f\")";
        var source = $"of:={name}(['Keys'.A2:.C3];{criterion}{(values ? ";['Values'.F2]" : "")})";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(source, "float", "99"), "", "Keys", "Values");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("99", cell.Element(S + "v")?.Value);
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("_xlfn.NUMBERVALUE(\"1\u202f234,50\",\",\",\"\u202f\")", formula.Value, StringComparison.Ordinal);
        Assert.Contains("ISBLANK(INDEX(", formula.Value, StringComparison.Ordinal);
        if (values) { Assert.Contains("OFFSET('Values'!F2,", formula.Value, StringComparison.Ordinal); }
        Assert.Contains("explicit localized numeric equality", Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData("literal", "", "=", true)]
    [InlineData("literal", "<>", "<>", true)]
    [InlineData("wildcard", "**", "<>", true)]
    [InlineData("regexp", "(?s).*", "<>", true)]
    [InlineData("literal", "*", null, false)]
    [InlineData("regexp", ".*", null, false)]
    [InlineData("wildcard", "cat", null, false)]
    [InlineData("literal", "1", null, false)]
    public async Task CalcPartialMatchingKeepsOnlyPhysicalBlankAndOccupiedCriteria(
        string mode, string criterion, string? nativeOperand, bool editable)
    {
        var wildcard = mode == "wildcard" ? "true" : "false";
        var regexp = mode == "regexp" ? "true" : "false";
        var settings = $"""
            <table:calculation-settings table:search-criteria-must-apply-to-whole-cell="false"
                table:use-wildcards="{wildcard}" table:use-regular-expressions="{regexp}"/>
            """;
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var cell = new XElement(table + "table-cell",
            new XAttribute(table + "formula", $$"""of:=SUMIFS([.G5:.I7];[.D5:.F7];">="&N([.H2]);[.B9:.C11];"{{criterion}}")"""),
            new XAttribute(office + "value-type", "float"), new XAttribute(office + "value", "999"));
        using var input = SpreadsheetStyleTests.Package("", "",
            settings + "<table:table table:name=\"Criteria\"><table:table-row>" + cell + "</table:table-row></table:table>");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.Contains("workbook partial-cell matching setting", sink.Diagnostics[0].Message);
        if (!editable)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("omitted", sink.Diagnostics[1].Message);
            return;
        }

        var operand = Assert.IsType<string>(nativeOperand);
        var translated = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)translated.Attribute("t"));
        Assert.Equal("A1", (string?)translated.Attribute("ref"));
        Assert.Contains($$"""SUMIFS(G5:I7,D5:F7,">="&N(H2),B9:C11,"{{operand}}")""", translated.Value);
        Assert.Contains(operand == "=" ? "--ISBLANK(" : "--NOT(ISBLANK(", translated.Value);
        Assert.True(translated.Value.Length <= 8192);
    }

    [Fact]
    public async Task CalcPartialCountIfsTestsPhysicalBlankWhileGuardingTheOrderedGate()
    {
        const string settings = """
            <table:calculation-settings table:search-criteria-must-apply-to-whole-cell="false"
                table:use-regular-expressions="false"/>
            """;
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var cell = new XElement(table + "table-cell",
            new XAttribute(table + "formula", """of:=COUNTIFS([.D5:.F7];">="&N([.H2]);[.B9:.D11];"")"""),
            new XAttribute(office + "value-type", "float"), new XAttribute(office + "value", "1"));
        using var input = SpreadsheetStyleTests.Package("", "",
            settings + "<table:table table:name=\"Criteria\"><table:table-row>" + cell + "</table:table-row></table:table>");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("1", result.Element(S + "v")?.Value);
        var translated = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)translated.Attribute("t"));
        const string indices = "_xlpm.numeric.row,_xlpm.numeric.column";
        var gate = $"INDEX(D5:F7,{indices})";
        var blank = $"INDEX(B9:D11,{indices})";
        Assert.Contains($"IF(ISBLANK({gate}),0,--ISBLANK({blank})*", translated.Value);
        Assert.DoesNotContain($"IF(ISBLANK({blank}),0,", translated.Value);
    }

    [Theory]
    [InlineData("COUNTIFS", 0, "\"\"", "D11", "=")]
    [InlineData("COUNTIFS", 1, "\"<>\"", "C11", "<>")]
    [InlineData("AVERAGEIFS", 2, "\"(?s).*\"", "D11", "<>")]
    [InlineData("COUNTIFS", 0, "\".*\"", "D11", null)]
    [InlineData("COUNTIFS", 1, "\"cat\"", "D11", null)]
    [InlineData("COUNTIFS", 2, "1", "D11", null)]
    [InlineData("COUNTIFS", 2, "\">=\"&N([.J2])", "D11", null)]
    public async Task CalcPartialPresenceKeepsTwoOrderedCriteria(string function, int index, string criterion,
        string last, string? nativeOperand)
    {
        const string settings = """
            <table:calculation-settings table:search-criteria-must-apply-to-whole-cell="false"
                table:use-regular-expressions="true"/>
            """;
        var criteria = new List<string> { """[.D5:.F7];">="&N([.H2])""", """[.K9:.M11];"<"&N([.I2])""" };
        criteria.Insert(index, $"[.B9:.{last}];{criterion}");
        if (function != "COUNTIFS") { criteria.Insert(0, "[.G5:.I7]"); }
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var cell = new XElement(table + "table-cell",
            new XAttribute(table + "formula", $"of:={function}({string.Join(';', criteria)})"),
            new XAttribute(office + "value-type", "float"), new XAttribute(office + "value", "1"));
        using var input = SpreadsheetStyleTests.Package("", "",
            settings + "<table:table table:name=\"Criteria\"><table:table-row>" + cell + "</table:table-row></table:table>");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("1", result.Element(S + "v")?.Value);
        Assert.Equal(2, sink.Diagnostics.Count);
        if (nativeOperand is null)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("omitted", sink.Diagnostics[1].Message);
            return;
        }
        var translated = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)translated.Attribute("t"));
        Assert.Contains($"B9:{last},\"{nativeOperand}\"", translated.Value);
        Assert.Contains(nativeOperand == "=" ? "*--ISBLANK(" : "*--NOT(ISBLANK(", translated.Value);
        Assert.Contains("retains two live ordered criteria", sink.Diagnostics[1].Message);
        Assert.InRange(translated.Value.Length, 1, 8096);
    }

    [Theory]
    [InlineData(true, "A2:.C4", "(?-i:cat)", true)]
    [InlineData(true, "A2:.C4", "(?-i:lot-20)", true)]
    [InlineData(false, "A2:.C4", "(?-i:cat)", false)]
    [InlineData(true, "B2:.D4", "(?-i:cat)", false)]
    [InlineData(true, "A2:.C4", "(?-i:c.t)", false)]
    [InlineData(true, "A2:.C4", "cat", false)]
    public Task CalcPartialSearchRequiresAOneCellTypedTextMatrix(bool matrix, string projected,
        string pattern, bool editable) =>
        AssertCalcTypedPartialTextMatrix(matrix, projected, pattern, editable ? pattern[5..^1] : null, wildcard: false);

    [Theory]
    [InlineData("COUNTIFS", false, "(?-i:^cat)", "LEFT", false)]
    [InlineData("SUMIFS", true, @"\A(?-i:cat)", "LEFT", false)]
    [InlineData("AVERAGEIFS", true, @"(?-i:cat\z)", "RIGHT", false)]
    [InlineData("COM.MICROSOFT.MINIFS", true, @"(?-i:cat)\z", "RIGHT", false)]
    [InlineData("COM.MICROSOFT.MAXIFS", true, @"^(?-i:cat)\z", "EXACT", false)]
    [InlineData("COUNTIFS", true, @"(?-i:\Acat\z)", "EXACT", false)]
    [InlineData("COUNTIFS", true, "(?-i:cat$)", null, false)]
    [InlineData("COUNTIFS", true, @"(?-i:cat\Z)", null, false)]
    [InlineData("COUNTIFS", false, "^(?-i:^cat)", null, false)]
    [InlineData("COUNTIFS", true, "^cat", null, false)]
    [InlineData("COUNTIFS", false, "(?-i:^cat)", null, true)]
    [InlineData("COUNTIFS", true, "(?-i:^cat123456789012345678901234567890)", null, false)]
    public async Task CalcTypedPartialTextPreservesAbsoluteLiteralRegexAnchors(string function,
        bool twoThresholds, string pattern, string? matchFunction, bool wildcard)
    {
        var settings = $$"""
            <table:calculation-settings table:search-criteria-must-apply-to-whole-cell="false"
                table:use-regular-expressions="{{(wildcard ? "false" : "true")}}"
                table:use-wildcards="{{(wildcard ? "true" : "false")}}"/>
            """;
        List<string> operands =
        [
            $"IF(ISTEXT([.A2:.C4]);[.A2:.C4];\"\");\"{pattern}\"",
            """[.D2:.F4];">="&N([.H2])"""
        ];
        if (twoThresholds) { operands.Add("""[.J2:.L4];"<"&N([.H3])"""); }
        if (function != "COUNTIFS") { operands.Insert(0, "[.N2:.P4]"); }
        var formula = $"of:={function}({string.Join(';', operands)})";
        var (translated, diagnostics) = await ConvertCalcTypedPartialTextFixture(formula, settings, matrix: true);
        if (matchFunction is null)
        {
            Assert.Null(translated);
            Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Message.Contains("partial text criterion", StringComparison.Ordinal));
            return;
        }

        Assert.NotNull(translated);
        var nativeValue = twoThresholds ? "T(A2:C4)" : "A2:C4";
        var expected = matchFunction == "EXACT"
            ? $$"""IFERROR(EXACT({{nativeValue}},"cat"),FALSE())"""
            : $$"""ISNUMBER(FIND("cat",{{matchFunction}}({{nativeValue}},3)))""";
        Assert.Contains(expected, translated.Value);
        Assert.Contains(twoThresholds ? $"{matchFunction}(T(INDEX(" : $"{matchFunction}(INDEX(", translated.Value);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("case-sensitive partial text criterion", StringComparison.Ordinal));
        Assert.InRange(translated.Value.Length, 1, 8096);
    }

    [Theory]
    [InlineData("COUNTIF", "A2:.C4", null, null, true, true)]
    [InlineData("COUNTIFS", "$A$2:.$A$2", null, null, true, true)]
    [InlineData("SUMIFS", "A2:.C4", "D2:.E4", null, true, true)]
    [InlineData("AVERAGEIFS", "A2:.C4", "D2:.F4", null, true, true)]
    [InlineData("COM.MICROSOFT.MINIFS", "$A$2", "$D$2", null, true, true)]
    [InlineData("COM.MICROSOFT.MAXIFS", "$A$2:.$A$2", "$D$2:.D2", null, true, true)]
    [InlineData("SUMIF", "A2:.C4", "D2:.E4", null, true, false)]
    [InlineData("AVERAGEIF", "A2:.C4", "D2:.E4", null, true, false)]
    [InlineData("COUNTIF", "A2:.C4", null, null, false, false)]
    [InlineData("COUNTIFS", "A2:.C4", null, "B2:.D4", true, false)]
    public async Task CalcTypedPartialTextWithOneCriterionKeepsTheReductionLive(string function,
        string key, string? values, string? projectedKey, bool matrix, bool supported)
    {
        const string settings = """
            <table:calculation-settings table:search-criteria-must-apply-to-whole-cell="false"
                table:use-regular-expressions="true" table:use-wildcards="false"/>
            """;
        var area = $"[.{key}]";
        var projection = $"IF(ISTEXT({area});[.{projectedKey ?? key}];\"\");\"(?-i:cat)\"";
        var operands = function switch
        {
            "SUMIF" or "AVERAGEIF" => $"{projection};[.{values}]",
            "COUNTIF" or "COUNTIFS" => projection,
            _ => $"[.{values}];{projection}"
        };
        var (translated, diagnostics) = await ConvertCalcTypedPartialTextFixture(
            $"of:={function}({operands})", settings, matrix);
        if (!supported)
        {
            Assert.Null(translated);
            Assert.DoesNotContain(diagnostics,
                diagnostic => diagnostic.Message.Contains("partial text criterion", StringComparison.Ordinal));
            return;
        }

        Assert.NotNull(translated);
        var native = function.StartsWith("COM.MICROSOFT.", StringComparison.Ordinal) ? function[14..] : function;
        Assert.Contains($"{native}(", translated.Value);
        Assert.Contains("ISREF(", translated.Value);
        Assert.Contains("ISNUMBER(FIND(\"cat\",T(", translated.Value);
        Assert.Contains(diagnostics,
            diagnostic => diagnostic.Message.Contains("case-sensitive partial text criterion", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, "A2:.C4", "*20-*", "20-")]
    [InlineData(true, "A2:.C4", "*20- _*", "20- _")]
    [InlineData(true, "A2:.C4", "*20~**", "20*")]
    [InlineData(true, "A2:.C4", "*20~?*", "20?")]
    [InlineData(true, "A2:.C4", "*20~~*", "20~")]
    [InlineData(true, "A2:.C4", "*~*20~~-~?*", "*20~-?")]
    [InlineData(true, "A2:.C4", "*20~*", null)]
    [InlineData(true, "A2:.C4", "*20~x*", null)]
    [InlineData(true, "A2:.C4", "*~**", null)]
    [InlineData(true, "A2:.C4", "*1~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~**", "1*******************************")]
    [InlineData(true, "A2:.C4", "*1~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~*~?*", null)]
    [InlineData(false, "A2:.C4", "*20-*", null)]
    [InlineData(true, "B2:.D4", "*20-*", null)]
    [InlineData(true, "A2:.C4", "*2*0-*", null)]
    [InlineData(true, "A2:.C4", "*20-?*", null)]
    [InlineData(true, "A2:.C4", "*A20-*", null)]
    [InlineData(true, "A2:.C4", "20-", null)]
    [InlineData(true, "A2:.C4", "*-*", null)]
    public Task CalcTypedPartialTextOnlyAcceptsABoundedWildcardLiteral(bool matrix, string projected,
        string pattern, string? literal) => AssertCalcTypedPartialTextMatrix(matrix, projected, pattern, literal, wildcard: true);

    private static async Task AssertCalcTypedPartialTextMatrix(bool matrix, string projected,
        string pattern, string? literal, bool wildcard)
    {
        var settings = wildcard
            ? """
                <table:calculation-settings table:search-criteria-must-apply-to-whole-cell="false"
                    table:use-regular-expressions="false" table:use-wildcards="true"/>
                """
            : """
                <table:calculation-settings table:search-criteria-must-apply-to-whole-cell="false"
                    table:use-regular-expressions="true"/>
                """;
        var formula = $$"""of:=COUNTIFS(IF(ISTEXT([.A2:.C4]);[.{{projected}}];"");"{{pattern}}";[.D2:.F4];">="&N([.H2]))""";
        var (translated, diagnostics) = await ConvertCalcTypedPartialTextFixture(formula, settings, matrix);
        if (literal is null)
        {
            Assert.Null(translated);
            return;
        }

        Assert.NotNull(translated);
        Assert.Contains($"""COUNTIFS(IF(ISTEXT(A2:C4),IF(ISNUMBER(FIND("{literal}",A2:C4)),"x",""),""),"x",D2:F4""", translated.Value);
        Assert.Contains($"""ISNUMBER(FIND("{literal}",INDEX(A2:C4""", translated.Value);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("case-sensitive partial text criterion", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("COUNTIFS", null, 0, "C3:.E5", "*20~**", true, "20*")]
    [InlineData("SUMIFS", "G5:.I7", 1, "C3:.E5", "*20~**", true, "20*")]
    [InlineData("AVERAGEIFS", "G5:.I7", 2, "C3:.E5", "*20~**", true, "20*")]
    [InlineData("COM.MICROSOFT.MINIFS", "G5:.I7", 0, "C3:.E5", "(?-i:cat)", true, "cat")]
    [InlineData("COM.MICROSOFT.MAXIFS", "G5:.I7", 2, "C3:.E5", "(?-i:cat)", true, "cat")]
    [InlineData("COUNTIFS", null, 0, "C3:.E5", "*20~**", false, null)]
    [InlineData("COUNTIFS", null, 1, "C3:.E5", "*20?*", true, null)]
    [InlineData("COUNTIFS", null, 2, "C3:.D5", "*20~**", true, "20*")]
    [InlineData("SUMIFS", "G5:.I6", 1, "C3:.E5", "*20~**", true, "20*")]
    [InlineData("AVERAGEIFS", "G5:.I7", 0, "C3:.E3", "(?-i:cat)", true, "cat")]
    public Task CalcTypedPartialTextWithTwoLiveOrderedThresholds(string function, string? values,
        int position, string upper, string pattern, bool matrix, string? literal)
        => AssertCalcTypedPartialTextWithTwoThresholds(function, values, position, "A2:.C4", "A2:.C4", "D2:.F4",
            upper, pattern, matrix, parenthesized: false, literal);

    [Theory]
    [InlineData("A2:.A2", "D2:.D2", "C3:.C3", false, "20*")]
    [InlineData("A2:.A2", "D2:.D2", "C3:.C3", true, "20*")]
    [InlineData("A2:.A2", "D2:.D3", "C3:.C4", false, "20*")]
    [InlineData("A2", "D2:.D2", "C3:.C3", false, "20*")]
    [InlineData("A2", "D2:.D3", "C3:.C4", false, "20*")]
    [InlineData("A2:.A2", "D2", "C3:.C3", false, "20*")]
    [InlineData("$A$2:.$A$2", "D2:.D2", "C3:.C3", false, "20*")]
    [InlineData("$A2:.$A2", "D2:.D2", "C3:.C3", false, "20*")]
    [InlineData("$A$2:.$A$2", "$D$2:.$D$2", "$C$3:.$C$3", false, "20*")]
    [InlineData("$A$2", "D2:.D2", "C3:.C3", false, "20*")]
    [InlineData("$A$2:.A2", "D2:.D2", "C3:.C3", false, "20*")]
    [InlineData("A2:.$A$2", "D2:.$D$2", "C3:.$C$3", false, "20*")]
    [InlineData("A$2:.A2", "D$2:.D2", "C$3:.C3", true, "20*")]
    [InlineData("$A$2:.$A$2", "$D$2:.D2", "C3:.C3", false, "20*")]
    [InlineData("A2", "$D$2:.D2", "C3:.C3", false, "20*")]
    public Task CalcTypedPartialTextDistinguishesExplicitSingletonFromBareCell(string textArea, string lower,
        string upper, bool parenthesized, string? literal)
        => AssertCalcTypedPartialTextWithTwoThresholds("COUNTIFS", null, 2, textArea, textArea, lower,
            upper, "*20~**", matrix: true, parenthesized, literal);

    [Theory]
    [InlineData("COUNTIFS", null, 0, "$A$2", "$A$2", "$D$2:.D2", "$C$3:.C3", "20*")]
    [InlineData("SUMIFS", "$G$5:.G5", 1, "$A$2:.$A$2", "$A$2:.$A$2", "$D$2:.$D$2", "$C$3:.$C$3", "20*")]
    [InlineData("AVERAGEIFS", "$G$5:.G5", 2, "$A$2:.$A$2", "$A$2:.$A$2", "D2:.$D$2", "C3:.$C$3", "20*")]
    [InlineData("COM.MICROSOFT.MINIFS", "$G$5:.G5", 1, "$A$2", "$A$2", "$D$2:.D2", "C$3:.C3", "20*")]
    [InlineData("COM.MICROSOFT.MAXIFS", "$G$5:.G5", 2, "$A$2", "$A$2", "$D$2:.$D$2", "$C$3:.C3", "20*")]
    [InlineData("SUMIFS", "$G$5:.G5", 1, "$A$2:.$A$2", "$A$2:.A2", "$D$2:.D2", "$C$3:.C3", null)]
    public Task CalcStableTextSingletonKeepsExplicitCompanionEndpoints(string function, string? values,
        int position, string textArea, string projectedArea, string lower, string upper, string? literal)
        => AssertCalcTypedPartialTextWithTwoThresholds(function, values, position, textArea, projectedArea, lower,
            upper, "*20~**", matrix: true, parenthesized: false, literal);

    [Theory]
    [InlineData("SUMIFS", "G5", 0, "$A$2:.$A$2", "$D$2", "C3", "20*")]
    [InlineData("SUMIFS", "G5", 1, "$A$2:.$A$2", "$D$2:.$D$2", "$C$3:.$C$3", "20*")]
    [InlineData("AVERAGEIFS", "G5", 1, "$A$2:.$A$2", "$D$2:.$D$2", "$C$3:.$C$3", "20*")]
    [InlineData("AVERAGEIFS", "G5", 2, "$A$2", "D2", "$C$3", "20*")]
    [InlineData("COM.MICROSOFT.MINIFS", "$G$5:.G5", 1, "$A$2", "D$2:.D2", "$C$3", "20*")]
    [InlineData("COM.MICROSOFT.MAXIFS", "G5", 1, "$A$2:.$A$2", "$D$2", "C3:.$C$3", "20*")]
    [InlineData("COUNTIFS", null, 2, "A2:.C4", "D2", "C3:.E5", null)]
    public Task CalcTypedTextSingletonPreservesBareDirectCompanions(string function, string? values,
        int position, string textArea, string lower, string upper, string? literal)
        => AssertCalcTypedPartialTextWithTwoThresholds(function, values, position, textArea, textArea, lower,
            upper, "*20~**", matrix: true, parenthesized: false, literal);

    [Fact]
    public async Task CalcTypedPartialTextWithOneThresholdPreservesBareDirectCompanions()
    {
        const string settings = """
            <table:calculation-settings table:search-criteria-must-apply-to-whole-cell="false"
                table:use-regular-expressions="false" table:use-wildcards="true"/>
            """;
        const string formula = """of:=SUMIFS([.G5];IF(ISTEXT([.$A$2]);[.$A$2];"");"*20~**";[.D2];">="&N([.H2]))""";
        var (translated, diagnostics) = await ConvertCalcTypedPartialTextFixture(formula, settings, matrix: true);

        Assert.NotNull(translated);
        Assert.Contains("SUMIFS(G5,", translated.Value);
        Assert.Contains("""D2,">="&N(H2))""", translated.Value);
        Assert.Contains("ISREF(D2)", translated.Value);
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Message.Contains("one live ordered criterion and a case-sensitive partial text criterion", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public Task CalcBareTextProjectionReportsLaterDeletedRangeErrorDifference(int position)
        => AssertCalcTypedPartialTextWithTwoThresholds("COUNTIFS", null, position, "A2", "A2", "D2:.D2", "C3:.C3",
            "*20~**", matrix: true, parenthesized: false, "20*");

    private static async Task AssertCalcTypedPartialTextWithTwoThresholds(string function, string? values,
        int position, string textArea, string projectedArea, string lower, string upper, string pattern,
        bool matrix, bool parenthesized, string? literal)
    {
        var wildcard = pattern.StartsWith('*');
        var settings = $$"""
            <table:calculation-settings table:search-criteria-must-apply-to-whole-cell="false"
                table:use-regular-expressions="{{(wildcard ? "false" : "true")}}"
                table:use-wildcards="{{(wildcard ? "true" : "false")}}"/>
            """;
        var lowerRange = parenthesized ? $"([.{lower}])" : $"[.{lower}]";
        var upperRange = parenthesized ? $"([.{upper}])" : $"[.{upper}]";
        List<string> pairs = [$$"""{{lowerRange}};">="&N([.H2])""", $$"""{{upperRange}};"<"&N([.H3])"""];
        pairs.Insert(position, $"IF(ISTEXT([.{textArea}]);[.{projectedArea}];\"\");\"{pattern}\"");
        if (values is not null) { pairs.Insert(0, $"[.{values}]"); }
        var formula = $"of:={function}({string.Join(';', pairs)})";
        var (translated, diagnostics) = await ConvertCalcTypedPartialTextFixture(formula, settings, matrix);
        if (literal is null)
        {
            Assert.Null(translated);
            Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Message.Contains("partial text criterion", StringComparison.Ordinal));
            return;
        }

        Assert.NotNull(translated);
        var singletonTextRange = textArea switch
        {
            "A2" or "A2:.A2" => "A2",
            "$A$2" or "$A$2:.$A$2" => "$A$2",
            "$A2:.$A2" => "$A2",
            _ => null
        };
        var textRange = singletonTextRange ?? textArea.Replace(":.", ":", StringComparison.Ordinal);
        var marker = $"IF(ISNUMBER(FIND(\"{literal}\",T({textRange}))),\"x\",\"\")";
        if (textArea is "A2" or "$A$2")
        {
            if (position == 2)
            {
                Assert.StartsWith($"IF(ISTEXT({textRange}),", translated.Value);
                Assert.EndsWith($$""",COUNTIF(IF(ISTEXT({{textRange}}),_xlfn.HSTACK(0),0),0),VALUE("x")))""", translated.Value);
                Assert.DoesNotContain(diagnostics, diagnostic =>
                    diagnostic.Message.Contains("a deleted later criteria range", StringComparison.Ordinal));
            }
            else
            {
                Assert.Contains($"COUNTIFS(IF(ISTEXT({textRange}),_xlfn.HSTACK(0),0),0,", translated.Value);
                Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains(
                    "Excel can show #VALUE! while Calc reports a reference error before reopening", StringComparison.Ordinal));
            }
            Assert.Contains($"IF(ISREF({textRange}),_xlfn.HSTACK({marker}),0),\"x\"", translated.Value);
        }
        else if (singletonTextRange is not null)
        {
            Assert.Contains($"IF(ISREF({textRange}),_xlfn.HSTACK({marker}),0),\"x\"", translated.Value);
            Assert.DoesNotContain($"{textRange}:{textRange}", translated.Value);
        }
        else { Assert.Contains($"{marker},\"x\"", translated.Value); }
        Assert.Contains("\">=\"&N(H2)", translated.Value);
        Assert.Contains("\"<\"&N(H3)", translated.Value);
        var oneCellProjection = singletonTextRange is not null || textArea is "$A$2:.A2" or "A2:.$A$2" or "A$2:.A2";
        var translatedUpperRange = oneCellProjection
            ? upper switch { "C3:.C3" => "C3", "$C$3:.$C$3" => "$C$3", _ => upper.Replace(":.", ":", StringComparison.Ordinal) }
            : upper.Replace(":.", ":", StringComparison.Ordinal);
        Assert.Contains(translatedUpperRange, translated.Value);
        if (oneCellProjection && function is ("SUMIFS" or "AVERAGEIFS"))
        {
            Assert.Contains($"IF(ISREF({translatedUpperRange}),", translated.Value);
            if (singletonTextRange is not null)
            {
                Assert.DoesNotContain($"ROWS({textRange})", translated.Value);
                Assert.DoesNotContain($"COLUMNS({textRange})", translated.Value);
            }
        }
        if (lower is "$D$2:.D2" or "D2:.$D$2")
        {
            Assert.Contains(lower.Replace(":.", ":", StringComparison.Ordinal), translated.Value);
        }
        if (values is "$G$5:.G5") { Assert.Contains("$G$5:G5", translated.Value); }
        if (values is "G5") { Assert.Contains("IFS(G5,", translated.Value); }
        if (lower is "D2" or "$D$2") { Assert.Contains($$"""{{lower}},">="&N(H2)""", translated.Value); }
        Assert.InRange(translated.Value.Length, 1, 8096);
        Assert.Contains("ROWS(", translated.Value);
        Assert.Contains("COLUMNS(", translated.Value);
        Assert.Contains($"--ISNUMBER(FIND(\"{literal}\",T(INDEX(", translated.Value);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains(
            "two live ordered criteria and a case-sensitive partial text criterion", StringComparison.Ordinal));
    }

    private static async Task<(XElement? Formula, IReadOnlyList<ConversionDiagnostic> Diagnostics)>
        ConvertCalcTypedPartialTextFixture(string formula, string settings, bool matrix)
    {
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var cell = new XElement(table + "table-cell", new XAttribute(table + "formula", formula),
            new XAttribute(office + "value-type", "float"), new XAttribute(office + "value", "1"));
        if (matrix)
        {
            cell.SetAttributeValue(table + "number-matrix-rows-spanned", 1);
            cell.SetAttributeValue(table + "number-matrix-columns-spanned", 1);
        }
        using var input = SpreadsheetStyleTests.Package("", "",
            settings + "<table:table table:name=\"Criteria\"><table:table-row>" + cell + "</table:table-row></table:table>");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("1", result.Element(S + "v")?.Value);

        var translated = result.Element(S + "f");
        if (translated is not null)
        {
            Assert.Equal("array", (string?)translated.Attribute("t"));
            Assert.Equal("A1", (string?)translated.Attribute("ref"));
        }
        return (translated, sink.Diagnostics);
    }

    [Fact]
    public async Task CalcSumIfsKeepsTheCompensatedSelectedSumForTwoLocalThresholds()
    {
        using var input = Input("""SUMIFS([.C2:.C9];[.A2:.A9];">="&N([.F2]);[.B2:.B9];"<="&N([.F3]))""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("SUMIFS formula retains #REF!", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("IF(IFERROR(ISREF(F3),FALSE()),IF(ISERROR(N(F3)),N(F3),IF(ISREF(B2:B9),IF(IFERROR(ISREF(F2),FALSE()),IF(ISERROR(N(F2)),N(F2),", formula.Value);
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Contains("""SUMIFS(C2:C9,A2:A9,">="&N(F2),B2:B9,"<="&N(F3))""", formula.Value);
        Assert.Contains("ROWS(C2:C9)=ROWS(A2:A9)", formula.Value);
        Assert.Contains("IF(ROWS(C2:C9)=1,IF(ISERROR(_xlpm.val),1,#N/A),MATCH(1,--ISERROR(_xlpm.val),0))", formula.Value);
        Assert.Contains("INDEX(_xlpm.val,_xlpm.err,1)", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Contains("IF(_xlpm.an=0,0,", formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("COUNTIFS", null, 2, "D11", "-0.5", false, "SUM(_xlfn.MAP(")]
    [InlineData("SUMIFS", "G5:.I7", 0, "D11", "1", false, "_xlfn.REDUCE(")]
    [InlineData("AVERAGEIFS", "G5:.I7", 1, "D11", "-0.5", false, "_xlfn.REDUCE(")]
    [InlineData("COM.MICROSOFT.MINIFS", "G5:.I7", 2, "D11", "1", false, "MATCH(1,--ISERROR(")]
    [InlineData("COM.MICROSOFT.MAXIFS", "G5:.I7", 1, "D11", "0", false, "MATCH(1,--ISERROR(")]
    [InlineData("COUNTIFS", null, 2, "C11", "1", false, "SUM(_xlfn.MAP(")]
    [InlineData("SUMIFS", "G5:.I6", 0, "D11", "1", false, "_xlfn.REDUCE(")]
    [InlineData("SUMIFS", "G5", 0, "D11", "1", false, null)]
    [InlineData("COUNTIFS", null, 1, "D11", "\"1\"", false, "SUM(_xlfn.MAP(")]
    [InlineData("AVERAGEIFS", "G5:.I7", 0, "C11", "\"-1\"", false, "_xlfn.REDUCE(")]
    [InlineData("COUNTIFS", null, 2, "D11", "\"9007199254740993\"", false, null)]
    [InlineData("COUNTIFS", null, 2, "D11", "\"-0\"", false, "SUM(_xlfn.MAP(")]
    [InlineData("AVERAGEIFS", "G5:.I7", 1, "C11", "\"-001\"", false, "_xlfn.REDUCE(")]
    [InlineData("COUNTIFS", null, 2, "D11", "\"0000000000000001\"", false, null)]
    [InlineData("AVERAGEIFS", "G5:.I7", 2, "D11", "1", true, null)]
    [InlineData("AVERAGEIFS", "G5:.I7", 1, "C11", "\"-33%\"", false, "_xlfn.REDUCE(")]
    [InlineData("COUNTIFS", null, 2, "D11", "\"100%\"", false, "SUM(_xlfn.MAP(")]
    [InlineData("COUNTIFS", null, 2, "D11", "\"0000000000000033%\"", false, null)]
    [InlineData("AVERAGEIFS", "G5:.I7", 1, "D11", "NUMBERVALUE(\"0,125\";\",\";\".\")", false, "_xlfn.REDUCE(")]
    [InlineData("SUMIFS", "G5:.I7", 1, "D11", "NUMBERVALUE(\"-001,234.50\";\".\";\",\")", false, "_xlfn.REDUCE(")]
    [InlineData("AVERAGEIFS", "G5:.I7", 2, "C11", "NUMBERVALUE(\"123,456,789,012.345\";\".\";\",\")", false, "_xlfn.REDUCE(")]
    [InlineData("COUNTIFS", null, 2, "D11", "NUMBERVALUE(\"123,456,789,012.3456\";\".\";\",\")", false, null)]
    [InlineData("COUNTIFS", null, 2, "D11", "NUMBERVALUE(\"1,5\";\",\";\",\")", false, null)]
    [InlineData("COUNTIFS", null, 2, "D11", "NUMBERVALUE(\"123456789012345,6\";\",\";\".\")", false, null)]
    [InlineData("AVERAGEIFS", "G5:.I7", 2, "C11", "NUMBERVALUE(\"+123\u202f456\u202f789\u202f012,345\";\",\";\"\u202f\")", false, "_xlfn.REDUCE(")]
    public async Task CalcKeepsTwoOrderedThresholdsAndOneNumericLiteralLiveAcrossAlignedAreas(
        string name, string? values, int literalIndex, string literalEnd, string literal, bool nested, string? reduction)
    {
        var pairs = new List<string>
        {
            """['Left keys'.D5:.F7];">="&N(['First limit'.H2])""",
            """['Right keys'.B9:.D11];"<"&N(['Other limit'.I2])"""
        };
        pairs.Insert(literalIndex, $"['Exact keys'.B9:.{literalEnd}];{literal}");
        if (values is not null) { pairs.Insert(0, $"['Values'.{values}]"); }
        var source = $"{name}({string.Join(';', pairs)})";
        if (nested) { source = $"1+{source}"; }
        var inputCell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(inputCell, "",
            "Left keys", "Right keys", "Exact keys", "Values", "First limit", "Other limit");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        var message = Assert.Single(sink.Diagnostics).Message;
        if (reduction is null)
        {
            Assert.Null(result.Element(S + "f"));
            if (values is not null && !values.Contains(':'))
            {
                Assert.Equal("Multiple-criteria ranges must have identical row and column counts.", message);
            }
            else { Assert.Contains("omitted", message); }
            return;
        }

        var quoted = literal[0] == '"';
        var explicitDecimal = literal.StartsWith("NUMBERVALUE(", StringComparison.Ordinal);
        var expectedLiteral = explicitDecimal ? "numeric criterion with explicit decimal separators"
            : literal.EndsWith("%\"", StringComparison.Ordinal) ? "quoted integer percentage"
            : literal is "\"-0\"" or "\"-001\""
            ? "quoted integer with an explicit sign or padding"
            : quoted ? "quoted canonical integer" : "numeric literal";
        Assert.Contains($"retains two live ordered criteria and a {expectedLiteral}", message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        var native = name.Replace("COM.MICROSOFT.", "_xlfn.", StringComparison.Ordinal);
        var rendered = new List<string>
        {
            """'Left keys'!D5:F7,">="&N('First limit'!H2)""",
            """'Right keys'!B9:D11,"<"&N('Other limit'!I2)"""
        };
        var nativeLiteral = explicitDecimal ? "_xlfn." + literal.Replace(';', ',') : literal;
        rendered.Insert(literalIndex, $"'Exact keys'!B9:{literalEnd},{nativeLiteral}");
        if (values is not null) { rendered.Insert(0, "'Values'!" + values.Replace(":.", ":", StringComparison.Ordinal)); }
        Assert.Contains($"{native}({string.Join(',', rendered)})", formula.Value);
        Assert.Contains(reduction, formula.Value);
        if (quoted) { Assert.Contains("EXACT(", formula.Value); }
        Assert.InRange(formula.Value.Length, 1, 8096);
    }

    [Theory]
    [InlineData(524288, true)]
    [InlineData(524289, false)]
    public async Task CalcCountIfsBoundsTwoOrderedThresholdsAndOneNumericLiteralByAreaSize(int lastRow, bool live)
    {
        // Two columns put these ranges exactly at the area limit and one row over it.
        using var input = Input($$"""COUNTIFS([.B1:.C{{lastRow}}];">="&N([.J2]);[.D1:.E{{lastRow}}];"<"&N([.J3]);[.F1:.G{{lastRow}}];1)""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var message = Assert.Single(sink.Diagnostics).Message;
        if (live)
        {
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains($$"""COUNTIFS(B1:C{{lastRow}},">="&N(J2),D1:E{{lastRow}},"<"&N(J3),F1:G{{lastRow}},1)""", formula.Value);
            Assert.Contains("<=1048576", formula.Value);
            Assert.Contains("retains two live ordered criteria and a numeric literal", message);
        }
        else
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Equal("Criteria expressions require a literal number, logical value or string; dynamic criteria are omitted.", message);
        }
    }

    [Theory]
    [InlineData("""SUMIFS([.$XFC$1048569:.$XFC$1048576];[.$XFA$1048569:.$XFA$1048576];">="&N([.$XFD$1048575]);[.$XFB$1048569:.$XFB$1048576];"<="&N([.$XFD$1048576]))""")]
    public async Task CalcSumIfsOutsidePairedOrderedProfileKeepsTheOriginalDiagnosticAndCache(string source)
    {
        const string message = "Criteria expressions require a literal number, logical value or string; dynamic criteria are omitted.";
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcAverageIfsKeepsTheCompensatedSelectedMeanForTwoLocalThresholds()
    {
        using var input = Input("""AVERAGEIFS([.C2:.C9];[.A2:.A9];">="&N([.F2]);[.B2:.B9];"<="&N([.F3]))""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("retains both live criteria", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("IF(IFERROR(ISREF(F3),FALSE()),IF(ISERROR(N(F3)),N(F3),IF(ISREF(B2:B9),IF(IFERROR(ISREF(F2),FALSE()),IF(ISERROR(N(F2)),N(F2),", formula.Value);
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.StartsWith("IF(IFERROR(AND(IFERROR(_xlfn.ORG.LIBREOFFICE.REGEX", formula.Value, StringComparison.Ordinal);
        Assert.Contains(""",ISREF(C2:C9)),FALSE()),AVERAGEIFS(C2:C9,A2:A9,">="&N(F2),B2:B9,"<="&N(F3)),IF(""", formula.Value);
        Assert.Contains("IF(ROWS(C2:C9)=1,IF(ISERROR(_xlpm.val),1,#N/A),MATCH(1,--ISERROR(_xlpm.val),0))", formula.Value);
        Assert.Contains("INDEX(_xlpm.val,_xlpm.err,1)", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Contains("IF(_xlpm.an=0,#DIV/0!,", formula.Value);
        Assert.Contains("/_xlpm.an", formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("SUMIFS", false)]
    [InlineData("SUMIFS", true)]
    [InlineData("AVERAGEIFS", false)]
    [InlineData("AVERAGEIFS", true)]
    public async Task CalcPairedOrderedValuesKeepThreeExplicitSingletonRangesLive(string function, bool reverse)
    {
        const string lower = """"[.A2:.A2];">="&N([.F2])"""";
        const string upper = """"[.B2:.B2];"<="&N([.F3])"""";
        var first = reverse ? upper : lower;
        var second = reverse ? lower : upper;
        using var input = Input($"{function}([.C2:.C2];{first};{second})");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("retains", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains($"IF(IFERROR(ISREF({(reverse ? "F2" : "F3")}),FALSE()),IF(ISERROR(", formula.Value);
        Assert.Contains("IF(ROWS(C2:C2)=1,IF(ISERROR(_xlpm.val),1,#N/A),MATCH(", formula.Value);
        Assert.True(formula.Value.Length <= 8192);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""AVERAGEIFS([.$XFC$1048569:.$XFC$1048576];[.$XFA$1048569:.$XFA$1048576];">="&N([.$XFD$1048575]);[.$XFB$1048569:.$XFB$1048576];"<="&N([.$XFD$1048576]))""")]
    [InlineData("""AVERAGEIFS([.C2:.C9];[.A2:.A9];">="&N([.F2]);[.B2:.B9];"<="&N([$Other.$F$3]))""")]
    [InlineData("""AVERAGEIFS([.C2:.C2];[.A2];">="&N([.F2]);[.B2:.B2];"<="&N([.F3]))""")]
    [InlineData("""AVERAGEIFS([.C2:.C2];[.A2:.A2];">="&N([.F2]);[.B2:.B2];2)""")]
    public async Task CalcAverageIfsOutsidePairedOrderedProfileKeepsTheOriginalDiagnosticAndCache(string source)
    {
        const string message = "Criteria expressions require a literal number, logical value or string; dynamic criteria are omitted.";
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("COUNTIFS", false, "SUMPRODUCT(")]
    [InlineData("COUNTIFS", true, "SUMPRODUCT(")]
    [InlineData("MINIFS", false, "MIN(")]
    [InlineData("MINIFS", true, "MIN(")]
    [InlineData("MAXIFS", false, "MAX(")]
    [InlineData("MAXIFS", true, "MAX(")]
    public async Task CalcPairedOrderedCountAndExtremaKeepExplicitSingletonRangesLive(string function, bool reverse, string reduction)
    {
        const string lower = """"[.A2:.A2];">="&N([.F2])"""";
        const string upper = """"[.B2:.B2];"<="&N([.F3])"""";
        var first = reverse ? upper : lower;
        var second = reverse ? lower : upper;
        var count = function == "COUNTIFS";
        var call = count ? $"COUNTIFS({first};{second})" : $"COM.MICROSOFT.{function}([.C2:.C2];{first};{second})";
        using var input = Input(call);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("retains", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains($"IF(IFERROR(ISREF({(reverse ? "F2" : "F3")}),FALSE()),IF(ISERROR(", formula.Value);
        Assert.Contains(reduction, formula.Value);
        if (!count)
        {
            var firstThreshold = reverse ? "F3" : "F2";
            var lastThreshold = reverse ? "F2" : "F3";
            Assert.Contains($"ISREF(C2:C2),ISREF({firstThreshold}),ISREF({lastThreshold})", formula.Value, StringComparison.Ordinal);
        }
        Assert.True(formula.Value.Length <= 8096);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""COUNTIFS(['First key'.A2:.A2];">="&N([.F2]);['Second key'.B2:.B2];"<="&N([.F3]))""", true)]
    [InlineData("""COUNTIFS(['Second key'.B2:.B2];"<="&N([.F3]);[.A2:.A2];">="&N([.F2]))""", true)]
    [InlineData("""COM.MICROSOFT.MINIFS(['Values'.C2:.C2];['First key'.A2:.A2];">="&N([.F2]);['Second key'.B2:.B2];"<="&N([.F3]))""", true)]
    [InlineData("""COM.MICROSOFT.MAXIFS(['Values'.C2:.C2];['Second key'.B2:.B2];"<="&N([.F3]);['First key'.A2:.A2];">="&N([.F2]))""", true)]
    [InlineData("""COM.MICROSOFT.MAXIFS(['Values'.C2:.C2];[.A2:.A2];">="&N([.F2]);[.B2:.B2];"<="&N([.F3]))""", true)]
    [InlineData("""COUNTIFS(['First key'.A2];">="&N([.F2]);['Second key'.B2:.B2];"<="&N([.F3]))""", false)]
    [InlineData("""COUNTIFS(['First key'.$A$2:.$A$2];">="&N([.F2]);['Second key'.B2:.B2];"<="&N([.F3]))""", false)]
    [InlineData("""COUNTIFS(['First key'.A2:.A2];">="&N(['First key'.F2]);['Second key'.B2:.B2];"<="&N([.F3]))""", false)]
    [InlineData("""COM.MICROSOFT.MINIFS(['Values'.C2:.C2];['First key'.A2:.A2];">="&N([.F2]);['Second key'.B2:.B3];"<="&N([.F3]))""", false)]
    [InlineData("""SUMIFS(['Values'.C2:.C2];['First key'.A2:.A2];">="&N([.F2]);['Second key'.B2:.B2];"<="&N([.F3]))""", false)]
    public async Task CalcPairedOrderedCountAndExtremaKeepQualifiedSingletonRangesLive(string source, bool live)
    {
        var formulaCell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(formulaCell, "", "First key", "Second key", "Values");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", diagnostic, StringComparison.Ordinal);
            return;
        }
        Assert.Contains("retains both live criteria", diagnostic, StringComparison.Ordinal);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("ISREF(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("N(F2)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("N(F3)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("!", formula.Value, StringComparison.Ordinal);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""COUNTIF(['Order keys'.B2:.D2];">="&N(['Order owner'.F2]))""", true)]
    [InlineData("""SUMIF([.B2:.D2];">="&N(['Order owner'.F2]))""", true)]
    [InlineData("""AVERAGEIF(['Order keys'.B5:.D7];"<"&N([.F2]))""", true)]
    [InlineData("""SUMIF(['Order keys'.B5:.D7];"<"&N(['Order owner'.F2]))""", true)]
    [InlineData("""AVERAGEIF(['Order keys'.B5:.D7];"<"&N(['Order owner'.F2]))""", true)]
    [InlineData("""AVERAGEIF(['Order keys'.D7:.B5];"<"&N(['Order owner'.F2]))""", false)]
    [InlineData("""IFERROR(COUNTIF(['Order keys'.B5:.D7];"<"&N(['Order owner'.F2]));42)""", false)]
    public async Task CalcSingleOrderedRowAndRectangleKeepQualifiedInputsLive(string source, bool live)
    {
        var formulaCell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(formulaCell, "", "Order keys", "Order owner");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", diagnostic, StringComparison.Ordinal);
            return;
        }
        Assert.Contains("retains #REF!", diagnostic, StringComparison.Ordinal);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("ISREF(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("1048576", formula.Value, StringComparison.Ordinal);
        Assert.Contains("!", formula.Value, StringComparison.Ordinal);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("MINIFS", "MIN")]
    [InlineData("MAXIFS", "MAX")]
    public async Task CalcExtremaKeepPairedOrderedCriteriaAndExplicitSingletonResults(string function, string reduction)
    {
        using var input = Input($$"""COM.MICROSOFT.{{function}}([.C2:.C9];[.A2:.A9];">="&N([.F2]);[.B2:.B9];"<="&N([.F3]))""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains($"An XLSX {function} with a deleted criteria range", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("IF(IFERROR(ISREF(F3),FALSE()),IF(ISERROR(N(F3)),N(F3),IF(ISREF(B2:B9),IF(IFERROR(ISREF(F2),FALSE()),IF(ISERROR(N(F2)),N(F2),", formula.Value);
        Assert.StartsWith("IF(IFERROR(AND(IFERROR(_xlfn.ORG.LIBREOFFICE.REGEX", formula.Value, StringComparison.Ordinal);
        Assert.Contains($$"""_xlfn.{{function}}(C2:C9,A2:A9,">="&N(F2),B2:B9,"<="&N(F3))""", formula.Value);
        Assert.Contains("MATCH(1,--ISERROR(_xlpm.c.0.samples),0)", formula.Value);
        Assert.Contains("IF(ROWS(C2:C9)=1,IF(ISERROR(_xlpm.c.0.samples),_xlpm.c.0.samples,IF(ISNUMBER(_xlpm.c.0.samples)+ISLOGICAL(_xlpm.c.0.samples),_xlpm.c.0.samples*1,0)),_xlfn.LET(", formula.Value);
        Assert.Contains($"IF(ISNA(_xlpm.firsterr),{reduction}(IF(", formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcPairedExtremumOutsideTheLocalColumnProfileKeepsItsCache()
    {
        const string message = "Criteria expressions require a literal number, logical value or string; dynamic criteria are omitted.";
        using var input = Input("""COM.MICROSOFT.MAXIFS([.C2:.C9];[.A2:.A9];">="&N([.F2]);[.B2:.B9];"<="&N([$Other.$F$3]))""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("N([.H3])", true)]
    [InlineData("\"=\"&N([.H3])", false)]
    public async Task CalcCountIfsKeepsTwoBareNumericCriteriaLiveWithLocalThresholds(string last, bool live)
    {
        var cellInput = SpreadsheetFormulaTests.Cell($"of:=COUNTIFS([.B2:.B9];N([.H2]);[.C2:.C9];{last})", "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cellInput, "", "Other");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var message = Assert.Single(strict.Diagnostics).Message;
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (live)
        {
            Assert.Contains("retains two live numeric equality criteria", message);
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains("COUNTIFS(B2:B9,N(H2),C2:C9,N(H3))", formula.Value);
            Assert.Contains("IF(ISERROR(N(H3)),N(H3),IF(ISREF(C2:C9),IF(IFERROR(ISREF(H2)", formula.Value);
            Assert.Contains("IF(ISBLANK(INDEX(B2:B9,_xlpm.numeric.row,1)),0", formula.Value);
            Assert.Contains("IF(ISBLANK(INDEX(C2:C9,_xlpm.numeric.row,1)),0", formula.Value);
        }
        else
        {
            Assert.Contains("dynamic criteria are omitted", message);
            Assert.Null(cell.Element(S + "f"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("[.B2:.D2]", "[.B4:.D4]", "B2:D2", "B4:D4", "1,_xlpm.numeric.row")]
    [InlineData("[.B2:.D3]", "[.B4:.D5]", "B2:D3", "B4:D5", "_xlpm.numeric.row,_xlpm.numeric.column")]
    [InlineData("[.B2:.D3]", "[.B4:.C6]", "B2:D3", "B4:C6", "")]
    [InlineData("[.B2]", "[.B4]", "B2", "B4", "")]
    public async Task CalcCountIfsPairsAlignedCriteriaCellsAcrossWorksheetAxes(
        string first, string second, string firstCells, string secondCells, string indices)
    {
        using var input = Input($"COUNTIFS({first};N([.H2]);{second};N([.H3]))");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var message = Assert.Single(strict.Diagnostics).Message;
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (indices.Length != 0)
        {
            Assert.Contains("retains two live numeric equality criteria", message);
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains($"AND(ROWS({firstCells})=ROWS({secondCells}),COLUMNS({firstCells})=COLUMNS({secondCells}))", formula.Value);
            Assert.Contains($"IF(ISBLANK(INDEX({firstCells},{indices})),0", formula.Value);
            Assert.Contains($"IF(ISBLANK(INDEX({secondCells},{indices})),0", formula.Value);
            Assert.Contains($"SUM(_xlfn.MAP(_xlfn.SEQUENCE(COLUMNS({firstCells}))", formula.Value);
        }
        else
        {
            Assert.Contains("dynamic criteria are omitted", message);
            Assert.Null(cell.Element(S + "f"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("SUMIFS", "[.A2:.C2]", "[.A4:.C4]", "[.A6:.C6]", null)]
    [InlineData("AVERAGEIFS", "[.A2:.C3]", "[.A4:.C5]", "[.A6:.C7]", null)]
    [InlineData("SUMIFS", "[.A2:.B4]", "[.A6:.C7]", "[.A9:.C10]", "Multiple-criteria ranges must have identical")]
    [InlineData("AVERAGEIFS", "[.A2:.B600001]", "[.C2:.D600001]", "[.E2:.F600001]", "dynamic criteria are omitted")]
    public async Task CalcPairedNumericReductionsReadAlignedValueAreasInColumnOrder(
        string function, string values, string first, string second, string? fallback)
    {
        using var input = Input($"{function}({values};{first};N([.H2]);{second};N([.H3]))");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var message = Assert.Single(strict.Diagnostics).Message;
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (fallback is null)
        {
            Assert.Contains("more than 1,048,576 positions", message);
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains("*COLUMNS(", formula.Value);
            Assert.Contains("<=1048576", formula.Value);
            Assert.Contains("_xlfn.MAP(_xlfn.SEQUENCE(_xlpm.numeric.size,1,0)", formula.Value);
            Assert.Contains("MOD(_xlpm.numeric.point,_xlpm.numeric.rows)+1", formula.Value);
            Assert.Contains("INT(_xlpm.numeric.point/_xlpm.numeric.rows)+1", formula.Value);
            Assert.Contains("IF(ROWS(_xlpm.val)=1,IF(ISERROR(_xlpm.val),1,#N/A)", formula.Value);
        }
        else
        {
            Assert.Contains(fallback, message);
            Assert.Null(cell.Element(S + "f"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("MINIFS", "[.A2:.A4]", "[.B2:.B4]", "[.C2:.C4]", "column")]
    [InlineData("MAXIFS", "[.A2:.A4]", "[.C2:.C4]", "[.B2:.B4]", "column")]
    [InlineData("MAXIFS", "[.A2:.C2]", "[.A4:.C4]", "[.A6:.C6]", "area")]
    [InlineData("MINIFS", "[.A2:.C3]", "[.A6:.C7]", "[.A4:.C5]", "area")]
    [InlineData("MAXIFS", "[.A2:.C3]", "[.A4:.C5]", "[.A6:.C7]", "area")]
    [InlineData("MINIFS", "[.A2:.B4]", "[.A6:.C7]", "[.A9:.C10]", "unequal")]
    [InlineData("MAXIFS", "[.A2]", "[.A4]", "[.A6]", "dynamic")]
    public async Task CalcPairedNumericExtremaKeepTypedAlignedSelectedValues(
        string function, string values, string first, string second, string profile)
    {
        using var input = Input($"COM.MICROSOFT.{function}({values};{first};N([.H2]);{second};N([.H3]))");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var message = Assert.Single(strict.Diagnostics).Message;
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (profile is "column" or "area")
        {
            Assert.StartsWith($"The XLSX {function} retains two live numeric equality criteria.", message);
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains($"_xlfn.{function}(", formula.Value);
            Assert.Contains("MATCH(1,--ISERROR(_xlpm.val),0)", formula.Value);
            Assert.Contains("IF(ISERROR(_xlpm.val),_xlpm.val,", formula.Value);
            Assert.Contains(profile == "area"
                ? "_xlfn.MAP(_xlfn.SEQUENCE(_xlpm.numeric.size,1,0)"
                : "_xlfn.MAP(_xlfn.SEQUENCE(ROWS(", formula.Value);
        }
        else
        {
            Assert.Contains(profile == "unequal" ? "Multiple-criteria ranges must have identical" : "dynamic criteria are omitted", message);
            Assert.Null(cell.Element(S + "f"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("SUMIFS", "[.A2:.A9]", true)]
    [InlineData("AVERAGEIFS", "[.A2:.A9]", true)]
    [InlineData("AVERAGEIFS", "[.A2:.A8]", false)]
    [InlineData("SUMIFS", "[.A2:.A8]", false)]
    public async Task CalcKeepsPairedBareNumericReductionsLiveWithAlignedValues(string function, string values, bool live)
    {
        using var input = Input($"{function}({values};[.B2:.B9];N([.H2]);[.C2:.C9];N([.H3]))");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var message = Assert.Single(strict.Diagnostics).Message;
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (live)
        {
            Assert.Contains("retains two live numeric equality criteria", message);
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains($"{function}(A2:A9,B2:B9,N(H2),C2:C9,N(H3))", formula.Value);
            Assert.Contains("IF(ISERROR(N(H3)),N(H3),IF(ISREF(C2:C9),IF(IFERROR(ISREF(H2)", formula.Value);
            Assert.Contains("IF(ROWS(A2:A9)=1,IF(ISERROR(_xlpm.val),1,#N/A)", formula.Value);
            Assert.Contains("_xlfn.REDUCE(", formula.Value);
            Assert.True(formula.Value.Length <= 8192);
        }
        else
        {
            Assert.Contains("identical row and column counts", message);
            Assert.Null(cell.Element(S + "f"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""SUMIF([.A2:.A8];N([.H2]))""", "A2:A8", true)]
    [InlineData("""AVERAGEIF([.B10:.H10];N([.H2]))""", "B10:H10", true)]
    [InlineData("""SUMIF([.B13:.D15];N([.H2]))""", "B13:D15", true)]
    [InlineData("""AVERAGEIF([.B13:.D15];N([.H2]))""", "B13:D15", true)]
    [InlineData("""SUMIF([Foreign.A2:.A8];N([.H2]))""", "A2:A8", false)]
    [InlineData("""SUMIF([.A2:.A2];N([.H2]))""", "A2:A2", false)]
    [InlineData("""IFERROR(AVERAGEIF([.A2:.A8];N([.H2]));42)""", "A2:A8", false)]
    public async Task CalcKeepsOneNumericEqualityWithImplicitValuesLive(string source, string range, bool live)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Foreign");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(result.Element(S + "f"));
            return;
        }

        Assert.Contains("retains its live numeric equality criterion", Assert.Single(sink.Diagnostics).Message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"{range},N(H2))", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"IF(ROWS({range})*COLUMNS({range})<=1048576,_xlfn.LET(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.MAP(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.REDUCE(", formula.Value, StringComparison.Ordinal);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""SUMIF([.A3:.A7];N([.H2]);[.E3])""", "E3", true)]
    [InlineData("""SUMIF([.A2:.A8];N([.H2]);[.B2:.B8])""", "B2:B8", true)]
    [InlineData("""SUMIF([.A10:.C10];N([.H2]);[.E10:.F10])""", "E10:F10", true)]
    [InlineData("""AVERAGEIF([.A10:.C10];N([.H2]);[.E10:.H10])""", "E10:H10", true)]
    [InlineData("""AVERAGEIF([.A14:.C16];N([.H2]);['Value ledger'.E14:.F15])""", "'Value ledger'!E14:F15", true)]
    [InlineData("""SUMIF(['Foreign keys'.A14:.C16];N([.H2]);[.E14:.F15])""", "E14:F15", false)]
    [InlineData("""IFERROR(SUMIF([.A14:.C16];N([.H2]);[.E14:.F15]);42)""", "E14:F15", false)]
    [InlineData("""SUMIF([.A3:.A3];N([.H2]);[.E3])""", "E3", false)]
    [InlineData("""SUMIF([.A1:.B1048576];N([.H2]);[.E3])""", "E3", false)]
    public async Task CalcProjectsExplicitValuesForOneNumericEquality(string expression, string anchor, bool live)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Value ledger", "Foreign keys");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", Assert.Single(sink.Diagnostics).Message);
            return;
        }

        Assert.Contains("live numeric equality criterion and top-left value projection", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(sink.Diagnostics[0].Message, Assert.Single(strictSink.Diagnostics).Message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"OFFSET({anchor},0,0,MIN(ROWS(", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"1048576-ROW(INDEX({anchor},1,1))+1)", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"16384-COLUMN(INDEX({anchor},1,1))+1)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.MAP(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.REDUCE(", formula.Value, StringComparison.Ordinal);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""COUNTIF([.A3:.A7];N(['Price''s settings'.H2]))""", true, true)]
    [InlineData("""COUNTIF(['Foreign keys'.A14:.C16];N(['Price''s settings'.H2]))""", true, true)]
    [InlineData("""AVERAGEIF([.A2:.A8];N([Foreign.H2]))""", true, false)]
    [InlineData("""AVERAGEIF([.A14:.C16];N(['Value ledger'.H2]);[.E14:.F15])""", true, false)]
    [InlineData("""SUMIF([.A10:.C10];N(['Price''s settings'.H2]))""", true, false)]
    [InlineData("""SUMIF([.A14:.C16];N(['Price''s settings'.H2]);['Value ledger'.E14:.F15])""", true, false)]
    [InlineData("""COUNTIF([.A14:.C16];"="&N(['Price''s settings'.H2]))""", false, false)]
    [InlineData("""IFERROR(AVERAGEIF([.A14:.C16];N(['Price''s settings'.H2]));42)""", false, false)]
    [InlineData("""AVERAGEIF(['Foreign keys'.A14:.C16];N(['Price''s settings'.H2]);['Value ledger'.E14:.F15])""", false, false)]
    public async Task CalcUsesQualifiedNumericThresholdForSingleCriterion(string expression, bool live, bool strict)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Price's settings", "Foreign keys", "Value ledger", "Foreign");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strictOutput = new MemoryStream();
        if (strict)
        {
            await SpreadsheetConverter.ConvertAsync(input, strictOutput, new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None);
            await SpreadsheetFormulaTests.Validate(strictOutput);
            Assert.Empty(strictSink.Diagnostics);
        }
        else
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, strictOutput,
                new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        }

        Assert.Equal(0, budget.Current);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", Assert.Single(sink.Diagnostics).Message);
            return;
        }

        if (strict)
        {
            Assert.Empty(sink.Diagnostics);
            Assert.Equal(strictOutput.ToArray(), output.ToArray());
        }
        else
        {
            Assert.Contains("live numeric equality criterion", Assert.Single(sink.Diagnostics).Message);
        }
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        var sheet = expression.Contains("Price''s settings", StringComparison.Ordinal) ? "Price''s settings"
            : expression.Contains("Value ledger", StringComparison.Ordinal) ? "Value ledger" : "Foreign";
        Assert.Contains($"ISREF('{sheet}'!H2)", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"N('{sheet}'!H2)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.MAP(", formula.Value, StringComparison.Ordinal);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""SUMIFS(['Manager''s amounts'.D6:.D8];[.B6:.B8];N([.H2]);[.C6:.C8];N([.H3]))""", true)]
    [InlineData("""AVERAGEIFS(['Manager''s amounts'.B10:.D10];[.B13:.D13];N([.H3]);[.B12:.D12];N([.H2]))""", true)]
    [InlineData("""SUMIFS(['Manager''s amounts'.K14:.M16];[.B14:.D16];N([.H2]);[.F14:.H16];N([.H3]))""", true)]
    [InlineData("""AVERAGEIFS(['Manager''s amounts'.K14:.M16];[.F14:.H16];N([.H3]);[.B14:.D16];N([.H2]))""", true)]
    [InlineData("""SUMIFS(['Manager''s amounts'.K14:.M16];['Foreign keys'.B14:.D16];N([.H2]);[.F14:.H16];N([.H3]))""", false)]
    [InlineData("""AVERAGEIFS(['Manager''s amounts'.K14:.L16];[.F14:.H16];N([.H3]);[.B14:.D16];N([.H2]))""", false)]
    public async Task CalcKeepsPairedLocalNumericCriteriaAndSeparateForeignValuesLive(string source, bool live)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Manager's amounts", "Foreign keys");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(result.Element(S + "f"));
            return;
        }

        Assert.Contains("retains two live numeric equality criteria", Assert.Single(sink.Diagnostics).Message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("ISREF('Manager''s amounts'!", formula.Value);
        Assert.Contains("ROWS('Manager''s amounts'!", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Contains("ISREF(H2)", formula.Value);
        Assert.Contains("ISREF(H3)", formula.Value);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""COUNTIFS([.B2:.B9];N([.H2]);[.C2:.C9];N([$Other.H3]))""", "H2", "'Other'!H3", null)]
    [InlineData("""COUNTIFS([.A14:.C16];N(['Price''s settings'.H2]);[.A14:.C16];N([.H2]))""", "'Price''s settings'!H2", "H2", null)]
    [InlineData("""SUMIFS(['Manager''s amounts'.K14:.M16];[.B14:.D16];N(['Foreign keys'.H2]);[.F14:.H16];N([.H3]))""", "'Foreign keys'!H2", "H3", null)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];N(['Left keys'.H2]);['Right''s keys'.D5:.F7];N([.J3]))""", "'Left keys'!H2", "J3", null)]
    [InlineData("""COUNTIFS([.B8:.D8];N(['Param''s window'.B2]);[.B9:.D9];N(['Second inputs'.C3]))""", "'Param''s window'!B2", "'Second inputs'!C3", null)]
    [InlineData("""SUMIFS([.D2:.D5];[.B2:.B5];N(['Param''s window'.B2]);[.C2:.C5];N([.H3]))""", "'Param''s window'!B2", "H3", null)]
    [InlineData("""AVERAGEIFS([.K13:.M15];[.B13:.D15];N([.H2]);[.F13:.H15];N(['Second inputs'.C3]))""", "H2", "'Second inputs'!C3", null)]
    [InlineData("""COM.MICROSOFT.MINIFS([.K13:.M15];[.B13:.D15];N(['Param''s window'.B2]);[.F13:.H15];N(['Second inputs'.C3]))""", "'Param''s window'!B2", "'Second inputs'!C3", null)]
    [InlineData("""COM.MICROSOFT.MAXIFS([.K13:.M15];[.F13:.H15];N([.H3]);[.B13:.D15];N(['Param''s window'.B2]))""", "H3", "'Param''s window'!B2", null)]
    [InlineData("""SUMIFS([.K13:.L15];[.B13:.D15];N(['Param''s window'.B2]);[.F13:.H15];N(['Second inputs'.C3]))""", null, null, "Multiple-criteria ranges must have identical")]
    [InlineData("""IFERROR(SUMIFS([.K13:.M15];[.B13:.D15];N(['Param''s window'.B2]);[.F13:.H15];N(['Second inputs'.C3]));42)""", null, null, "dynamic criteria are omitted")]
    public async Task CalcKeepsPairedNumericThresholdsOnWorkbookSheets(string source, string? first, string? second, string? unsupported)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Manager's amounts", "Foreign keys",
            "Left keys", "Right's keys", "Param's window", "Second inputs", "Other", "Price's settings");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        Assert.Equal(diagnostic, Assert.Single(strict.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        if (first is null || second is null)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains(Assert.IsType<string>(unsupported), diagnostic);
            return;
        }

        Assert.Contains("retains two live numeric equality criteria", diagnostic);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"ISREF({first}),ISREF({second})", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"N({first})", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"N({second})", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.MAP(", formula.Value, StringComparison.Ordinal);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""COUNTIFS([.B2:.B5];N(['Param''s window'.B2]);[.C2:.C5];"<="&N(['Second inputs'.C3]))""", "'Param''s window'!B2", "'Second inputs'!C3", null)]
    [InlineData("""COUNTIFS([.B9:.D9];"<="&N(['Second inputs'.C3]);[.B8:.D8];N([.H2]))""", "'Second inputs'!C3", "H2", null)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];N([.J2]);['Right''s keys'.B9:.D11];">"&N(['Right''s keys'.I2]))""", "J2", "'Right''s keys'!I2", null)]
    [InlineData("""SUMIFS(['Value ledger'.K13:.M15];[.B13:.D15];N(['Param''s window'.B2]);[.F13:.H15];"<="&N(['Second inputs'.C3]))""", "'Param''s window'!B2", "'Second inputs'!C3", null)]
    [InlineData("""AVERAGEIFS([.B10:.D10];[.B9:.D9];"<="&N([.H3]);[.B8:.D8];N(['Param''s window'.B2]))""", "H3", "'Param''s window'!B2", null)]
    [InlineData("""COM.MICROSOFT.MINIFS([.K13:.M15];[.B13:.D15];N(['Param''s window'.B2]);[.F13:.H15];"<="&N(['Second inputs'.C3]))""", "'Param''s window'!B2", "'Second inputs'!C3", null)]
    [InlineData("""COM.MICROSOFT.MAXIFS([.K13:.M15];[.F13:.H15];"<="&N([.H3]);[.B13:.D15];N(['Param''s window'.B2]))""", "H3", "'Param''s window'!B2", null)]
    [InlineData("""SUMIFS([.K13:.L15];[.B13:.D15];N(['Param''s window'.B2]);[.F13:.H15];"<="&N(['Second inputs'.C3]))""", null, null, "Multiple-criteria ranges must have identical")]
    [InlineData("""IFERROR(SUMIFS([.K13:.M15];[.B13:.D15];N(['Param''s window'.B2]);[.F13:.H15];"<="&N(['Second inputs'.C3]));42)""", null, null, "dynamic criteria are omitted")]
    [InlineData("""COM.MICROSOFT.MINIFS(['Value ledger'.K13:.M15];[.B13:.D15];N(['Param''s window'.B2]);[.F13:.H15];"<="&N(['Second inputs'.C3]))""", "'Param''s window'!B2", "'Second inputs'!C3", null)]
    [InlineData("""COM.MICROSOFT.MAXIFS(['Value ledger'.G5:.I7];['Right''s keys'.B9:.D11];">="&N(['Second inputs'.C3]);['Left keys'.D5:.F7];N(['Param''s window'.B2]))""", "'Second inputs'!C3", "'Param''s window'!B2", null)]
    [InlineData("""COM.MICROSOFT.MINIFS([.D6:.D8];['Left keys'.B6:.B8];N([.H2]);['Right''s keys'.C6:.C8];"<"&N([.H3]))""", "H2", "H3", null)]
    [InlineData("""COM.MICROSOFT.MAXIFS(['Value ledger'.G5:.I7];['Left keys'.D5:.F7];N(['Param''s window'.B2]);['Right''s keys'.B9:.C11];">="&N(['Second inputs'.C3]))""", null, null, "dynamic criteria are omitted")]
    [InlineData("""IFERROR(COM.MICROSOFT.MINIFS(['Value ledger'.G5:.I7];['Left keys'.D5:.F7];N(['Param''s window'.B2]);['Right''s keys'.B9:.D11];">="&N(['Second inputs'.C3]));42)""", null, null, "dynamic criteria are omitted")]
    [InlineData("""COM.MICROSOFT.MINIFS(['Value ledger'.G5:.G5];['Left keys'.D5:.D5];N(['Param''s window'.B2]);['Right''s keys'.B9:.B9];">="&N(['Second inputs'.C3]))""", null, null, "dynamic criteria are omitted")]
    public async Task CalcKeepsMixedNumericThresholdsOnWorkbookSheets(string source, string? first, string? last, string? unsupported)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Value ledger", "Left keys", "Right's keys", "Param's window", "Second inputs");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        Assert.Equal(diagnostic, Assert.Single(strict.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        if (first is null || last is null)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains(Assert.IsType<string>(unsupported), diagnostic);
            return;
        }

        Assert.Contains("retains one live numeric equality and one live ordered criterion", diagnostic);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"ISREF({first}),ISREF({last})", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"N({first})", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"N({last})", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.MAP(", formula.Value, StringComparison.Ordinal);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""[.B2:.B9];N([.H2]);[.C2:.C9];">="&N([.H3])""", true)]
    [InlineData("""[.C2:.C9];"<"&N([.H3]);[.B2:.B9];N([.H2])""", true)]
    [InlineData("""[.B2:.B9];"="&N([.H2]);[.C2:.C9];">="&N([.H3])""", false)]
    public async Task CalcCountIfsKeepsMixedBareNumericAndOrderedCriteriaLive(string criteria, bool live)
    {
        using var input = Input($"COUNTIFS({criteria})");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var message = Assert.Single(strict.Diagnostics).Message;
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (live)
        {
            Assert.Contains("one live numeric equality and one live ordered criterion", message);
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains("_xlpm.criteria.raw,N(H3)", formula.Value);
            Assert.Contains("_xlpm.criteria.equals,N(H2)", formula.Value);
            Assert.Contains("IF(ISBLANK(INDEX(B2:B9,_xlpm.numeric.row,1)),0", formula.Value);
            Assert.Contains("_xlfn.MAP(", formula.Value);
            Assert.True(formula.Value.Length <= 8192);
        }
        else
        {
            Assert.Contains("dynamic criteria are omitted", message);
            Assert.Null(cell.Element(S + "f"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""NUMBERVALUE(T([.H2]);",";" ")""", "[.D2:.E4]", true, true, true)]
    [InlineData("""NUMBERVALUE([.H2];",";" ")""", "[.D2:.E4]", true, true, false)]
    [InlineData("""NUMBERVALUE(T([.H2:.H3]);",";" ")""", "[.D2:.E4]", true, true, false)]
    [InlineData("""NUMBERVALUE(T([.H2]);[.H4];" ")""", "[.D2:.E4]", true, true, false)]
    [InlineData("""NUMBERVALUE(T([.H2]);",";" ")""", "[.D2:.E4]", true, true, true)]
    [InlineData("""NUMBERVALUE(T([.H2]);",";" ")""", "[.D2:.F3]", true, true, false)]
    [InlineData("""NUMBERVALUE(T([.H2]);",";" ")""", "[.D2:.E4]", false, true, false)]
    [InlineData("""NUMBERVALUE(T([.H2]);",";" ")""", "[.D2:.E4]", true, false, true)]
    [InlineData("""NUMBERVALUE(T([.H2]);[.H4];" ")""", "[.D2:.E4]", true, false, false)]
    [InlineData("""NUMBERVALUE(T([.H2]);".";",")""", "[.D2:.E4]", true, true, true)]
    [InlineData("""NUMBERVALUE(T([.H2]);".";",")""", "[.D2:.E4]", true, false, true)]
    [InlineData("""NUMBERVALUE([.H2];".";",")""", "[.D2:.E4]", true, true, false)]
    [InlineData("""NUMBERVALUE(T([.H2]);".";" ")""", "[.D2:.E4]", true, false, true)]
    [InlineData("""NUMBERVALUE(T([.H2]);",";".")""", "[.D2:.E4]", true, true, true)]
    [InlineData("NUMBERVALUE(T([.H2]);\",\";\"\u00a0\")", "[.D2:.E4]", true, false, true)]
    public async Task CalcCountIfsKeepsLocalizedTextCriterionLiveWithTypedRectangularKeys(
        string criterion, string orderedRange, bool calc, bool exactFirst, bool live)
    {
        var exact = $"[.B2:.C4];{criterion}";
        var ordered = $"""{orderedRange};">="&N([.H3])""";
        using var input = Input(exactFirst ? $"COUNTIFS({exact};{ordered})" : $"COUNTIFS({ordered};{exact})");
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, diagnostic);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(cell.Element(S + "f"));
            return;
        }

        Assert.Equal(193, refused.Length);
        Assert.Contains("parsed localized text criterion", diagnostic);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        var separators = criterion[(criterion.IndexOf(';') + 1)..].Replace(';', ',');
        var nativeCriterion = "_xlfn.NUMBERVALUE(T(H2)," + separators;
        var native = exactFirst
            ? $"""COUNTIFS(B2:C4,{nativeCriterion},D2:E4,">="&N(H3))"""
            : $"""COUNTIFS(D2:E4,">="&N(H3),B2:C4,{nativeCriterion})""";
        var grouping = criterion[(criterion.LastIndexOf(';') + 1)..^1];
        Assert.Contains($"""SUBSTITUTE(_xlpm.nv.i,{grouping},"")""", formula.Value, StringComparison.Ordinal);
        Assert.Contains(native, formula.Value, StringComparison.Ordinal);
        const string parser = "_xlfn.LET(_xlpm.criteria.decimal,";
        var parse = formula.Value.IndexOf(parser, StringComparison.Ordinal);
        var threshold = formula.Value.IndexOf("IF(ISERROR(N(H3)),N(H3),", StringComparison.Ordinal);
        var fold = formula.Value.IndexOf("ISBLANK(INDEX(B2:C4,", StringComparison.Ordinal);
        Assert.True(threshold >= 0 && threshold < parse && parse < fold);
        Assert.Equal(parse, formula.Value.LastIndexOf(parser, StringComparison.Ordinal));
        const string orderedArea = "ISREF(D2:E4)";
        const string exactArea = "ISREF(B2:C4)";
        var orderedReference = formula.Value.IndexOf(orderedArea, StringComparison.Ordinal);
        Assert.True(threshold < orderedReference);
        Assert.True(exactFirst ? orderedReference < parse : parse < orderedReference);
        Assert.True(parse < formula.Value.IndexOf(exactArea, StringComparison.Ordinal));
        Assert.Equal(orderedReference, formula.Value.LastIndexOf(orderedArea, StringComparison.Ordinal));
        Assert.Contains("ROWS(B2:C4)=ROWS(D2:E4)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("COLUMNS(B2:C4)=COLUMNS(D2:E4)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.MAP(", formula.Value, StringComparison.Ordinal);
        Assert.True(formula.Value.Length <= 8192);
    }

    [Theory]
    [InlineData(0, """NUMBERVALUE(T([.H2]);".";",")""", "[.F2:.G4]", true)]
    [InlineData(1, """NUMBERVALUE(T([.H2]);".";",")""", "[.F2:.G4]", true)]
    [InlineData(2, """NUMBERVALUE(T([.H2]);".";",")""", "[.F2:.G4]", true)]
    [InlineData(2, """NUMBERVALUE(T([.H2]);",";" ")""", "[.F2:.G4]", true)]
    [InlineData(2, """NUMBERVALUE([.H2];".";",")""", "[.F2:.G4]", false)]
    [InlineData(0, """NUMBERVALUE(T([.H2]);".";",")""", "[.F2:.H3]", false)]
    [InlineData(0, """NUMBERVALUE(T([.H2]);",";".")""", "[.F2:.G4]", true)]
    [InlineData(1, "NUMBERVALUE(T([.H2]);\",\";\"\u00a0\")", "[.F2:.G4]", true)]
    public async Task CalcCountIfsKeepsLocalizedTextWithTwoLiveThresholds(
        int exactIndex, string criterion, string upperArea, bool live)
    {
        List<string> arguments = ["""[.D2:.E4];">="&N([.H3])""", $"""{upperArea};"<"&N([.H4])"""];
        arguments.Insert(exactIndex, $"[.B2:.C4];{criterion}");
        using var input = Input($"COUNTIFS({string.Join(';', arguments)})");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, diagnostic);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(cell.Element(S + "f"));
            return;
        }

        Assert.Contains("two live ordered criteria", diagnostic);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        var separators = criterion[(criterion.IndexOf(';') + 1)..].Replace(';', ',');
        var nativeCriterion = "_xlfn.NUMBERVALUE(T(H2)," + separators;
        var lowerNative = exactIndex == 0 ? """D2:E4,">="&N(H3)"""
            : """D2:E4,">="&IF(IFERROR(ISREF(H3),FALSE()),N(H3),INDEX(0,2,1))""";
        List<string> native = [lowerNative, """F2:G4,"<"&N(H4)"""];
        native.Insert(exactIndex, $"B2:C4,{nativeCriterion}");
        Assert.Contains($"COUNTIFS({string.Join(',', native)})", formula.Value, StringComparison.Ordinal);
        const string parser = "_xlfn.LET(_xlpm.nv.t,T(H2)";
        var parse = formula.Value.IndexOf(parser, StringComparison.Ordinal);
        var lowerError = formula.Value.IndexOf("IF(ISERROR(N(H3)),N(H3),", StringComparison.Ordinal);
        var upperError = formula.Value.IndexOf("IF(ISERROR(N(H4)),N(H4),", StringComparison.Ordinal);
        var upperRange = formula.Value.IndexOf("ISREF(F2:G4)", StringComparison.Ordinal);
        Assert.True(upperError >= 0 && upperError < parse && upperError < lowerError);
        Assert.True(exactIndex == 0 ? lowerError < parse : parse < lowerError);
        Assert.True(exactIndex == 2 ? parse < upperRange : upperRange < parse);
        Assert.Equal(parse, formula.Value.LastIndexOf(parser, StringComparison.Ordinal));
        Assert.True(formula.Value.Length <= 8192);
    }

    [Theory]
    [InlineData(3, "[.H2:.I4]", """NUMBERVALUE(T([.M5]);".";",")""", true)]
    [InlineData(0, "[.H2:.I4]", """NUMBERVALUE(T([.M5]);".";",")""", true)]
    [InlineData(1, "[.H2:.I4]", """NUMBERVALUE(T([.M5]);".";",")""", true)]
    [InlineData(2, "[.H2:.I4]", """NUMBERVALUE(T([.M5]);".";",")""", true)]
    [InlineData(3, "[.H2:.I3]", """NUMBERVALUE(T([.M5]);".";",")""", false)]
    [InlineData(3, "[.H2:.I4]", """NUMBERVALUE([.M5];".";",")""", false)]
    [InlineData(3, "[.H2:.I4]", """NUMBERVALUE(T([.M5]);",";" ")""", true)]
    [InlineData(3, "[Sheet2.H2:.I4]", """NUMBERVALUE(T([.M5]);".";",")""", false)]
    [InlineData(1, "[.H2:.I4]", """NUMBERVALUE(T([.M5]);",";".")""", true)]
    [InlineData(2, "[.H2:.I4]", "NUMBERVALUE(T([.M5]);\",\";\"\u00a0\")", true)]
    public async Task CalcCountIfsKeepsLocalizedTextAfterThreeLocalThresholds(
        int exactIndex, string lastArea, string criterion, bool live)
    {
        List<string> arguments = ["""[.D2:.E4];">="&N([.M2])""", """[.F2:.G4];"<"&N([.M3])""",
            $"""{lastArea};">="&N([.M4])"""];
        arguments.Insert(exactIndex, $"[.B2:.C4];{criterion}");
        using var input = Input($"COUNTIFS({string.Join(';', arguments)})");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, diagnostic);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", diagnostic, StringComparison.Ordinal);
            return;
        }

        Assert.Contains("three live ordered criteria", diagnostic, StringComparison.Ordinal);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        var separators = criterion[(criterion.IndexOf(';') + 1)..].Replace(';', ',');
        var parsed = "B2:C4,_xlfn.NUMBERVALUE(T(M5)," + separators;
        List<string> native = [
            """D2:E4,">="&IF(IFERROR(ISREF(M2),FALSE()),N(M2),INDEX(0,2,1))""",
            """F2:G4,"<"&IF(IFERROR(ISREF(M3),FALSE()),N(M3),INDEX(0,2,1))""",
            """H2:I4,">="&N(M4)"""
        ];
        native.Insert(exactIndex, parsed);
        Assert.Contains($"COUNTIFS({string.Join(',', native)})", formula.Value, StringComparison.Ordinal);

        var third = formula.Value.IndexOf("IF(ISERROR(N(M4)),N(M4),", StringComparison.Ordinal);
        var parse = formula.Value.LastIndexOf(",T(M5),", StringComparison.Ordinal);
        var rightShape = formula.Value.IndexOf("ISREF(H2:I4)", StringComparison.Ordinal);
        var second = formula.Value.IndexOf("IF(ISERROR(N(M3)),N(M3),", StringComparison.Ordinal);
        var first = formula.Value.IndexOf("IF(ISERROR(N(M2)),N(M2),", StringComparison.Ordinal);
        Assert.True(third >= 0 && third < rightShape && third < parse && second < first);
        Assert.Equal(exactIndex == 3, parse < rightShape);
        Assert.Equal(exactIndex >= 2, parse < second);
        Assert.Equal(exactIndex >= 1, parse < first);
        Assert.InRange(formula.Value.Length, 1, 8192);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(3, false)]
    public async Task CalcCountIfsKeepsLocalizedTextAcrossForeignRectangles(int exactIndex, bool dotDecimal)
    {
        const string lower = """['First keys'.D2:.E4];">="&N(['Order limits'.H2])""";
        const string upper = """['Second keys'.D2:.E4];"<"&N(['Order limits'.H3])""";
        const string last = """['Third keys'.D2:.E4];">="&N(['Order limits'.H4])""";
        var parsed = dotDecimal
            ? """['Text keys'.B2:.C4];NUMBERVALUE(T(['Order limits'.B5]);".";",")"""
            : """['Text keys'.B2:.C4];NUMBERVALUE(T(['Order limits'.B6]);",";" ")""";
        List<string> arguments = [lower, upper, last];
        arguments.Insert(exactIndex, parsed);
        var fixture = SpreadsheetFormulaTests.Cell($"of:=COUNTIFS({string.Join(';', arguments)})", "float", "999");
        using var input = SpreadsheetFormulaTests.Input(fixture, "", "First keys", "Second keys", "Third keys", "Text keys", "Order limits");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("COUNTIFS(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("NUMBERVALUE(T(", formula.Value, StringComparison.Ordinal);
        string[] references = ["'First keys'!D2:E4", "'Second keys'!D2:E4", "'Third keys'!D2:E4", "'Text keys'!B2:C4",
            "'Order limits'!H2", "'Order limits'!H3", "'Order limits'!H4", dotDecimal ? "'Order limits'!B5" : "'Order limits'!B6"];
        var maximumLength = formula.Value.Length;
        foreach (var reference in references)
        {
            var first = formula.Value.IndexOf(reference, StringComparison.Ordinal);
            Assert.True(first >= 0);
            Assert.Equal(first, formula.Value.LastIndexOf(reference, StringComparison.Ordinal));
            maximumLength += 64 - reference.IndexOf('!');
        }
        Assert.InRange(maximumLength, 1, 8096);
    }

    [Theory]
    [InlineData(1, 0, ".")]
    [InlineData(1, 1, "\u00a0")]
    [InlineData(2, 0, "\u00a0")]
    [InlineData(2, 2, ".")]
    [InlineData(1, 0, "'")]
    [InlineData(1, 1, "\u2019")]
    [InlineData(2, 0, "\u2019")]
    [InlineData(2, 2, "'")]
    public async Task CalcShortLocalizedCountReservesSpaceForForeignSheetRenames(int thresholds, int exactIndex, string grouping)
    {
        List<string> arguments = ["""['First keys'.D2:.E4];">="&N(['Order limits'.H2])"""];
        List<string> references = ["'First keys'!D2:E4", "'Text keys'!B2:C4", "'Order limits'!H2", "'Order limits'!B5"];
        if (thresholds == 2)
        {
            arguments.Add("""['Second keys'.D2:.E4];"<"&N(['Order limits'.H3])""");
            references.Add("'Second keys'!D2:E4");
            references.Add("'Order limits'!H3");
        }
        var decimalPoint = grouping is "'" or "\u2019" ? "." : ",";
        arguments.Insert(exactIndex, $"""['Text keys'.B2:.C4];NUMBERVALUE(T(['Order limits'.B5]);"{decimalPoint}";"{grouping}")""");
        var cell = SpreadsheetFormulaTests.Cell($"of:=COUNTIFS({string.Join(';', arguments)})", "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "First keys", "Second keys", "Text keys", "Order limits");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("parsed localized text criterion", Assert.Single(sink.Diagnostics).Message);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("COUNTIFS(", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"""),"{decimalPoint}","{grouping}")""", formula.Value, StringComparison.Ordinal);
        var maximumLength = formula.Value.Length;
        foreach (var reference in references)
        {
            var first = formula.Value.IndexOf(reference, StringComparison.Ordinal);
            Assert.True(first >= 0);
            Assert.Equal(first, formula.Value.LastIndexOf(reference, StringComparison.Ordinal));
            maximumLength += 64 - reference.IndexOf('!');
        }
        Assert.InRange(maximumLength, 1, 8096);
    }

    [Theory]
    [InlineData(true, false, 1, 0, "COLUMNS", true)]
    [InlineData(false, false, 1, 1, "ROWS", true)]
    [InlineData(true, true, 1, 1, "COLUMNS", true)]
    [InlineData(false, true, 1, 0, "ROWS", true)]
    [InlineData(true, true, 2, 1, "COLUMNS", true)]
    [InlineData(false, true, 2, 2, "ROWS", true)]
    [InlineData(true, true, 3, 3, "COLUMNS", true)]
    [InlineData(false, false, 3, 0, "ROWS", true)]
    [InlineData(true, false, 1, 1, "COLUMNS", false)]
    [InlineData(false, true, 3, 2, "ROWS", false)]
    public async Task CalcLocalizedCountKeepsAlignedRowOrColumnCriteria(
        bool horizontal, bool qualified, int thresholds, int parsedIndex, string axis, bool aligned)
    {
        var key = horizontal ? "B2:.D2" : "B2:.B4";
        string[] ranges = horizontal ? ["B4:.D4", "B6:.D6", "B8:.D8"] : ["D2:.D4", "F2:.F4", "H2:.H4"];
        if (!aligned) { ranges[0] = horizontal ? "B4:.C4" : "D2:.D2"; }
        var arguments = ranges.Take(thresholds).Select((range, index) =>
            $"""{Reference(range, "Values")};">="&N({Reference($"M{index + 2}", "Inputs")})""").ToList();
        var grouping = qualified ? "\u202f" : ".";
        var parsed = Reference(key, "Values") + $""";NUMBERVALUE(T({Reference("M5", "Inputs")});",";"{grouping}")""";
        arguments.Insert(parsedIndex, parsed);
        var fixture = SpreadsheetFormulaTests.Cell($"of:=COUNTIFS({string.Join(';', arguments)})", "float", "999");
        using var input = SpreadsheetFormulaTests.Input(fixture, "", "Values", "Inputs");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var diagnostic = Assert.Single(lossy.Diagnostics).Message;
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, diagnostic);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!aligned)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", diagnostic, StringComparison.Ordinal);
            return;
        }

        Assert.Contains("parsed localized text criterion", diagnostic, StringComparison.Ordinal);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("COUNTIFS(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("NUMBERVALUE(T(", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"_xlfn.SEQUENCE({axis}(", formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain($"_xlfn.SEQUENCE({(horizontal ? "ROWS" : "COLUMNS")}(", formula.Value, StringComparison.Ordinal);
        if (qualified)
        {
            var valueReference = $"'Values'!{key.Replace(":.", ":", StringComparison.Ordinal)}";
            Assert.Contains(valueReference, formula.Value, StringComparison.Ordinal);
            Assert.Equal(formula.Value.IndexOf(valueReference, StringComparison.Ordinal),
                formula.Value.LastIndexOf(valueReference, StringComparison.Ordinal));
            Assert.Contains("'Inputs'!M5", formula.Value, StringComparison.Ordinal);
        }
        Assert.InRange(formula.Value.Length, 1, 8192);

        string Reference(string part, string owner) => $"[{(qualified ? $"'{owner}'." : ".")}{part}]";
    }

    [Theory]
    [InlineData("MINIFS", true, "C4", true)]
    [InlineData("MAXIFS", false, "C4", true)]
    [InlineData("MINIFS", true, "C5", false)]
    public async Task CalcLocalizedTextExtremaKeepSeparateValueArea(string function, bool parsedFirst, string end, bool editable)
    {
        const string parsed = """['Amount keys'.A2:.C4];NUMBERVALUE(T(['Inputs'.B2]);".";"'")""";
        const string ordered = """['Order keys'.A2:.C4];">="&N(['Inputs'.D2])""";
        var criteria = parsedFirst ? $"{parsed};{ordered}" : $"{ordered};{parsed}";
        var source = $"of:=COM.MICROSOFT.{function}(['Values'.A2:.{end}];{criteria})";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(source, "float", "-4"), "",
            "Values", "Amount keys", "Order keys", "Inputs");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("-4", cell.Element(S + "v")?.Value);
        if (!editable)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("identical row and column counts", Assert.Single(sink.Diagnostics).Message);
            return;
        }

        Assert.Contains($"XLSX {function} retains its parsed localized text criterion", Assert.Single(sink.Diagnostics).Message);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains($"_xlfn.{function}(", formula.Value);
        Assert.Contains("_xlfn.NUMBERVALUE(T(", formula.Value);
        Assert.Contains("_xlfn.MAP(", formula.Value);
        Assert.Contains("MATCH(1,--ISERROR(", formula.Value);
        const string valueReference = "'Values'!A2:C4";
        Assert.Contains(valueReference, formula.Value);
        Assert.Equal(formula.Value.IndexOf(valueReference, StringComparison.Ordinal),
            formula.Value.LastIndexOf(valueReference, StringComparison.Ordinal));
        Assert.InRange(formula.Value.Length, 1, 8192);
    }

    [Theory]
    [InlineData("MINIFS", 0, "C4", true)]
    [InlineData("MAXIFS", 1, "C4", true)]
    [InlineData("MINIFS", 2, "C4", true)]
    [InlineData("MAXIFS", 1, "C5", false)]
    public async Task CalcLocalizedTextExtremaKeepBothOrderedThresholds(string function, int parsedIndex, string upperEnd, bool editable)
    {
        const string parsed = """['Amount keys'.A2:.C4];NUMBERVALUE(T(['Inputs'.$B$2]);".";"'")""";
        const string lower = """['Lower keys'.A2:.C4];">="&N(['Inputs'.$D$2])""";
        var upper = $$"""['Upper keys'.A2:.{{upperEnd}}];"<"&N(['Inputs'.$E$2])""";
        var criteria = new List<string> { lower, upper };
        criteria.Insert(parsedIndex, parsed);
        var source = $"of:=COM.MICROSOFT.{function}(['Values'.A2:.C4];{string.Join(';', criteria)})";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(source, "float", "-4"), "",
            "Values", "Amount keys", "Lower keys", "Upper keys", "Inputs");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("-4", cell.Element(S + "v")?.Value);
        if (!editable)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("Criteria expressions require a literal", Assert.Single(sink.Diagnostics).Message);
            return;
        }

        Assert.Contains("its parsed localized text criterion and two live ordered criteria", Assert.Single(sink.Diagnostics).Message);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"_xlfn.{function}(", formula.Value);
        Assert.Contains("_xlfn.NUMBERVALUE(T(", formula.Value);
        Assert.Contains("MATCH(1,--ISERROR(", formula.Value);
        foreach (var reference in new[] { "'Values'!A2:C4", "'Lower keys'!A2:C4", "'Upper keys'!A2:C4", "'Inputs'!$D$2", "'Inputs'!$E$2" })
        {
            Assert.Contains(reference, formula.Value);
            Assert.Equal(formula.Value.IndexOf(reference, StringComparison.Ordinal),
                formula.Value.LastIndexOf(reference, StringComparison.Ordinal));
        }
        Assert.InRange(formula.Value.Length, 1, 8192);
    }

    [Theory]
    [InlineData("COUNTIFS", ".", " ", true)]
    [InlineData("SUMIFS", ",", " ", true)]
    [InlineData("AVERAGEIFS", ".", " ", true)]
    [InlineData("MINIFS", ",", " ", true)]
    [InlineData("MAXIFS", ".", " ", true)]
    [InlineData("SUMIFS", "٫", "'", false)]
    public Task CalcLocalizedCriteriaKeepExplicitSpaceGrouping(string function, string point, string grouping, bool editable)
        => AssertLocalizedCriteriaGrouping(function, point, grouping, editable);

    [Theory]
    [InlineData("COUNTIFS")]
    [InlineData("MINIFS")]
    [InlineData("MAXIFS")]
    [InlineData("SUMIFS")]
    [InlineData("AVERAGEIFS")]
    public Task CalcLocalizedCriteriaKeepDotDecimalAndArabicGrouping(string function)
        => AssertLocalizedCriteriaGrouping(function, ".", "٬", editable: true);

    [Theory]
    [InlineData("COUNTIFS")]
    [InlineData("MINIFS")]
    [InlineData("MAXIFS")]
    [InlineData("SUMIFS")]
    [InlineData("AVERAGEIFS")]
    public Task CalcLocalizedCriteriaKeepArabicDecimalAndOrdinarySpace(string function)
        => AssertLocalizedCriteriaGrouping(function, "٫", " ", editable: true);

    [Theory]
    [InlineData("MINIFS", 0, "local", true)]
    [InlineData("MAXIFS", 1, "local", true)]
    [InlineData("SUMIFS", 2, "local", true)]
    [InlineData("AVERAGEIFS", 3, "local", true)]
    [InlineData("SUMIFS", 0, "foreign", true)]
    [InlineData("AVERAGEIFS", 3, "foreign", true)]
    [InlineData("SUMIFS", 0, "foreign-unaligned", false)]
    [InlineData("SUMIFS", 0, "unaligned", false)]
    [InlineData("SUMIFS", 0, "other grouping", false)]
    [InlineData("SUMIFS", 0, "row", false)]
    public async Task CalcLocalizedValueCriteriaKeepThreeOrderedThresholds(
        string function, int keyPosition, string profile, bool editable)
    {
        var foreign = profile is "foreign" or "foreign-unaligned";
        var corner = profile == "row" ? "C2" : "C4";
        var qualityCorner = profile is "unaligned" or "foreign-unaligned" ? "B4" : corner;
        var group = profile == "other grouping" ? "٬" : " ";
        var name = function is "MINIFS" or "MAXIFS" ? $"COM.MICROSOFT.{function}" : function;
        var key = $$"""{{Area("Amount keys", corner)}};NUMBERVALUE(T({{Input("$B$2")}});"٫";"{{group}}")""";
        var criteria = new List<string>
        {
            $$"""{{Area("Lower keys", corner)}};">="&N({{Input("$D$2")}})""",
            $$"""{{Area("Upper keys", corner)}};"<"&N({{Input("$E$2")}})""",
            $$"""{{Area("Quality keys", qualityCorner)}};">="&N({{Input("$G$2")}})"""
        };
        criteria.Insert(keyPosition, key);
        var source = $"of:={name}({Area("Values", corner)};{string.Join(';', criteria)})";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(source, "float", "16"), "",
            "Values", "Amount keys", "Lower keys", "Upper keys", "Quality keys", "Inputs");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("16", cell.Element(S + "v")?.Value);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        if (!editable)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("Criteria expressions require a literal", diagnostic);
            return;
        }

        Assert.Contains("its parsed localized text criterion and three live ordered criteria", diagnostic);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"{function}(", formula.Value);
        if (foreign)
        {
            // Each editable sheet reference occurs once in the ownership LET.
            // Reserve for 31 apostrophe-containing characters and the XLSX resave.
            var renameGrowth = 0;
            foreach (var (sheet, references) in new (string Name, int References)[]
                { ("Values", 1), ("Amount keys", 1), ("Lower keys", 1), ("Upper keys", 1), ("Quality keys", 1), ("Inputs", 4) })
            {
                var bare = formula.Value.Split($"{sheet}!").Length - 1;
                var quoted = formula.Value.Split($"'{sheet}'!").Length - 1;
                Assert.Equal(references, bare + quoted);
                renameGrowth += bare * (64 - sheet.Length) + quoted * (62 - sheet.Length);
            }
            Assert.InRange(formula.Value.Length + renameGrowth + 96, 1, 8192);
        }
        else
        {
            Assert.Contains("""_xlfn.NUMBERVALUE(T($B$2),"٫"," ")""", formula.Value);
            foreach (var threshold in new[] { "$D$2", "$E$2", "$G$2" })
            {
                Assert.Contains($"N({threshold})", formula.Value);
            }
            Assert.InRange(formula.Value.Length + 96, 1, 8192);
        }

        string Area(string sheet, string end) => foreign ? $"['{sheet}'.A2:.{end}]" : $"[.A2:.{end}]";
        string Input(string address) => foreign ? $"['Inputs'.{address}]" : $"[.{address}]";
    }

    private static async Task AssertLocalizedCriteriaGrouping(string function, string point, string grouping, bool editable)
    {
        const string values = "['Values'.A2:.C4];";
        var offset = function == "COUNTIFS" ? "" : values;
        var name = function is "MINIFS" or "MAXIFS" ? $"COM.MICROSOFT.{function}" : function;
        var parsed = $$"""['Amount keys'.A2:.C4];NUMBERVALUE(T(['Inputs'.$B$2]);"{{point}}";"{{grouping}}")""";
        const string ordered = """['Lower keys'.A2:.C4];">="&N(['Inputs'.$D$2]);['Upper keys'.A2:.C4];"<"&N(['Inputs'.$E$2])""";
        var source = $"of:={name}({offset}{parsed};{ordered})";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(source, "float", "4"), "",
            "Values", "Amount keys", "Lower keys", "Upper keys", "Inputs");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("4", cell.Element(S + "v")?.Value);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        if (!editable)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("Criteria expressions require a literal", diagnostic);
            return;
        }

        Assert.Contains("its parsed localized text criterion and two live ordered criteria", diagnostic);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"{function}(", formula.Value);
        Assert.Contains("_xlfn.NUMBERVALUE(T(", formula.Value);
        Assert.Contains($$""","{{point}}","{{grouping}}")""", formula.Value);
        var renameGrowth = 0;
        string[] owners = ["'Amount keys'!A2:C4", "'Lower keys'!A2:C4", "'Upper keys'!A2:C4",
            "'Inputs'!$B$2", "'Inputs'!$D$2", "'Inputs'!$E$2"];
        if (function != "COUNTIFS") { owners = [.. owners, "'Values'!A2:C4"]; }
        foreach (var owner in owners)
        {
            Assert.Contains(owner, formula.Value);
            Assert.Equal(formula.Value.IndexOf(owner, StringComparison.Ordinal),
                formula.Value.LastIndexOf(owner, StringComparison.Ordinal));
            renameGrowth += 64 - owner.IndexOf('!');
        }
        Assert.InRange(formula.Value.Length + renameGrowth + 96, 1, 8192);
    }

    [Theory]
    [InlineData("COUNTIFS")]
    [InlineData("SUMIFS")]
    [InlineData("MINIFS")]
    public async Task CalcLocalizedCriteriaNormalizeArabicDecimalWithoutAcceptingArabicIndicDigits(string function)
    {
        const string values = "['Values'.A2:.C4];";
        var valueArea = function == "COUNTIFS" ? "" : values;
        var name = function == "MINIFS" ? "COM.MICROSOFT.MINIFS" : function;
        const string parsed = """['Amount keys'.A2:.C4];NUMBERVALUE(T(['Inputs'.$B$2]);"٫";"٬")""";
        const string ordered = """['Lower keys'.A2:.C4];">="&N(['Inputs'.$D$2]);['Upper keys'.A2:.C4];"<"&N(['Inputs'.$E$2])""";
        using var input = SpreadsheetFormulaTests.Input(
            SpreadsheetFormulaTests.Cell($"of:={name}({valueArea}{parsed};{ordered})", "float", "4"), "",
            "Values", "Amount keys", "Lower keys", "Upper keys", "Inputs");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("4", cell.Element(S + "v")?.Value);
        Assert.Contains("its parsed localized text criterion and two live ordered criteria", Assert.Single(sink.Diagnostics).Message);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"{function}(", formula.Value);
        Assert.Contains("""_xlfn.NUMBERVALUE(T(""", formula.Value);
        Assert.Contains(""","٫","٬")""", formula.Value);
        Assert.Contains("""\A([+-]?+[0-9]*+)٫""", formula.Value);
        Assert.Contains("""\A[+-]?(?:[0-9]+""", formula.Value);
        Assert.InRange(formula.Value.Length, 1, 8192);
    }

    [Theory]
    [InlineData("SUMIFS", 0, "C4", true, true)]
    [InlineData("AVERAGEIFS", 1, "C4", true, true)]
    [InlineData("AVERAGEIFS", 2, "C4", true, true)]
    [InlineData("SUMIFS", 0, "C4", false, true)]
    [InlineData("AVERAGEIFS", 1, "C4", false, true)]
    [InlineData("SUMIFS", 1, "C5", true, false)]
    public async Task CalcLocalizedTextNumericReductionsKeepOrderedThresholds(
        string function, int parsedIndex, string upperEnd, bool useUpper, bool editable)
    {
        const string values = "['Values'.A2:.C4]";
        const string parsed = """['Amount keys'.A2:.C4];NUMBERVALUE(T(['Inputs'.$B$2]);",";" ")""";
        const string lower = """['Lower keys'.A2:.C4];">="&N(['Inputs'.$D$2])""";
        var criteria = new List<string> { lower };
        if (useUpper) { criteria.Add($$"""['Upper keys'.A2:.{{upperEnd}}];"<"&N(['Inputs'.$E$2])"""); }
        criteria.Insert(parsedIndex, parsed);
        using var input = SpreadsheetFormulaTests.Input(
            SpreadsheetFormulaTests.Cell($"of:={function}({values};{string.Join(';', criteria)})", "float", "-4"), "",
            "Values", "Amount keys", "Lower keys", "Upper keys", "Inputs");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("-4", cell.Element(S + "v")?.Value);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        if (!editable)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("Criteria expressions require a literal", diagnostic);
            return;
        }

        Assert.Contains(useUpper ? "two live ordered criteria" : "one live ordered criterion", diagnostic);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"{function}(", formula.Value);
        Assert.Contains("_xlfn.NUMBERVALUE(T(", formula.Value);
        Assert.Contains("_xlfn.TOCOL(", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Contains("MATCH(1,--ISERROR(", formula.Value);
        string[] references = useUpper
            ? ["'Values'!A2:C4", "'Amount keys'!A2:C4", "'Lower keys'!A2:C4", "'Inputs'!$B$2",
                "'Inputs'!$D$2", "'Upper keys'!A2:C4", "'Inputs'!$E$2"]
            : ["'Values'!A2:C4", "'Amount keys'!A2:C4", "'Lower keys'!A2:C4", "'Inputs'!$B$2", "'Inputs'!$D$2"];
        var renameGrowth = 0;
        foreach (var reference in references)
        {
            Assert.Contains(reference, formula.Value);
            Assert.Equal(formula.Value.IndexOf(reference, StringComparison.Ordinal),
                formula.Value.LastIndexOf(reference, StringComparison.Ordinal));
            renameGrowth += 64 - reference.IndexOf('!');
        }
        Assert.InRange(formula.Value.Length + renameGrowth + 96, 1, 8192);
    }

    [Theory]
    [InlineData("""COUNTIFS([.A2:.C2];N([.H2]);[.A3:.C3];">="&N([.H3]))""", "COLUMNS")]
    [InlineData("""COUNTIFS([.A4:.C5];"<"&N([.H3]);[.A2:.C3];N([.H2]))""", "ROWS")]
    [InlineData("""COUNTIFS([.$A$10002:.$C$10003];N([.$H$10002]);[.$A$10004:.$C$10005];"<="&N([.$H$10003]))""", "ROWS")]
    [InlineData("""COUNTIFS([.A2:.B3];N([.H2]);[.A4:.C5];">="&N([.H3]))""", "")]
    [InlineData("""1+COUNTIFS([.A2:.C2];N([.H2]);[.A3:.C3];">="&N([.H3]))""", "")]
    public async Task CalcMixedNumericCountKeepsPairedMembershipAcrossAlignedAreas(string source, string dimension)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (dimension.Length == 0)
        {
            Assert.Null(cell.Element(S + "f"));
            return;
        }

        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("one live numeric equality and one live ordered criterion", Assert.Single(sink.Diagnostics).Message);
        Assert.Contains($"SUM(_xlfn.MAP(_xlfn.SEQUENCE({dimension}(", formula.Value);
        Assert.Contains("=COLUMNS(", formula.Value);
        Assert.Contains("=ROWS(", formula.Value);
        Assert.Contains("ISBLANK(INDEX(", formula.Value);
        Assert.True(formula.Value.Length <= 8192);
    }

    [Theory]
    [InlineData("""SUMIFS([.A2:.A9];[.B2:.B9];N([.H2]);[.C2:.C9];">="&N([.H3]))""", true)]
    [InlineData("""AVERAGEIFS([.A2:.A9];[.C2:.C9];">="&N([.H3]);[.B2:.B9];N([.H2]))""", true)]
    [InlineData("""SUMIFS([.A2:.A8];[.B2:.B9];N([.H2]);[.C2:.C9];">="&N([.H3]))""", false)]
    [InlineData("""AVERAGEIFS([.A2:.A9];[.C2:.C9];">="&N([.H3]);[.B2:.B9];"="&N([.H2]))""", false)]
    public async Task CalcMixedNumericReductionsRequireAlignedColumnsAndBareEquality(string source, bool live)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var message = Assert.Single(strict.Diagnostics).Message;
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (live)
        {
            Assert.Contains("one live numeric equality and one live ordered criterion", message);
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains("_xlpm.raw,N(H3)", formula.Value);
            Assert.Contains("_xlpm.match(IFERROR(B2:B9*1,0),N(H2))=0", formula.Value);
            Assert.Contains("_xlpm.match(IFERROR(C2:C9*1,0),_xlpm.threshold)>=0", formula.Value);
            Assert.Contains("IF(ROWS(A2:A9)=1,IF(ISERROR(_xlpm.val),1,#N/A)", formula.Value);
            Assert.Contains("_xlfn.REDUCE(", formula.Value);
            Assert.True(formula.Value.Length <= 8192);
        }
        else
        {
            Assert.Null(cell.Element(S + "f"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""COM.MICROSOFT.MINIFS([.A2:.A4];[.B2:.B4];N([.H2]);[.C2:.C4];">="&N([.H3]))""", "MINIFS", "column")]
    [InlineData("""COM.MICROSOFT.MAXIFS([.A2:.C2];[.A6:.C6];"<="&N([.H3]);[.A4:.C4];N([.H2]))""", "MAXIFS", "area")]
    [InlineData("""COM.MICROSOFT.MINIFS([.A2:.C3];[.A4:.C5];N([.H2]);[.A6:.C7];">"&N([.H3]))""", "MINIFS", "area")]
    [InlineData("""COM.MICROSOFT.MAXIFS([.A2:.C3];[.A6:.C7];"<"&N([.H3]);[.A4:.C5];N([.H2]))""", "MAXIFS", "area")]
    [InlineData("""COM.MICROSOFT.MINIFS([.A2:.B3];[.A4:.C5];N([.H2]);[.A6:.C7];">="&N([.H3]))""", "MINIFS", "cached")]
    [InlineData("""COM.MICROSOFT.MAXIFS([.A2];[.A3];N([.H2]);[.A4];">="&N([.H3]))""", "MAXIFS", "cached")]
    [InlineData("""1+COM.MICROSOFT.MINIFS([.A2:.A4];[.B2:.B4];N([.H2]);[.C2:.C4];">="&N([.H3]))""", "MINIFS", "cached")]
    public async Task CalcMixedNumericExtremaKeepBothCriteriaAndSelectedValueOrder(string source, string function, string shape)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (shape == "cached")
        {
            Assert.Null(cell.Element(S + "f"));
            return;
        }
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"_xlfn.{function}(", formula.Value);
        Assert.Contains("_xlpm.raw,N(H3)", formula.Value);
        Assert.Contains("MATCH(1,--ISERROR(_xlpm.val),0)", formula.Value);
        Assert.Contains("IF(ISERROR(_xlpm.val),_xlpm.val,", formula.Value);
        if (shape == "area")
        {
            Assert.Contains("_xlfn.MAP(_xlfn.SEQUENCE(_xlpm.size,1,0)", formula.Value);
            Assert.Contains("MOD(_xlpm.point,_xlpm.rows)+1,INT(_xlpm.point/_xlpm.rows)+1", formula.Value);
            Assert.Contains("<=1048576", formula.Value);
        }
        else { Assert.DoesNotContain("_xlfn.MAP(", formula.Value); }
    }

    [Theory]
    [InlineData("""SUMIFS([.A2:.C2];[.A4:.C4];N([.H2]);[.A6:.C6];">="&N([.H3]))""", true)]
    [InlineData("""AVERAGEIFS([.A2:.C3];[.A6:.C7];"<="&N([.H3]);[.A4:.C5];N([.H2]))""", true)]
    [InlineData("""AVERAGEIFS([.$A$10002:.$C$10003];[.$A$10006:.$C$10007];"<="&N([.$H$10003]);[.$A$10004:.$C$10005];N([.$H$10002]))""", true)]
    [InlineData("""AVERAGEIFS([.A2:.B3];[.A6:.C7];"<="&N([.H3]);[.A4:.C5];N([.H2]))""", false)]
    [InlineData("""1+SUMIFS([.A2:.C2];[.A4:.C4];N([.H2]);[.A6:.C6];">="&N([.H3]))""", false)]
    public async Task CalcMixedNumericValueAreasKeepCompensatedColumnOrder(string source, bool live)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (!live)
        {
            Assert.Null(cell.Element(S + "f"));
            return;
        }

        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("_xlpm.raw,N(", formula.Value);
        Assert.Contains("_xlfn.MAP(MOD(_xlpm.points,_xlpm.rows)+1,INT(_xlpm.points/_xlpm.rows)+1", formula.Value);
        Assert.Contains("_xlfn.LAMBDA(_xlpm.prow,_xlpm.pcol,", formula.Value);
        Assert.Contains("INDEX(_xlpm.val,_xlpm.ai+1,1)", formula.Value);
        Assert.Contains("IF(ROWS(_xlpm.val)=1,IF(ISERROR(_xlpm.val),1,#N/A),MATCH(1,--ISERROR(_xlpm.val),0))", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Contains("<=1048576", formula.Value);
        Assert.True(formula.Value.Length <= 8192);
    }

    [Theory]
    [InlineData("""COUNTIFS([.A2:.C2];">="&N([.H2]);[.A3:.C3];"<"&N([.H3]))""", "COLUMNS", null)]
    [InlineData("""COUNTIFS([.A2:.C3];">="&N([.H2]);[.A4:.C5];"<"&N([.H3]);[.A6:.C7];"<="&N([.H4]))""", "ROWS", "COLUMNS(A4:C5)=COLUMNS(A6:C7)")]
    [InlineData("""COUNTIFS([.A2:.C3];">="&N([.H2]);[.A4:.C5];"<"&N([.H3]);[.A6:.B7];"<="&N([.H4]))""", "", null)]
    [InlineData("""1+COUNTIFS([.A2:.C2];">="&N([.H2]);[.A3:.C3];"<"&N([.H3]))""", "", null)]
    public async Task CalcOrderedCountKeepsPairedMembershipAndLaterShapeChecks(string source, string dimension, string? laterSize)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (dimension.Length == 0)
        {
            Assert.Null(cell.Element(S + "f"));
            return;
        }

        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"SUM(_xlfn.MAP(_xlfn.SEQUENCE({dimension}(", formula.Value);
        Assert.Contains("=COLUMNS(", formula.Value);
        Assert.Contains("ISBLANK(INDEX(", formula.Value);
        if (laterSize is not null) { Assert.Contains(laterSize, formula.Value); }
        Assert.True(formula.Value.Length <= 8192);
    }

    [Theory]
    [InlineData("""SUMIFS([.A4:.H4];[.A2:.H2];">="&N([.F5]);[.A3:.H3];"<="&N([.F6]))""", null, null)]
    [InlineData("""AVERAGEIFS([.A2:.C3];[.A4:.C5];">="&N([.H2]);[.A6:.C7];"<"&N([.H3]);[.A8:.C9];"<="&N([.H4]))""", null, "COLUMNS(A6:C7)=COLUMNS(A8:C9)")]
    [InlineData("""SUMIFS([.A2:.B3];[.A4:.C5];">="&N([.H2]);[.A6:.C7];"<"&N([.H3]))""", "Multiple-criteria ranges must have identical row and column counts.", null)]
    [InlineData("""1+AVERAGEIFS([.A2:.C2];[.A3:.C3];">="&N([.H2]);[.A4:.C4];"<"&N([.H3]))""", "dynamic criteria are omitted", null)]
    public async Task CalcOrderedSumAndAverageKeepSeparateSelectedAreas(string source, string? omittedDiagnostic, string? laterSize)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (omittedDiagnostic is not null)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains(omittedDiagnostic, Assert.Single(sink.Diagnostics).Message);
            return;
        }

        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("_xlfn.MAP(", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Contains("MATCH(1,--ISERROR(_xlpm.val),0)", formula.Value);
        Assert.Contains("COLUMNS(A2:", formula.Value);
        if (laterSize is not null) { Assert.Contains(laterSize, formula.Value); }
        Assert.True(formula.Value.Length <= 8192);
    }

    [Theory]
    [InlineData("""AVERAGEIF(['Order keys'.D5:.F7];">="&N([.J2]);['Value''s'.G5])""",
        """AVERAGEIF('Order keys'!D5:F7,">="&N(J2),'Value''s'!G5)""", "'Value''s'!G5", "'Order keys'!D5:F7")]
    [InlineData("""SUMIF([.D5:.F7];"<"&N([.J2]);['Value''s'.G5:.H6])""",
        """SUMIF(D5:F7,"<"&N(J2),'Value''s'!G5:H6)""", "'Value''s'!G5:H6", "D5:F7")]
    [InlineData("""AVERAGEIF([.D5:.F7];">="&N([.J2]);[.XFC5])""",
        """AVERAGEIF(D5:F7,">="&N(J2),XFC5)""", "XFC5", "D5:F7")]
    [InlineData("""AVERAGEIF([.A2:.A9];">="&N([.F2]);[.B2:.B9])""",
        """AVERAGEIF(A2:A9,">="&N(F2),B2:B9)""", "B2:B9", "A2:A9")]
    [InlineData("""SUMIF([.A2:.C2];">="&N([.F2]);[.B4])""",
        """SUMIF(A2:C2,">="&N(F2),B4)""", "B4", "A2:C2")]
    [InlineData("""AVERAGEIF([.A2:.C1048576];">="&N([.J2]);[.G5])""", null, null, null)]
    [InlineData("""AVERAGEIF([.D5:.F7];">="&N(['Order keys'.J2]);['Value''s'.G5])""",
        """AVERAGEIF(D5:F7,">="&N('Order keys'!J2),'Value''s'!G5)""", "'Value''s'!G5", "D5:F7")]
    [InlineData("""SUMIF(['Order keys'.D5:.F7];"<"&N(['Threshold owner'.J2]);['Value''s'.G5:.H6])""",
        """SUMIF('Order keys'!D5:F7,"<"&N('Threshold owner'!J2),'Value''s'!G5:H6)""", "'Value''s'!G5:H6", "'Order keys'!D5:F7")]
    [InlineData("""AVERAGEIF(['Order keys'.D5:.F5];">="&N(['Threshold owner'.J2]);['Value''s'.XFC5])""",
        """AVERAGEIF('Order keys'!D5:F5,">="&N('Threshold owner'!J2),'Value''s'!XFC5)""", "'Value''s'!XFC5", "'Order keys'!D5:F5")]
    [InlineData("""AVERAGEIF(['Order keys'.D5];">="&N(['Threshold owner'.J2]);['Value''s'.G5])""", null, null, null)]
    [InlineData("""IFERROR(SUMIF(['Order keys'.D5:.F7];">="&N(['Threshold owner'.J2]);['Value''s'.G5]);42)""", null, null, null)]
    [InlineData("""SUMIF(['Order keys'.B5:.D7];"<"&N(['Order owner'.F2]);[.B11])""",
        """SUMIF('Order keys'!B5:D7,"<"&N('Order owner'!F2),B11)""", "B11", "'Order keys'!B5:D7")]
    public async Task CalcOrderedSingleCriterionProjectsExplicitValueWindow(string source, string? native, string? anchor, string? range)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Order keys", "Value's", "Threshold owner", "Order owner");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        if (native is null)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", diagnostic);
            return;
        }

        Assert.Contains("top-left value projection", diagnostic);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains(native, formula.Value);
        Assert.Contains($"OFFSET({anchor},0,0,MIN(ROWS({range}),1048576-ROW(INDEX({anchor},1,1))+1),", formula.Value);
        Assert.Contains($"MIN(COLUMNS({range}),16384-COLUMN(INDEX({anchor},1,1))+1))", formula.Value);
        Assert.Contains("MATCH(1,--ISERROR(_xlpm.val),0)", formula.Value);
        Assert.Contains("<=1048576", formula.Value);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""COM.MICROSOFT.MINIFS([.A2:.C2];[.A3:.C3];">="&N([.H2]);[.A4:.C4];"<"&N([.H3]))""", true, null)]
    [InlineData("""COM.MICROSOFT.MAXIFS([.A2:.C3];[.A4:.C5];">="&N([.H2]);[.A6:.C7];"<"&N([.H3]);[.A8:.C9];"<="&N([.H4]))""", true, "COLUMNS(A6:C7)=COLUMNS(A8:C9)")]
    [InlineData("""COM.MICROSOFT.MAXIFS([.A2:.B3];[.A4:.C5];">="&N([.H2]);[.A6:.C7];"<"&N([.H3]);[.A8:.C9];"<="&N([.H4]))""", false, null)]
    [InlineData("""1+COM.MICROSOFT.MINIFS([.A2:.C2];[.A3:.C3];">="&N([.H2]);[.A4:.C4];"<"&N([.H3]))""", false, null)]
    public async Task CalcOrderedExtremaKeepSelectedColumnOrderAcrossAlignedAreas(string source, bool live, string? laterSize)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (!live)
        {
            Assert.Null(cell.Element(S + "f"));
            return;
        }

        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("_xlfn.MAP(_xlfn.SEQUENCE(_xlpm.size,1,0)", formula.Value);
        Assert.Contains("MOD(_xlpm.point,_xlpm.rows)+1,INT(_xlpm.point/_xlpm.rows)+1", formula.Value);
        Assert.Contains("MATCH(1,--ISERROR(_xlpm.val),0)", formula.Value);
        Assert.Contains("<=1048576", formula.Value);
        if (laterSize is not null) { Assert.Contains(laterSize, formula.Value); }
        Assert.True(formula.Value.Length <= 8192);
    }

    [Theory]
    [InlineData("""COM.MICROSOFT.MINIFS(['Output values'.G5:.I7];['First keys'.D5:.F7];">="&N([.J2]);['Second keys'.B9:.D11];"<"&N([.J3]);['Third''s keys'.L3:.N5];">="&N([.J4]))""", true)]
    [InlineData("""COM.MICROSOFT.MAXIFS([.G5:.I7];[.D5:.F7];">="&N([.J2]);[.B9:.D11];"<"&N([.J3]);['Third''s keys'.L3:.N5];">="&N([.J4]))""", true)]
    [InlineData("""COM.MICROSOFT.MINIFS(['Output values'.G5:.I7];['First keys'.D5:.F7];">="&N([.J2]);['Second keys'.B9:.D11];"<"&N([.J3]);['Third''s keys'.L3:.M5];">="&N([.J4]))""", false)]
    public async Task CalcThreeOrderedExtremaKeepQualifiedAlignedAreasLive(string source, bool live)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "First keys", "Second keys", "Third's keys", "Output values");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        if (!live)
        {
            Assert.Null(result.Element(S + "f"));
            return;
        }

        Assert.Contains("retains three live ordered criteria", Assert.Single(sink.Diagnostics).Message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("=ROWS('Third''s keys'!L3:N5)", formula.Value);
        Assert.Contains("=COLUMNS('Third''s keys'!L3:N5)", formula.Value);
        Assert.Contains("MATCH(1,--ISERROR(_xlpm.val),0)", formula.Value);
        Assert.Contains("ISREF(J4)", formula.Value);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("""COUNTIFS(['First keys'.D5:.F7];">="&N([.J2]);['Second keys'.B9:.D11];"<"&N([.J3]);['Third''s keys'.L3:.N5];">="&N([.J4]))""",
        "COUNTIFS(", "J4", "_xlfn.MAP(")]
    [InlineData("""SUMIFS(['Output values'.G5:.I7];['First keys'.D5:.F7];">="&N([.J2]);['Second keys'.B9:.D11];"<"&N([.J3]);['Third''s keys'.L3:.N5];">="&N([.J4]))""",
        "SUMIFS(", "J4", "_xlfn.REDUCE(")]
    [InlineData("""AVERAGEIFS(['Output values'.G5:.I7];['First keys'.D5:.F7];">="&N([.J2]);['Second keys'.B9:.D11];"<"&N([.J3]);['Third''s keys'.L3:.N5];">="&N([.J4]))""",
        "AVERAGEIFS(", "J4", "_xlfn.REDUCE(")]
    [InlineData("""AVERAGEIFS(['Output values'.G5:.I7];['First keys'.D5:.F7];">="&N(['First keys'.J2]);['Second keys'.B9:.D11];"<"&N([.J3]);['Third''s keys'.L3:.N5];">="&N(['Third''s keys'.J4]))""",
        "AVERAGEIFS(", "'Third''s keys'!J4", "_xlfn.REDUCE(")]
    [InlineData("""SUMIFS([.G5:.I7];[.D5:.F7];">="&N(['First keys'.J2]);[.B9:.D11];"<"&N(['Second keys'.J3]);[.L3:.N5];">="&N(['Third''s keys'.J4]))""",
        "SUMIFS(", "'Second keys'!J3", "_xlfn.REDUCE(")]
    [InlineData("""SUMIFS([.G5:.I7];[.D5:.F7];">="&N(['First keys'.J2]);[.B9:.D11];"<"&N(['Second keys'.J3]);[.L3:.M5];">="&N(['Third''s keys'.J4]))""",
        null, null, null)]
    [InlineData("""COM.MICROSOFT.MINIFS(['Output values'.G5:.I7];['First keys'.D5:.F7];">="&N([.J2]);['Second keys'.B9:.D11];"<"&N(['Second keys'.J3]);['Third''s keys'.L3:.N5];">="&N([.J4]))""",
        "_xlfn.MINIFS(", "'Second keys'!J3", "MATCH(1,--ISERROR(")]
    [InlineData("""COM.MICROSOFT.MAXIFS(['Output values'.G5:.I7];['First keys'.D5:.F7];">="&N([.J2]);['Second keys'.B9:.D11];"<"&N([.J3]);['Third''s keys'.L3:.N5];">="&N(['Third''s keys'.J4]))""",
        "_xlfn.MAXIFS(", "'Third''s keys'!J4", "MATCH(1,--ISERROR(")]
    [InlineData("""COUNTIFS(['First keys'.D5:.F7];">="&N([.J2]);['Second keys'.B9:.D11];"<"&N([.J3]);['Third''s keys'.L3:.M5];">="&N(['Third''s keys'.J4]))""",
        null, null, null)]
    [InlineData("""COUNTIFS([.D5:.D5];">="&N([.J2]);[.B9:.B9];"<"&N([.J3]);[.L3:.L3];">="&N(['Third''s keys'.J4]))""",
        null, null, null)]
    public async Task CalcKeepsThreeOrderedCriteriaLiveAcrossAlignedWorkbookAreas(string source, string? native, string? threshold, string? reducer)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "First keys", "Second keys", "Third's keys", "Output values");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        if (native is null)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", Assert.Single(sink.Diagnostics).Message);
            return;
        }

        Assert.Contains("retains three live ordered criteria", Assert.Single(sink.Diagnostics).Message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains(native, formula.Value);
        Assert.Contains($"ISREF({threshold})", formula.Value);
        Assert.Contains($"N({threshold})", formula.Value);
        Assert.Contains(Assert.IsType<string>(reducer), formula.Value);
        if (reducer == "_xlfn.REDUCE(")
        {
            Assert.Contains("_xlfn.LAMBDA(", formula.Value);
            if (threshold?.Contains('!') == true)
            {
                Assert.DoesNotContain("_xlpm.zm", formula.Value);
                Assert.DoesNotContain("_xlpm.prow", formula.Value);
            }
            Assert.Contains("COLUMNS(", formula.Value);
        }
        else
        {
            Assert.Contains("=COLUMNS('Third''s keys'!L3:N5)", formula.Value);
        }
        Assert.True(formula.Value.Length <= 8096);
    }

    [Theory]
    [InlineData("COUNTIFS", "", false)]
    [InlineData("SUMIFS", "[.A2:.A9];", true)]
    public Task CalcKeepsThreeOrderedThresholdsLive(string name, string values, bool sum)
        => AssertThreeOrderedThresholdsLive(name, values, sum ? "_xlfn.REDUCE(" : "SUMPRODUCT(_xlpm.sel)", 9);

    [Theory]
    [InlineData("AVERAGEIFS", "/_xlpm.an")]
    [InlineData("COM.MICROSOFT.MINIFS", "MIN(IF(ISNUMBER(_xlpm.c.samples)")]
    [InlineData("COM.MICROSOFT.MAXIFS", "MAX(IF(ISNUMBER(_xlpm.c.samples)")]
    public Task CalcKeepsThreeOrderedAverageAndExtremaThresholdsLive(string name, string reducer)
        => AssertThreeOrderedThresholdsLive(name, "[.A2:.A9];", reducer, 9);

    [Theory]
    [InlineData("COUNTIFS", "", "SUMPRODUCT(_xlpm.sel)")]
    [InlineData("SUMIFS", "[.A2:.A2];", "_xlfn.REDUCE(")]
    [InlineData("AVERAGEIFS", "[.A2:.A2];", "/_xlpm.an")]
    [InlineData("COM.MICROSOFT.MINIFS", "[.A2:.A2];", "MIN(IF(ISNUMBER(_xlpm.c.samples)")]
    [InlineData("COM.MICROSOFT.MAXIFS", "[.A2:.A2];", "MAX(IF(ISNUMBER(_xlpm.c.samples)")]
    public Task CalcKeepsThreeOrderedExplicitSingletonRangesLive(string name, string values, string reducer)
        => AssertThreeOrderedThresholdsLive(name, values, reducer, 2);

    private static async Task AssertThreeOrderedThresholdsLive(string name, string values, string reducer, int lastRow)
    {
        using var input = Input($$"""{{name}}({{values}}[.B2:.B{{lastRow}}];">="&N([.H2]);[.C2:.C{{lastRow}}];"<="&N([.H3]);[.D2:.D{{lastRow}}];">"&N([.H4]))""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("retains three live ordered criteria", Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.True(formula.Value.Length <= (lastRow == 2 ? 8096 : 8192));
        Assert.Contains($"IF(ISERROR(N(H4)),N(H4),IF(ISREF(D2:D{lastRow})", formula.Value);
        Assert.Contains($"IF(ISERROR(N(H3)),N(H3),IF(ISREF(C2:C{lastRow}),IF(ROWS(C2:C{lastRow})=ROWS(D2:D{lastRow}),IF(IFERROR(ISREF(H2)", formula.Value);
        Assert.Equal(3, formula.Value.Split("_xlpm.matcher(", StringSplitOptions.None).Length - 1);
        Assert.Contains(reducer, formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""SUMIFS([.$CDA$6021:.$CDC$6023];[.$CDG$7042:.$CDI$7044];">="&N([.$CEZ$10101]);[.$CDM$8063:.$CDO$8065];"<"&N([.$CEZ$10102]);[.$CDS$9084:.$CDU$9086];">"&N([.$CEZ$10103]))""")]
    [InlineData("""AVERAGEIFS([.$CDA$6021:.$CDC$6023];[.$CDS$9084:.$CDU$9086];">"&N([.$CEZ$10103]);[.$CDG$7042:.$CDI$7044];">="&N([.$CEZ$10101]);[.$CDM$8063:.$CDO$8065];"<"&N([.$CEZ$10102]))""")]
    public async Task CalcKeepsThreeOrderedValueCriteriaForRectanglesAtLongFixedAddresses(string source)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("retains three live ordered criteria", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.True(formula.Value.Length <= 8096);
        Assert.Contains("_xlfn.MAP(MOD(", formula.Value);
        Assert.Contains("N($CEZ$10103)", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""SUMIFS([.$XFA$990000:.$XFA$999999];[.$XFB$990000:.$XFB$999999];">="&N([.$XFD$1048574]);[.$XFC$990000:.$XFC$999999];"<="&N([.$XFD$1048575]);[.$XFD$990000:.$XFD$999999];">"&N([.$XFD$1048576]))""")]
    [InlineData("""COUNTIFS([.B2:.B9];">="&N([.H2]);[.C2:.C9];"<="&N([.H3]);[.D2:.D9];">"&N([.H4]);[.E2:.E9];"<"&N([.H5]))""")]
    [InlineData("""AVERAGEIFS([.$XFA$990000:.$XFA$999999];[.$XFB$990000:.$XFB$999999];">="&N([.$XFD$1048574]);[.$XFC$990000:.$XFC$999999];"<="&N([.$XFD$1048575]);[.$XFD$990000:.$XFD$999999];">"&N([.$XFD$1048576]))""")]
    [InlineData("""AVERAGEIFS([.$XEE$900000:.$XEG$900002];[.$XEI$901000:.$XEK$901002];">="&N([.$XFD$1048574]);[.$XEM$902000:.$XEO$902002];"<="&N([.$XFD$1048575]);[.$XEQ$903000:.$XES$903002];">"&N([.$XFD$1048576]))""")]
    [InlineData("""AVERAGEIFS([.A1000:.A1000];[.B1000:.B1000];">="&N([.H1000]);[.C1000:.C1000];"<="&N([.H1001]);[.D1000:.D1000];">"&N([.H1002]))""")]
    [InlineData("""COUNTIFS([.B2];">="&N([.H2]);[.C2:.C2];"<="&N([.H3]);[.D2:.D2];">"&N([.H4]))""")]
    public async Task CalcKeepsUnqualifiedOrderedThresholdCountsAndLengthsCached(string formula)
    {
        using var input = Input(formula);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("dynamic criteria are omitted", Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcAverageIfsAtThePreviousFormulaLimitKeepsBothThresholdsLive()
    {
        const string source = """AVERAGEIFS([.C99:.C106];[.A2:.A9];">="&N([.F1048569]);[.B2:.B9];"<="&N([.$XFA$1048569]))""";
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("retains both live criteria", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var retained = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)retained.Attribute("t"));
        Assert.Equal(8093, retained.Value.Length);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcSumIfsAtThePreviousFormulaLimitKeepsBothThresholdsLive()
    {
        const string source = """SUMIFS([.C999999:.C1000006];[.A2:.A9];">="&N([.F1048569]);[.B9999:.B10006];"<="&N([.$XFA$1048569]))""";
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("retains both live criteria", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var retained = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)retained.Attribute("t"));
        Assert.Equal(8184, retained.Value.Length);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcAverageIfsAtTheMixedCriterionFormulaLimitKeepsSelectedErrorsLive()
    {
        const string source = """AVERAGEIFS([.$XFB$999999:.$XFB$1000006];[.XFA999999:.XFA1000006];">="&N([.$XFA$1048569]);[.$XFC$1048569:.$XFC$1048576];1)""";
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("retains the live criteria", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var retained = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)retained.Attribute("t"));
        Assert.Equal(8183, retained.Value.Length);
        Assert.Contains("IF(ROWS($XFB$999999:$XFB$1000006)=1,IF(ISERROR(_xlpm.c.0.sv),1,#N/A)", retained.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];N([.J2]);['Right''s keys'.D5:.F7];N([.J3]))", true)]
    [InlineData("COUNTIFS([.D5:.F7];N([.J2]);['Right''s keys'.D5:.F7];N([.J3]))", true)]
    [InlineData("COUNTIFS(['Left keys'.D5:.F7];N([.J2]);['Left keys'.D5:'Right''s keys'.F7];N([.J3]))", false)]
    public async Task CalcCountIfsKeepsTwoNumericCriteriaOnAlignedWorksheetAreas(string source, bool live)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Left keys", "Right's keys");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        var message = Assert.Single(sink.Diagnostics).Message;
        if (!live)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", message);
            return;
        }

        Assert.Contains("retains two live numeric equality criteria", message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("=COLUMNS('Right''s keys'!D5:F7)", formula.Value);
        Assert.Contains("IF(ISBLANK(INDEX('Right''s keys'!D5:F7,_xlpm.numeric.row,_xlpm.numeric.column)),0,", formula.Value);
        Assert.Contains("IF(ISERROR(N(J3)),N(J3),", formula.Value);
    }

    [Theory]
    [InlineData("""SUMIFS(['Amounts & units'.G5:.I7];['Left keys'.D5:.F7];">="&N([.J2]);['Right''s keys'.B9:.D11];"<"&N([.J3]))""",
        """SUMIFS('Amounts & units'!G5:I7,'Left keys'!D5:F7,">="&N(J2),'Right''s keys'!B9:D11,"<"&N(J3))""")]
    [InlineData("""AVERAGEIFS([.G5:.I7];['Right''s keys'.B9:.D11];"<"&N([.J3]);['Left keys'.D5:.F7];">="&N([.J2]))""",
        """AVERAGEIFS(G5:I7,'Right''s keys'!B9:D11,"<"&N(J3),'Left keys'!D5:F7,">="&N(J2))""")]
    [InlineData("""SUMIFS(['Amounts & units'.G5:.I7];['Left keys'.D5:.F7];">="&N([.J2]);['Left keys'.B9:'Right''s keys'.D11];"<"&N([.J3]))""", null)]
    [InlineData("""COM.MICROSOFT.MINIFS(['Amounts & units'.G5:.I7];['Left keys'.D5:.F7];">="&N([.J2]);['Right''s keys'.B9:.D11];"<"&N([.J3]))""",
        """_xlfn.MINIFS('Amounts & units'!G5:I7,'Left keys'!D5:F7,">="&N(J2),'Right''s keys'!B9:D11,"<"&N(J3))""")]
    [InlineData("""COM.MICROSOFT.MAXIFS([.G5:.I5];['Right''s keys'.B9:.D9];"<"&N([.J3]);['Left keys'.D5:.F5];">="&N([.J2]))""",
        """_xlfn.MAXIFS(G5:I5,'Right''s keys'!B9:D9,"<"&N(J3),'Left keys'!D5:F5,">="&N(J2))""")]
    [InlineData("""COM.MICROSOFT.MINIFS(['Amounts & units'.G5:.I7];['Left keys'.D5:.F7];">="&N(['Left keys'.J2]);['Right''s keys'.B9:.D11];"<"&N([.J3]))""",
        """_xlfn.MINIFS('Amounts & units'!G5:I7,'Left keys'!D5:F7,">="&N('Left keys'!J2),'Right''s keys'!B9:D11,"<"&N(J3))""")]
    [InlineData("""SUMIFS(['Amounts & units'.G5:.I7];['Left keys'.D5:.F7];">="&N(['Left keys'.H2]);['Right''s keys'.B9:.D11];"<"&N([.J3]))""",
        """SUMIFS('Amounts & units'!G5:I7,'Left keys'!D5:F7,">="&N('Left keys'!H2),'Right''s keys'!B9:D11,"<"&N(J3))""")]
    [InlineData("""AVERAGEIFS([.G5:.I7];['Right''s keys'.B9:.D11];"<"&N([.J3]);['Left keys'.D5:.F7];">="&N(['Left keys'.H2]))""",
        """AVERAGEIFS(G5:I7,'Right''s keys'!B9:D11,"<"&N(J3),'Left keys'!D5:F7,">="&N('Left keys'!H2))""")]
    [InlineData("""COM.MICROSOFT.MAXIFS([.G5:.I5];['Right''s keys'.B9:.D9];"<"&N(['Right''s keys'.I2]);['Left keys'.D5:.F5];">="&N(['Left keys'.H2]))""",
        """_xlfn.MAXIFS(G5:I5,'Right''s keys'!B9:D9,"<"&N('Right''s keys'!I2),'Left keys'!D5:F5,">="&N('Left keys'!H2))""")]
    [InlineData("""AVERAGEIFS(['Amounts & units'.G5:.I5];['Right''s keys'.B9:.D9];"<"&N(['Right''s keys'.I2]);['Left keys'.D5:.F5];">="&N(['Left keys'.H2]))""",
        """AVERAGEIFS('Amounts & units'!G5:I5,'Right''s keys'!B9:D9,"<"&N('Right''s keys'!I2),'Left keys'!D5:F5,">="&N('Left keys'!H2))""")]
    [InlineData("""SUMIFS(['Amounts & units'.G5:.I7];['Left keys'.D5:.F7];">="&N(['Left keys'.H2]);['Right''s keys'.B9:.C11];"<"&N([.J3]))""", null)]
    [InlineData("""SUMIFS(['Amounts & units'.G5:.G5];['Left keys'.D5:.D5];">="&N(['Left keys'.H2]);['Right''s keys'.B9:.B9];"<"&N([.J3]))""", null)]
    public async Task CalcPairedOrderedValueReductionsKeepAlignedRangesOnDifferentSheets(string source, string? native)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Left keys", "Right's keys", "Amounts & units");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        var message = Assert.Single(sink.Diagnostics).Message;
        if (native is null)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", message);
            return;
        }

        Assert.Contains("retains both live criteria", message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains(native, formula.Value);
        var right = native.Contains("'Right''s keys'!B9:D9", StringComparison.Ordinal) ? "B9:D9" : "B9:D11";
        Assert.Contains($"ISREF('Right''s keys'!{right})", formula.Value);
        Assert.Contains($"COLUMNS('Right''s keys'!{right})", formula.Value);
        if (native.StartsWith("_xlfn.", StringComparison.Ordinal))
        {
            Assert.Contains("MATCH(1,--ISERROR(_xlpm.val),0)", formula.Value);
            Assert.Contains("MOD(_xlpm.point,_xlpm.rows)+1,INT(_xlpm.point/_xlpm.rows)+1", formula.Value);
            Assert.True(formula.Value.Length <= 8096);
        }
        else
        {
            Assert.Contains("_xlfn.REDUCE(", formula.Value);
            if (native.Contains("&N('", StringComparison.Ordinal))
            {
                Assert.Contains("_xlpm.zm,_xlfn.LAMBDA(", formula.Value);
                Assert.True(formula.Value.Length <= 8096);
            }
        }
    }

    [Theory]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];N([.J2]);['Right''s keys'.B9:.D11];">"&N([.J3]))""", true)]
    [InlineData("""COUNTIFS(['Right''s keys'.B9:.D11];">"&N([.J3]);['Left keys'.D5:.F7];N([.J2]))""", true)]
    [InlineData("""COUNTIFS(['Left keys'.D5:.F7];N([.J2]);['Left keys'.B9:'Right''s keys'.D11];">"&N([.J3]))""", false)]
    public async Task CalcCountIfsKeepsMixedNumericCriteriaOnAlignedWorksheetAreas(string source, bool live)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Left keys", "Right's keys");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        var message = Assert.Single(sink.Diagnostics).Message;
        if (!live)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", message);
            return;
        }

        Assert.Contains("retains one live numeric equality and one live ordered criterion", message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("COLUMNS('Right''s keys'!B9:D11)", formula.Value);
        Assert.Contains("ISBLANK(INDEX('Left keys'!D5:F7,", formula.Value);
        Assert.Contains("ISBLANK(INDEX('Right''s keys'!B9:D11,", formula.Value);
        Assert.Contains("_xlpm.threshold", formula.Value);
    }

    [Theory]
    [InlineData("""SUMIFS(['Amounts & units'.G5:.I7];['Left keys'.D5:.F7];N([.J2]);['Right''s keys'.B9:.D11];"<"&N([.J3]))""",
        """SUMIFS('Amounts & units'!G5:I7,'Left keys'!D5:F7,N(J2),'Right''s keys'!B9:D11,"<"&N(J3))""")]
    [InlineData("""AVERAGEIFS(['Amounts & units'.A25:.A27];['Right''s keys'.A5:.A7];"<"&N([.J3]);['Left keys'.A25:.A27];N([.J2]))""",
        """AVERAGEIFS('Amounts & units'!A25:A27,'Right''s keys'!A5:A7,"<"&N(J3),'Left keys'!A25:A27,N(J2))""")]
    [InlineData("""SUMIFS(['Amounts & units'.B20:.D20];['Left keys'.B22:.D22];N([.J2]);['Right''s keys'.B24:.D24];"<"&N([.J3]))""",
        """SUMIFS('Amounts & units'!B20:D20,'Left keys'!B22:D22,N(J2),'Right''s keys'!B24:D24,"<"&N(J3))""")]
    [InlineData("""SUMIFS(['Amounts & units'.G5:.I7];['Left keys'.D5:.F7];N([.J2]);['Left keys'.B9:'Right''s keys'.D11];"<"&N([.J3]))""", null)]
    public async Task CalcMixedValueReductionsKeepAlignedRangesOnDifferentSheets(string source, string? native)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Left keys", "Right's keys", "Amounts & units");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        var message = Assert.Single(sink.Diagnostics).Message;
        if (native is null)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", message);
            return;
        }

        Assert.Contains("retains one live numeric equality and one live ordered criterion", message);
        var formula = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains(native, formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Contains("<=1048576", formula.Value);
        Assert.True(formula.Value.Length <= 8096);
    }

    [Fact]
    public async Task CalcCountIfKeepsANumericCellCriterionLive()
    {
        using var input = Input("COUNTIF([.A2:.A3];N([.F2]))");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var expression = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)expression.Attribute("t"));
        Assert.Contains("IF(ISERROR(N(F2)),N(F2),IF(IFERROR(ISREF(A2:A3),FALSE()),COUNTIF(A2:A3,N(F2))", expression.Value);
        Assert.Contains("SUM(_xlfn.MAP(_xlfn.SEQUENCE(ROWS(A2:A3)),_xlfn.LAMBDA(", expression.Value);
        Assert.Contains("IF(ISBLANK(INDEX(A2:A3,_xlpm.numeric.row,1)),0,", expression.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("[.B12:.D12]", "B12:D12", "1,_xlpm.numeric.row", false)]
    [InlineData("[.B14:.D16]", "B14:D16", "_xlpm.numeric.row,_xlpm.numeric.column", true)]
    public async Task CalcCountIfKeepsANumericCellCriterionLiveAcrossColumns(string range, string cells, string indices,
        bool rectangle)
    {
        using var input = Input($"COUNTIF({range};N([.H2]))");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"COUNTIF({cells},N(H2))", formula.Value);
        Assert.Contains($"SUM(_xlfn.MAP(_xlfn.SEQUENCE(COLUMNS({cells}))", formula.Value);
        Assert.Contains($"IF(ISBLANK(INDEX({cells},{indices})),0,", formula.Value);
        Assert.Equal(rectangle, formula.Value.Contains($"SUM(_xlfn.MAP(_xlfn.SEQUENCE(ROWS({cells}))", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("COUNTIF(['Input''s meters'.D6:.F8];N([.H2]))", true)]
    [InlineData("COUNTIF(['Input''s meters'.D6:.F8];N([Other.H2]))", true)]
    [InlineData("COUNTIF(['Input''s meters'.D6:Other.F8];N([.H2]))", false)]
    public async Task CalcCountIfKeepsAQualifiedRangeOnOneWorksheet(string formula, bool live)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "", "Input's meters", "Other");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        var handling = live ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
        await SpreadsheetConverter.ConvertAsync(input, output, new(handling), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var result = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", result.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (!live)
        {
            Assert.Null(result.Element(S + "f"));
            Assert.Single(sink.Diagnostics);
            return;
        }

        Assert.Empty(sink.Diagnostics);
        var expression = Assert.IsType<XElement>(result.Element(S + "f"));
        Assert.Equal("array", (string?)expression.Attribute("t"));
        var threshold = formula.Contains("Other.H2", StringComparison.Ordinal) ? "'Other'!H2" : "H2";
        Assert.Contains($"IF(ISERROR(N({threshold})),N({threshold}),IF(IFERROR(ISREF('Input''s meters'!D6:F8)", expression.Value);
        Assert.Contains("ISBLANK(INDEX('Input''s meters'!D6:F8,_xlpm.numeric.row,_xlpm.numeric.column))", expression.Value);
    }

    [Theory]
    [InlineData("[.A2:.A3]", "A2:A3", "ROWS(A2:A3)", "_xlpm.numeric.row,1")]
    [InlineData("[.A2:.B2]", "A2:B2", "COLUMNS(A2:B2)", "1,_xlpm.numeric.row")]
    [InlineData("[.A2:.B3]", "A2:B3", "COLUMNS(A2:B3)", "_xlpm.numeric.row,_xlpm.numeric.column")]
    [InlineData("[.A2]", "A2", "", "")]
    public async Task CalcCountIfCertifiesConcatenatedEqualityInLocalAreas(
        string range, string cells, string dimension, string indices)
    {
        using var input = Input($$"""COUNTIF({{range}};"="&N([.F2]))""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(193, refused.Length);
        var message = Assert.Single(sink.Diagnostics).Message;
        var live = dimension.Length != 0;
        Assert.Contains(live ? "Other live thresholds return #N/A" : "dynamic criteria are omitted", message);

        input.Position = 0;
        using var output = new MemoryStream();
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        if (live)
        {
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains("SIGN(STANDARDIZE(_xlpm.cert.mag,POWER(2,53),1))<0", formula.Value);
            Assert.Contains("_xlpm.cert.i.floor*_xlpm.cert.scale", formula.Value);
            Assert.Contains("(_xlpm.cert.units/100)*_xlpm.cert.scale", formula.Value);
            Assert.Contains("IF(_xlpm.cert.kind=0,NA(),IF(", formula.Value);
            Assert.Contains("EXACT(_xlpm.numeric.value,_xlpm.cert.text)", formula.Value);
            Assert.Contains($"SUM(_xlfn.MAP(_xlfn.SEQUENCE({dimension})", formula.Value);
            Assert.Contains($"IF(ISBLANK(INDEX({cells},{indices})),0,", formula.Value);
        }
        else { Assert.Null(cell.Element(S + "f")); }
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("SUMIFS")]
    [InlineData("AVERAGEIFS")]
    public async Task CalcKeepsOneOrderedCriterionWithSeparateValueCellsLive(string name)
    {
        using var input = Input($$"""{{name}}([.B2:.B9];[.A2:.A9];">="&N([.F2]))""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("retains the live criterion", Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("IF(ISERROR(N(F2)),N(F2),IF(IFERROR(AND(ISREF(B2:B9),ISREF(A2:A9))", formula.Value);
        Assert.Contains($$"""{{name}}(B2:B9,A2:A9,">="&N(F2))""", formula.Value);
        Assert.Contains("IF(ROWS(B2:B9)=ROWS(A2:A9)", formula.Value);
        Assert.Contains("IF(ROWS(B2:B9)=1,IF(ISERROR(_xlpm.c.0.sv),1,#N/A),MATCH(1,--ISERROR(_xlpm.c.0.sv),0))", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("MINIFS", "MIN")]
    [InlineData("MAXIFS", "MAX")]
    public async Task CalcKeepsOneOrderedCriterionWithSeparateExtremumCellsLive(string name, string extremum)
    {
        using var input = Input($$"""COM.MICROSOFT.{{name}}([.B2:.B9];[.A2:.A9];">="&N([.F2]))""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains($"XLSX {name} formula retains #REF!", Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($$"""_xlfn.{{name}}(B2:B9,A2:A9,">="&N(F2))""", formula.Value);
        Assert.Contains("IF(ISERROR(N(F2)),N(F2),IF(IFERROR(AND(ISREF(B2:B9),ISREF(A2:A9))", formula.Value);
        Assert.Contains("IF(ROWS(B2:B9)=1,IF(ISERROR(_xlpm.c.0.samples),_xlpm.c.0.samples", formula.Value);
        Assert.Contains($"IF(ISNA(_xlpm.firsterr),{extremum}(", formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcSumIfKeepsItsImplicitLocalValueRangeLive()
    {
        const string expression = """SUMIF([.A2:.A9];">="&N([.F2]))""";
        const string message = "The XLSX SUMIF formula retains #REF! for a deleted criteria range. Calc can reopen the ODS with Err:504 for that range. Lossy conversion retains the live criteria.";
        using var input = Input(expression);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("IF(ISERROR(N(F2)),N(F2),IF(IFERROR(ISREF(A2:A9),FALSE())", formula.Value);
        Assert.Contains("""SUMIF(A2:A9,">="&N(F2))""", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""AVERAGEIF([.A2:.A9];">="&N([.F2]))""", true)]
    [InlineData("""1+AVERAGEIF([.A2:.A9];">="&N([.F2]))""", false)]
    public async Task OrderedAverageIfKeepsOnlyTheImplicitValueAreaEditable(string source, bool editable)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains(editable ? "AVERAGEIF formula retains #REF!" : "dynamic criteria are omitted", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        if (!editable)
        {
            Assert.Null(cell.Element(S + "f"));
            return;
        }

        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("""AVERAGEIF(A2:A9,">="&N(F2))""", formula.Value);
        Assert.Contains("""IF(ISBLANK(A2:A9),"",A2:A9),"")""", formula.Value);
        Assert.Contains("_xlfn.REDUCE(", formula.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""COUNTIF([.A2:.C3];">="&N([.F2]))""", "SUMPRODUCT(", null)]
    [InlineData("""SUMIF([.A2:.C2];">="&N([.F2]))""", "_xlfn.REDUCE(", "MAP(")]
    [InlineData("""AVERAGEIF([.A2:.C3];">="&N([.F2]))""", "_xlfn.REDUCE(", "MAP(")]
    [InlineData("""COUNTIF([.A2:.C1048576];">="&N([.F2]))""", null, null)]
    public async Task CalcOrderedSingleCriteriaRetainsAlignedLocalAreas(string source, string? reducer, string? flatten)
    {
        using var input = Input(source);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
        if (reducer is null)
        {
            Assert.Null(cell.Element(S + "f"));
            Assert.Contains("dynamic criteria are omitted", Assert.Single(sink.Diagnostics).Message);
            return;
        }

        Assert.Contains("formula retains #REF!", Assert.Single(sink.Diagnostics).Message);
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("IF(ISERROR(N(F2)),N(F2),", formula.Value);
        Assert.Contains(reducer, formula.Value);
        Assert.Contains("ROWS(", formula.Value);
        Assert.Contains("COLUMNS(", formula.Value);
        if (flatten is not null) { Assert.Contains(flatten, formula.Value); }
        Assert.True(formula.Value.Length <= 8192);
    }

    [Fact]
    public async Task OrderedAverageIfsBeyondTheFormulaLimitKeepsTheSavedCache()
    {
        const string expression = """AVERAGEIFS([.$XFB$1048569:.$XFB$1048576];[.$XFA$1048569:.$XFA$1048576];">="&N([.$XFD$1048576]);[.$XFC$1048569:.$XFC$1048576];1)""";
        using var input = Input(expression);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        using var refused = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, refused,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("dynamic criteria are omitted", Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(Assert.Single(strict.Diagnostics).Message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("COUNTIF()")]
    [InlineData("COUNTIF([.A1])")]
    [InlineData("COUNTIF([.A1];1;[.B1])")]
    [InlineData("COUNTIF(;1)")]
    [InlineData("COUNTIF([.A1];)")]
    [InlineData("SUMIF([.A1];1;)")]
    [InlineData("COUNTIFS()")]
    [InlineData("COUNTIFS([.A1])")]
    [InlineData("COUNTIFS([.A1];1;[.B1])")]
    [InlineData("COUNTIFS([.A1];1;;1)")]
    [InlineData("COUNTIFS([.A1];1;[.B1];)")]
    [InlineData("SUMIFS()")]
    [InlineData("SUMIFS([.A1];[.B1])")]
    [InlineData("SUMIFS([.A1];[.B1];1;[.C1])")]
    [InlineData("SUMIFS(;[.B1];1)")]
    [InlineData("SUMIFS([.A1];[.B1];)")]
    [InlineData("AVERAGEIF()")]
    [InlineData("AVERAGEIF([.A1])")]
    [InlineData("AVERAGEIF([.A1];1;[.B1];[.C1])")]
    [InlineData("AVERAGEIF([.A1];1;)")]
    [InlineData("AVERAGEIFS()")]
    [InlineData("AVERAGEIFS([.A1];[.B1])")]
    [InlineData("AVERAGEIFS([.A1];[.B1];1;[.C1])")]
    [InlineData("AVERAGEIFS(;[.B1];1)")]
    [InlineData("AVERAGEIFS([.A1];[.B1];)")]
    [InlineData("COM.MICROSOFT.MINIFS([.A1];[.B1];1;[.C1])")]
    public async Task MissingOrExtraArgumentsAreInvalidInBothPolicies(string source)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        { await AssertFailure(source, policy, ConversionFailure.InvalidInput); }
    }

    [Theory]
    [InlineData("COUNTIF([.A1:.A3];[.B1])")]
    [InlineData("COUNTIF([.A1:.A3];\"a.*\")")]
    [InlineData("COUNTIF([.A1:.A3];\"\\d\")")]
    [InlineData("COUNTIF([.A1:.A3];\">apple\")")]
    [InlineData("COUNTIF([.A1:.A3];\"1/2/2020\")")]
    [InlineData("COUNTIF([.A1:.A3];\"TRUE\")")]
    [InlineData("COUNTIF([.A1:.A3];\"#N/A\")")]
    [InlineData("COUNTIF([.A1:.A3];\">\")")]
    [InlineData("COUNTIF([.A1]~[.A3];1)")]
    [InlineData("COUNTIF(Amounts;1)")]
    [InlineData("COUNTIF([$First.$A$1:$Last.$A$3];1)")]
    [InlineData("COUNTIFS([.A1:.A3];1;[.B1:.B3];[.C1])")]
    [InlineData("SUMIFS([.C1:.C3];[.A1:.A3];1;[.B1:.B3];\"a.*\")")]
    [InlineData("COUNTIFS([.A1:.A3];1;[.B1:.B2];1)")]
    [InlineData("COUNTIFS([.A1:.A3];1;[.B1:.D1];1)")]
    [InlineData("SUMIFS([.C1];[.A1:.A3];1)")]
    [InlineData("SUMIFS([.C1:.C3];[.A1:.A2];1)")]
    [InlineData("COUNTIFS([.A1:.A3];1;[.B1]~[.B3];1)")]
    [InlineData("COUNTIFS(Amounts;1)")]
    [InlineData("COUNTIFS([.A1:.A3];1;Amounts;1)")]
    [InlineData("SUMIFS(Amounts;[.A1:.A3];1)")]
    [InlineData("COUNTIFS([$First.$A$1:$Last.$A$3];1)")]
    [InlineData("AVERAGEIF([.A1:.A3];[.B1])")]
    [InlineData("AVERAGEIF([.A1:.A3];\"a.*\")")]
    [InlineData("AVERAGEIF([.A1:.A3];1;[.B1]~[.B3])")]
    [InlineData("AVERAGEIF(Amounts;1)")]
    [InlineData("AVERAGEIFS([.C1:.C3];[.A1:.A3];1;[.B1:.B3];[.C1])")]
    [InlineData("AVERAGEIFS([.C1];[.A1:.A3];1)")]
    [InlineData("AVERAGEIFS([.C1:.C3];[.A1:.C1];1)")]
    [InlineData("AVERAGEIFS(Amounts;[.A1:.A3];1)")]
    [InlineData("AVERAGEIFS([.C1:.C3];[$First.$A$1:$Last.$A$3];1)")]
    [InlineData("COM.MICROSOFT.MINIFS([.C1:.C3];[.A1:.C1];1)")]
    [InlineData("COM.MICROSOFT.MAXIFS([.C1:.C3];[.A1:.A3];[.B1])")]
    [InlineData("MAXIFS([.C1:.C3];[.A1:.A3];1)")]
    [InlineData("""COUNTIF([.A1:.A3];">="&[.C1])""")]
    [InlineData("""COUNTIF([.A1:.A3];">="&([.C1]+0))""")]
    [InlineData("""COUNTIF([.A1:.A3];"="&N([.C1]))""")]
    [InlineData("""COUNTIF([.A1:.A3];"<>"&N([.C1]))""")]
    [InlineData("""SUMIF([.A1:.A3];">="&N([.C1]);[.B1:.B2])""")]
    [InlineData("""SUMIF([.A1:.A3];">="&N([.C1]))""")]
    [InlineData("""COUNTIF([.A1:.C1];">="&N([.D1]))""")]
    [InlineData("""1+COUNTIF([.A1:.A3];">="&N([.C1]))""")]
    [InlineData("""COUNTIFS([.A1:.A3];">="&N([.D1]);[.B1:.B3];">"&N([.E1]))""")]
    [InlineData("""COUNTIFS([.A1:.A3];">="&N([.D1]);[.B1:.B3];"a*")""")]
    [InlineData("""COUNTIFS([.A1:.A3];">="&N([.D1]);[.B1:.B4];1)""")]
    [InlineData("""COUNTIFS([.A1:.C1];">="&N([.D1]);[.A2:.C2];1)""")]
    [InlineData("""1+COUNTIFS([.A1:.A3];">="&N([.D1]);[.B1:.B3];1)""")]
    [InlineData("""COM.MICROSOFT.MINIFS([.C1:.C3];[.A1:.A3];">="&N([.D1]);[.B1:.B3];">"&N([.E1]))""")]
    [InlineData("""COM.MICROSOFT.MAXIFS([.C1:.C3];[.A1:.A3];">="&N([.D1]);[.B1:.B3];"a*")""")]
    [InlineData("""1+COM.MICROSOFT.MINIFS([.C1:.C3];[.A1:.A3];">="&N([.D1]);[.B1:.B3];1)""")]
    [InlineData("""AVERAGEIFS([.C1:.C3];[.A1:.A3];">="&N([.D1]);[.B1:.B3];1)""")]
    public async Task UnqualifiedCriteriaFailStrictAndRetainTheOriginalCacheWithLossPermission(string source)
    {
        await AssertFailure(source, UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedContent);
        using var input = Input(source);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics);
        Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("COUNTIF([.A1];1)", 61)]
    [InlineData("COUNTIF([.A1];\"\")", 62)]
    [InlineData("SUMIF([.A1];1)", 60)]
    [InlineData("COUNTIFS([.A1];1;[.B1];1)", 61)]
    [InlineData("COUNTIFS([.A1];\"\";[.B1];\"\")", 62)]
    [InlineData("SUMIFS([.C1];[.A1];1;[.B1];1)", 60)]
    [InlineData("AVERAGEIF([.A1];1)", 59)]
    [InlineData("AVERAGEIFS([.C1];[.A1];1;[.B1];1)", 59)]
    [InlineData("COM.MICROSOFT.MINIFS([.C1];[.A1];1)", 60)]
    public async Task ExpandedNativeNestingHonorsTheExcelBound(string source, int wrappers)
    {
        var prefix = string.Concat(Enumerable.Repeat("SUM(", wrappers));
        var suffix = new string(')', wrappers);
        using var input = Input(prefix + source + suffix);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await AssertFailure("SUM(" + prefix + source + suffix + ")", UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedInput);
    }

    [Fact]
    public async Task ExpandedExpressionLengthIsCheckedBeforeWritingAnOversizedFormula()
    {
        var source = "COUNTIF([.A1];\"" + new string('a', 8170) + "\")";
        await AssertFailure(source, UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedInput);
    }

    [Theory]
    [InlineData("COUNTIFS", 127, true)]
    [InlineData("SUMIFS", 127, true)]
    [InlineData("COUNTIFS", 128, false)]
    [InlineData("SUMIFS", 128, false)]
    [InlineData("AVERAGEIFS", 127, true)]
    [InlineData("AVERAGEIFS", 128, false)]
    [InlineData("COM.MICROSOFT.MAXIFS", 127, true)]
    [InlineData("COM.MICROSOFT.MAXIFS", 128, false)]
    public async Task MultipleCriteriaShareTheNativeArgumentBound(string function, int pairs, bool supported)
    {
        var source = function + "(" + (function != "COUNTIFS" ? "[.C1];" : "")
            + string.Join(";", Enumerable.Repeat("[.A1];\"\"", pairs)) + ")";
        if (!supported) { await AssertFailure(source, UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedInput); return; }
        using var input = Input(source); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("COUNTIFS")]
    [InlineData("SUMIFS")]
    [InlineData("AVERAGEIFS")]
    public async Task MultipleCriteriaHonorGeneratedLengthEvenWithinTheArgumentBound(string function)
    {
        var source = function + "(" + (function != "COUNTIFS" ? "[.C1];" : "")
            + string.Join(";", Enumerable.Repeat("[.$XFD$1048575];1", 127)) + ")";
        await AssertFailure(source, UnsupportedContentHandling.Strict, ConversionFailure.UnsupportedInput);
    }

    [Fact]
    public async Task MultipleCriteriaPreserveSheetBindingsAndAuthoredReferencesAcrossRepeats()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="First"><table:table-row table:number-rows-repeated="2">
            <table:table-cell table:number-columns-repeated="2" table:formula="of:=SUMIFS([.$C$1:.$C$3];[.D1:.D3];1;[$Second.$A$1:.$A$3];2)" office:value-type="float" office:value="999"/>
            </table:table-row></table:table><table:table table:name="Second"/>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").ToArray(); Assert.Equal(4, cells.Length);
        foreach (var cell in cells)
        {
            var formula = cell.Element(S + "f"); Assert.NotNull(formula);
            Assert.Contains("D1:D3", formula.Value, StringComparison.Ordinal); Assert.Contains("$C$1:$C$3", formula.Value, StringComparison.Ordinal);
            Assert.Contains("'Second'!$A$1:$A$3", formula.Value, StringComparison.Ordinal);
            Assert.Equal("array", (string?)formula.Attribute("t")); Assert.Equal((string?)cell.Attribute("r"), (string?)formula.Attribute("ref"));
            Assert.Equal("999", cell.Element(S + "v")?.Value);
        }
    }

    [Theory]
    [InlineData("AVERAGEIF([$Means.$A$1:$Means.$A$2];1;[$Means.$B$1:$Means.$B$2])")]
    [InlineData("AVERAGEIFS([$Means.$B$1:$Means.$B$2];[$Means.$A$1:$Means.$A$2];1)")]
    public async Task ConditionalAveragesUseTheSharedDefinedNameAndRepeatedCellPath(string expression)
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Means">
            <table:table-row><table:table-cell office:value-type="float" office:value="1"/><table:table-cell office:value-type="float" office:value="10"/>
            <table:table-cell table:number-columns-repeated="2" table:formula="of:=Measure" office:value-type="float" office:value="999"/></table:table-row>
            <table:table-row><table:table-cell office:value-type="float" office:value="1"/><table:table-cell office:value-type="float" office:value="30"/>
            <table:table-cell table:number-columns-repeated="2" table:formula="of:=Measure" office:value-type="float" office:value="999"/></table:table-row>
            </table:table><table:named-expressions><table:named-expression table:name="Measure" table:expression="of:=
            """ + System.Security.SecurityElement.Escape(expression) + "\"/></table:named-expressions>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var name = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
            Assert.StartsWith("_xlfn.LET(", name.Value, StringComparison.Ordinal);
            var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Where(c => c.Element(S + "f") is not null).ToArray();
            Assert.Equal(4, cells.Length);
            Assert.All(cells, c => { Assert.Equal("Measure", c.Element(S + "f")?.Value); Assert.Equal("999", c.Element(S + "v")?.Value); });
        });
    }

    [Fact]
    public async Task NamedCriteriaExtremaForceArrayEvaluationForScalarCallers()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data"><table:table-row>
            <table:table-cell table:formula="of:=SelectedMin" office:value-type="float" office:value="999"/>
            </table:table-row></table:table>
            <table:named-expressions><table:named-expression table:name="SelectedMin"
              table:expression="of:=COM.MICROSOFT.MINIFS([$Data.$B$2:$Data.$B$3];[$Data.$A$2:$Data.$A$3];1)"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var name = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
            Assert.StartsWith("SUMPRODUCT(MIN(IF(", name.Value, StringComparison.Ordinal);
            Assert.Contains("'Data'!$B$2:$B$3", name.Value, StringComparison.Ordinal);
            var caller = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("SelectedMin", caller.Value);
            Assert.Null(caller.Attribute("t"));
        });
    }

    [Fact]
    public void IndependentCalculationFollowsTheLiveWorksheetWithTheOldPartStillPresent()
    {
        using var bytes = new MemoryStream();
        bytes.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var worksheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            Assert.IsType<XElement>(worksheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "D2").Element(S + "f")).Value = "SUMPRODUCT(2+0*$A$1:$A$18)";
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/live.xml", "worksheet", worksheet);
        }
        Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "criteria")));
    }

    [Fact]
    public async Task LiteralCalculationSettingsRetainDependentCriteriaAndTheirCaches()
    {
        const string settings = "<table:calculation-settings table:use-regular-expressions=\"false\"/>";
        using var input = SettingsInput(settings, "");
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

    [Theory]
    [InlineData("<table:calculation-settings/><table:calculation-settings/>", "")]
    [InlineData("<table:named-expressions/>", "<table:calculation-settings/>")]
    [InlineData("", "<table:calculation-settings/>")]
    public async Task DuplicateOrLateCalculationSettingsAreInvalid(string before, string after)
    {
        using var input = SettingsInput(before, after);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CriteriaRefundEveryAdmissionRefusalAndCancellation(bool cancel)
        => await ConversionAdmissionAssertions.SweepAsync(fixture.CopyInput(), SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);

    [Fact]
    public async Task FormulaStorageRemainsOwnedDuringOutstandingWorkbookIo()
    {
        using var input = new MemoryStream(fixture.CopyInput(), false);
        using var backing = new MemoryStream();
        // Workbook output starts after all source formulas have been compiled.
        using var output = new ZipPartGateStream(backing, "xl/workbook.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var operation = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var held = budget.Current;
        Assert.True(held > 2 * 1024 * 1024);
        cancellation.Cancel();
        Assert.False(operation.IsCompleted);
        Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, budget.Current);
        Assert.False(output.Disposed);
        Assert.True(input.CanRead);
    }

    private static MemoryStream Input(string source)
        => SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + source, "float", "999"), "");

    private static MemoryStream SettingsInput(string before, string after)
        => SpreadsheetStyleTests.Package("", "", before + "<table:table table:name=\"Criteria\"><table:table-row>"
            + "<table:table-cell table:formula=\"of:=COUNTIF([.A1];1)\" office:value-type=\"float\" office:value=\"999\"/>"
            + "</table:table-row></table:table>" + after);

    private static async Task AssertFailure(string formula, UnsupportedContentHandling policy, ConversionFailure failure)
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
        try
        {
            File.WriteAllBytes(path, bytes);
            Assert.Empty(TargetValidation.Validate(path));
            verify(path);
        }
        finally { File.Delete(path); }
    }

    private static void Write(ZipArchive zip, string part, XDocument xml)
    {
        zip.GetEntry(part)?.Delete();
        using var stream = zip.CreateEntry(part).Open();
        xml.Save(stream);
    }
}

public sealed class SpreadsheetCriteriaFixture : IAsyncLifetime
{
    private byte[] input = [];
    private byte[] output = [];
    public byte[] CopyInput() => input.ToArray();
    public byte[] CopyOutput() => output.ToArray();

    public async Task InitializeAsync() => (input, output) = await FeatureFixtureSource.CreateAsync("criteria.ods.xml");

    public Task DisposeAsync() => Task.CompletedTask;
}
