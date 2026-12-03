using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class TextFormulaScopeTests
{
    [Fact]
    public async Task ComposesConditionalTextAndNumericOffsetWithALogicalResult()
    {
        const string authored = "EXACT(MID(IF([.A1]>3;\"x🍑😀a\";\"x🍑a\");[.A1]-IF([.A1]>3;4;0);1);IF([.A1]>3;\"😀\";\"🍑\"))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "boolean", "true"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("(_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains("EXACT(MID(", formula, StringComparison.Ordinal);
            Assert.Contains("A1-(IF(", formula, StringComparison.Ordinal);
            Assert.EndsWith(")*1=1)", formula, StringComparison.Ordinal);
            Assert.Equal("b", cell.Attribute("t")?.Value);
            Assert.Equal("1", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Theory]
    [InlineData("LEFT(IF([.A1]>3;\"🍑x\";\"😀y\");1)&RIGHT(IF([.A1]>3;\"xaa\";\"ybb\");2)", ")&(RIGHT(")]
    [InlineData("SUM(LEN(IF([.A1]>3;\"a\";\"bc\"));LEN(IF([.A1]>3;\"xyz\";\"p\")))", "SUM(LEN(")]
    public async Task EagerTextConsumersCanShareSiblingScopes(string authored, string calculation)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "42"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains(calculation, formula, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("FIXED([.B1];;[.D1])", "FIXED(_xlpm.fx.0.vraw,2,_xlpm.fx.0.sraw)")]
    [InlineData("IFERROR(FIXED([.B1];[.C1];[.D1]);FIXED(3))", "FIXED(_xlpm.fx.2.vraw,2,FALSE())")]
    [InlineData("FIXED([.B1];[.C1])&\"/\"&FIXED([.D1])", "FIXED(_xlpm.fx.1.vraw,2,FALSE())")]
    public async Task FixedUsesOneScopeWithLiveFormattingAndErrorFallbacks(string authored, string nativeFixed)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "string", "saved text"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains(nativeFixed, formula, StringComparison.Ordinal);
            Assert.Contains("STANDARDIZE(", formula, StringComparison.Ordinal);
            Assert.Equal("saved text", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task DollarComposesAConditionalAndAnExplicitlyEmptyPrecision()
    {
        const string authored = """of:=IFERROR(DOLLAR([.B1];[.D1]);DOLLAR(4;1))&"/"&DOLLAR([.C1];)""";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(authored, "string", "$4.0/$5"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains("DOLLAR(_xlpm.cy.1.vraw,_xlpm.cy.1.draw)", formula, StringComparison.Ordinal);
            Assert.Contains("DOLLAR(_xlpm.cy.3.vraw,0)", formula, StringComparison.Ordinal);
            Assert.Equal("str", cell.Attribute("t")?.Value);
            Assert.Equal("$4.0/$5", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task TextCalendarSharesItsScopeWithAnErrorFallback()
    {
        const string authored = """of:=IFERROR(TEXT([.B1];"yyyy-mm-dd");TEXT(3;"000"))""";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(authored, "string", "saved date"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains(".vraw,\"yyyy-mm-dd\")", formula, StringComparison.Ordinal);
            Assert.Contains(".vraw,\"000\")", formula, StringComparison.Ordinal);
            Assert.Equal("saved date", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task TextFractionsRetainLiveVariableAndFixedDenominatorArms()
    {
        const string authored = """of:=IFERROR(TEXT([.B1];"# ??/??");TEXT(3;"# ?/16"))""";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(authored, "string", "saved fraction"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var emitted = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f"));
            Assert.Equal("array", emitted.Attribute("t")?.Value);
            Assert.Equal("A1", emitted.Attribute("ref")?.Value);
            var formula = emitted.Value;
            Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Contains("_xlfn.XMATCH(", formula, StringComparison.Ordinal);
            Assert.Contains(",\"# ??/??\")", formula, StringComparison.Ordinal);
            Assert.Contains(",\"# ?/16\")", formula, StringComparison.Ordinal);
            Assert.Equal("saved fraction", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task ComputedTextPictureSharesTheCalendarParserWithFractions()
    {
        const string authored = """of:=TEXT([.B1];IF([.D1];"yyyy-mm-dd";"# ?/?"))""";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(authored, "string", "saved choice"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var emitted = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f"));
            Assert.Equal("array", emitted.Attribute("t")?.Value);
            Assert.Equal(2, emitted.Value.Split("_xlfn.REGEXEXTRACT(", StringSplitOptions.None).Length);
            Assert.Contains("IF(D1,\"yyyy-mm-dd\",\"# ?/?\")", emitted.Value, StringComparison.Ordinal);
            Assert.Equal("saved choice", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task ClockAndElapsedTextChoicesShareDateTimeParsing()
    {
        const string authored = """of:=TEXT([.B1];IF([.D1];"hh:mm:ss.000";"[HH]:MM:SS"))""";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(authored, "string", "saved time"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var emitted = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.Equal(4, emitted.Split("_xlfn.REGEXEXTRACT(", StringSplitOptions.None).Length);
            Assert.Contains("4294967295", emitted, StringComparison.Ordinal);
            Assert.Contains("\"hh:mm:ss.000\"", emitted, StringComparison.Ordinal);
            Assert.Equal("saved time", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Theory]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2];"end")""",
        """_xlfn.TEXTJOIN("-",TRUE(),IF(ISLOGICAL(B2),--B2,IF(ISBLANK(B2),"",B2)),"end")""")]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";FALSE();[.$B$2];"end")""",
        """_xlfn.TEXTJOIN("-",FALSE(),IF(ISLOGICAL($B$2),--$B$2,IF(ISBLANK($B$2),"",$B$2)),"end")""")]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();TRUE();FALSE();"TRUE";"FALSE")""",
        """_xlfn.TEXTJOIN("-",TRUE(),1,0,"TRUE","FALSE")""")]
    [InlineData(null, """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2];TRUE())""",
        """_xlfn.TEXTJOIN("-",TRUE(),B2,TRUE())""")]
    [InlineData("Other Spreadsheet/1", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2];TRUE())""",
        """_xlfn.TEXTJOIN("-",TRUE(),B2,TRUE())""")]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2];[.C2])""",
        """_xlfn.TEXTJOIN("-",TRUE(),@B2,@C2)""")]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";FALSE();"start";[.B2];FALSE();[.$C$2];[.B2])""",
        """_xlfn.TEXTJOIN("-",FALSE(),"start",@B2,0,@$C$2,@B2)""")]
    [InlineData("Other Spreadsheet/1", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2];[.C2])""",
        """_xlfn.TEXTJOIN("-",TRUE(),B2,C2)""")]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN([.C2];TRUE();[.B2];TRUE())""",
        """_xlfn.TEXTJOIN(C2,TRUE(),B2,TRUE())""")]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";[.C2];[.B2];TRUE())""",
        """_xlfn.TEXTJOIN("-",C2,B2,TRUE())""")]
    [InlineData("LibreOffice/26.8", """LEN(COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2];TRUE()))""",
        """LEN(_xlfn.TEXTJOIN("-",TRUE(),B2,TRUE()))""")]
    public async Task TextJoinNormalizesOnlyQualifiedCalcScalarPayloads(string? generator, string authored, string expected)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "string", "saved"), "");
        if (generator is not null) { MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>"); }
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f"));
            Assert.Empty(formula.Attributes());
            Assert.Equal(expected.Replace("@B2", GuardedField("B2"), StringComparison.Ordinal)
                .Replace("@C2", GuardedField("C2"), StringComparison.Ordinal)
                .Replace("@$C$2", GuardedField("$C$2"), StringComparison.Ordinal), formula.Value);
            Assert.Equal("str", cell.Attribute("t")?.Value);
            Assert.Equal("saved", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    private static string GuardedField(string reference)
        => $"IF(IFERROR(ISREF({reference}),FALSE()),IF(ISLOGICAL({reference}),--{reference},IF(ISBLANK({reference}),\"\",{reference})),INDEX(0,2,1))";

    [Fact]
    public async Task TextJoinOverlengthScalarPayloadsRequireLossPermission()
    {
        const string prefix = """COM.MICROSOFT.TEXTJOIN("-";TRUE();""";
        var fields = Enumerable.Repeat("[.$B$2]", 100);
        var authored = prefix + string.Join(';', fields) + ")";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "string", "saved"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("8192", Assert.Single(strict.Diagnostics).Message);
        Assert.Equal(0, budget.Current);

        input.Position = 0;
        output.SetLength(0);
        output.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Contains("Lossy conversion retains native TEXTJOIN", Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("""_xlfn.TEXTJOIN("-",TRUE(),""" + string.Join(',', Enumerable.Repeat("$B$2", 100)) + ")",
            cell.Element(SpreadsheetPrintTests.S + "f")?.Value);
        Assert.Equal("saved", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C3];"end")""",
        """_xlfn.TEXTJOIN("-",TRUE(),IF(ISLOGICAL(B2:C3),--B2:C3,IF(ISBLANK(B2:C3),"",B2:C3)),"end")""", true)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";FALSE();[.B2:.C3];"end")""",
        """_xlfn.TEXTJOIN("-",FALSE(),IF(ISLOGICAL(B2:C3),--B2:C3,IF(ISBLANK(B2:C3),"",B2:C3)),"end")""", true)]
    [InlineData(null, """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C3];"end")""",
        """_xlfn.TEXTJOIN("-",TRUE(),B2:C3,"end")""", false)]
    [InlineData("Other Spreadsheet/1", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C3];"end")""",
        """_xlfn.TEXTJOIN("-",TRUE(),B2:C3,"end")""", false)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C4];"end")""",
        """_xlfn.TEXTJOIN("-",TRUE(),IF(ISLOGICAL(B2:C4),--B2:C4,IF(ISBLANK(B2:C4),"",B2:C4)),"end")""", true)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();"begin";[.B2:.E2];"end";"tail")""",
        """_xlfn.TEXTJOIN("-",TRUE(),"begin",IF(ISLOGICAL(B2:E2),--B2:E2,IF(ISBLANK(B2:E2),"",B2:E2)),"end","tail")""", true)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";FALSE();[.B2:.B5])""",
        """_xlfn.TEXTJOIN("-",FALSE(),IF(ISLOGICAL(B2:B5),--B2:B5,IF(ISBLANK(B2:B5),"",B2:B5)))""", true)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C3];[.D2:.E3])""",
        """_xlfn.TEXTJOIN("-",TRUE(),@B2:C3,@D2:E3)""", true)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";FALSE();[.B2:.C3];[.B2];[.B2:.C3])""",
        """_xlfn.TEXTJOIN("-",FALSE(),@B2:C3,@B2,@B2:C3)""", true)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C3];[.D2:.E3];[.F2:.G3])""",
        """_xlfn.TEXTJOIN("-",TRUE(),@B2:C3,@D2:E3,@F2:G3)""", true)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";FALSE();[.D2];[.F2:.G3];[.B2:.C3];[.D2:.E3];[.B2:.C3])""",
        """_xlfn.TEXTJOIN("-",FALSE(),@D2,@F2:G3,@B2:C3,@D2:E3,@B2:C3)""", true)]
    [InlineData("Other Spreadsheet/1", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C3];[.D2:.E3];[.F2:.G3])""",
        """_xlfn.TEXTJOIN("-",TRUE(),B2:C3,D2:E3,F2:G3)""", false)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C3];[.D2])""",
        """_xlfn.TEXTJOIN("-",TRUE(),@B2:C3,@D2)""", true)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";FALSE();[.D2];"mid";[.B2:.C3];FALSE();[.D2])""",
        """_xlfn.TEXTJOIN("-",FALSE(),@D2,"mid",@B2:C3,0,@D2)""", true)]
    [InlineData("LibreOffice/26.8", """LEN(COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C3];"end"))""",
        """LEN(_xlfn.TEXTJOIN("-",TRUE(),B2:C3,"end"))""", false)]
    [InlineData("LibreOffice/26.8", """COM.MICROSOFT.TEXTJOIN("-";TRUE();[.B2:.C3];TRUE())""",
        """_xlfn.TEXTJOIN("-",TRUE(),IF(ISLOGICAL(B2:C3),--B2:C3,IF(ISBLANK(B2:C3),"",B2:C3)),1)""", true)]
    public async Task TextJoinUsesOneCellArrayOnlyForTheQualifiedCalcRectangle(string? generator, string authored,
        string expected, bool singleCellArray)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "string", "saved"), "");
        if (generator is not null) { MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>"); }
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f"));
            Assert.Equal(singleCellArray ? "array" : null, (string?)formula.Attribute("t"));
            Assert.Equal(singleCellArray ? "A1" : null, (string?)formula.Attribute("ref"));
            Assert.Equal(expected.Replace("@B2:C3", GuardedField("B2:C3"), StringComparison.Ordinal)
                .Replace("@D2:E3", GuardedField("D2:E3"), StringComparison.Ordinal)
                .Replace("@F2:G3", GuardedField("F2:G3"), StringComparison.Ordinal)
                .Replace("@D2", GuardedField("D2"), StringComparison.Ordinal)
                .Replace("@B2", GuardedField("B2"), StringComparison.Ordinal), formula.Value);
            Assert.Equal("str", (string?)cell.Attribute("t"));
            Assert.Equal("saved", (string?)cell.Element(SpreadsheetPrintTests.S + "v"));
            Assert.Null(cell.Attribute("cm"));
            Assert.Null(zip.GetEntry("xl/metadata.xml"));
        });
    }

    [Theory]
    [InlineData("LibreOffice/26.8", """IF(ISBLANK([.H1]);COM.MICROSOFT.TEXTJOIN("|";TRUE();[.A2:.B3]);"wait")""",
        """IF(ISBLANK(H1),_xlfn.TEXTJOIN("|",TRUE(),@A2:B3),"wait")""", true)]
    [InlineData("LibreOffice/26.8", """IF(ISERROR([.H1]);"wait";COM.MICROSOFT.TEXTJOIN("|";FALSE();[.B3]))""",
        """IF(ISERROR(H1),"wait",_xlfn.TEXTJOIN("|",FALSE(),@B3))""", false)]
    [InlineData("LibreOffice/26.8", """IF(ISNA([.H1]);COM.MICROSOFT.TEXTJOIN("|";TRUE();[.A2:.B3]);COM.MICROSOFT.TEXTJOIN("-";FALSE();[.B3]))""",
        """IF(ISNA(H1),_xlfn.TEXTJOIN("|",TRUE(),@A2:B3),_xlfn.TEXTJOIN("-",FALSE(),@B3))""", true)]
    [InlineData("LibreOffice/26.8", """IF([.H1];COM.MICROSOFT.TEXTJOIN("|";TRUE();[.A2:.B3]);"wait")""",
        """IF(H1,_xlfn.TEXTJOIN("|",TRUE(),A2:B3),"wait")""", false)]
    [InlineData("LibreOffice/26.8", """IF(ISBLANK([.H1]);COM.MICROSOFT.TEXTJOIN("|";TRUE();[.A2:.B3]);5)""",
        """IF(ISBLANK(H1),_xlfn.TEXTJOIN("|",TRUE(),A2:B3),5)""", false)]
    [InlineData("LibreOffice/26.8", """IF(ISBLANK([.H1]);COM.MICROSOFT.TEXTJOIN("|";TRUE();[.A2:.B3])&"tail";"wait")""",
        """IF(ISBLANK(H1),_xlfn.TEXTJOIN("|",TRUE(),A2:B3)&"tail","wait")""", false)]
    [InlineData("Other Spreadsheet/1", """IF(ISBLANK([.H1]);COM.MICROSOFT.TEXTJOIN("|";TRUE();[.A2:.B3]);"wait")""",
        """IF(ISBLANK(H1),_xlfn.TEXTJOIN("|",TRUE(),A2:B3),"wait")""", false)]
    [InlineData("LibreOffice/26.8", """IFERROR(COM.MICROSOFT.TEXTJOIN("|";FALSE();[.B3]);"0")""",
        """IFERROR(_xlfn.TEXTJOIN("|",FALSE(),@B3),"0")""", false)]
    [InlineData("LibreOffice/26.8", """IFERROR(COM.MICROSOFT.TEXTJOIN("|";TRUE();[.A2:.B3]);COM.MICROSOFT.TEXTJOIN("-";FALSE();[.B3]))""",
        """IFERROR(_xlfn.TEXTJOIN("|",TRUE(),@A2:B3),_xlfn.TEXTJOIN("-",FALSE(),@B3))""", true)]
    [InlineData("LibreOffice/26.8", """IFNA(COM.MICROSOFT.TEXTJOIN("|";TRUE();[.B3]);COM.MICROSOFT.TEXTJOIN("-";FALSE();[.A2:.B3]))""",
        """_xlfn.IFNA(_xlfn.TEXTJOIN("|",TRUE(),@B3),_xlfn.TEXTJOIN("-",FALSE(),@A2:B3))""", true)]
    [InlineData("LibreOffice/26.8", """IFNA(COM.MICROSOFT.TEXTJOIN("|";FALSE();[.A2:.B3]);"no NA")""",
        """_xlfn.IFNA(_xlfn.TEXTJOIN("|",FALSE(),@A2:B3),"no NA")""", true)]
    [InlineData("LibreOffice/26.8", """IFERROR(COM.MICROSOFT.TEXTJOIN("|";FALSE();[.A2:.B3]);TRUE())""",
        """IFERROR(_xlfn.TEXTJOIN("|",FALSE(),A2:B3),TRUE())""", false)]
    [InlineData("LibreOffice/26.8", """IFERROR(NA();COM.MICROSOFT.TEXTJOIN("|";FALSE();[.A2:.B3]))""",
        """IFERROR(NA(),_xlfn.TEXTJOIN("|",FALSE(),A2:B3))""", false)]
    [InlineData("LibreOffice/26.8", """IFERROR(COM.MICROSOFT.TEXTJOIN("|";FALSE();[.A2:.B3])&"!";"none")""",
        """IFERROR(_xlfn.TEXTJOIN("|",FALSE(),A2:B3)&"!","none")""", false)]
    [InlineData("Other Spreadsheet/1", """IFNA(COM.MICROSOFT.TEXTJOIN("|";FALSE();[.A2:.B3]);"no NA")""",
        """_xlfn.IFNA(_xlfn.TEXTJOIN("|",FALSE(),A2:B3),"no NA")""", false)]
    [InlineData("Other Spreadsheet/1", """IFERROR(COM.MICROSOFT.TEXTJOIN("|";FALSE();[.A2:.B3]);[.B3])""",
        """IFERROR(_xlfn.TEXTJOIN("|",FALSE(),A2:B3),B3)""", false)]
    [InlineData("LibreOffice/26.8", """IFERROR(COM.MICROSOFT.TEXTJOIN("|";FALSE();[.A2:.B3]);[.B3]+1)""",
        """IFERROR(_xlfn.TEXTJOIN("|",FALSE(),A2:B3),B3+1)""", false)]
    [InlineData("LibreOffice/26.8", "IFERROR(COM.MICROSOFT.TEXTJOIN(\"|\";FALSE();[.A2:.B3]);[.B3])&\"!\"",
        "IFERROR(_xlfn.TEXTJOIN(\"|\",FALSE(),A2:B3),B3)&\"!\"", false)]
    public async Task TextJoinNormalizesCompleteCalcTextResultArms(string generator, string authored, string expected, bool array)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "string", "saved"), "");
        MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f"));
            Assert.Equal(array ? "array" : null, (string?)formula.Attribute("t"));
            Assert.Equal(array ? "A1" : null, (string?)formula.Attribute("ref"));
            Assert.Equal(expected.Replace("@A2:B3", GuardedField("A2:B3"), StringComparison.Ordinal)
                .Replace("@B3", GuardedField("B3"), StringComparison.Ordinal), formula.Value);
            Assert.Equal("str", (string?)cell.Attribute("t"));
            Assert.Equal("saved", (string?)cell.Element(SpreadsheetPrintTests.S + "v"));
            Assert.Null(cell.Attribute("cm"));
        });
    }

    [Theory]
    [InlineData("IFERROR", "[.B3]", "IFERROR", "B3")]
    [InlineData("IFNA", "[.$B$3]", "_xlfn.IFNA", "$B$3")]
    public async Task TextJoinReportsTheLiveFallbackTypeLoss(string authored, string sourceRef, string native, string targetRef)
    {
        var formula = $"""of:={authored}(COM.MICROSOFT.TEXTJOIN("|";FALSE();[.A2:.B3]);{sourceRef})""";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(formula, "string", "saved"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
        var diagnostic = Assert.Single(strict.Diagnostics);
        Assert.Contains("fallback is a live cell", diagnostic.Message);
        Assert.Equal("A1", diagnostic.Cell);

        input.Position = 0;
        output.SetLength(0);
        output.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(lossy.Diagnostics));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var storedFormula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f"));
        Assert.Empty(storedFormula.Attributes());
        Assert.Equal($"""{native}(_xlfn.TEXTJOIN("|",FALSE(),A2:B3),{targetRef})""", storedFormula.Value);
        Assert.Equal("str", (string?)cell.Attribute("t"));
        Assert.Equal("saved", (string?)cell.Element(SpreadsheetPrintTests.S + "v"));
    }

    [Fact]
    public async Task TextJoinComposesItsDelimiterAndFlagAlongsideARange()
    {
        const string authored = "COM.MICROSOFT.TEXTJOIN(LEFT(IF([.B1]>3;\"🍑x\";\"😀y\");1);IF([.B1]>3;TRUE();FALSE());[.C1:.D2];\"\")";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "string", "a😀b😀"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains("_xlfn.TEXTJOIN(LEFT(IF(", formula, StringComparison.Ordinal);
            Assert.EndsWith(",TRUE(),FALSE()),C1:D2,\"\"))", formula, StringComparison.Ordinal);
            Assert.Equal("a😀b😀", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task ConcatKeepsAnOmittedOperandInsideItsGroupedPrefix()
    {
        var suffix = string.Concat(Enumerable.Repeat(";\"x\"", 252));
        var authored = "COM.MICROSOFT.CONCAT(IF([.B1]>3;\"a\";\"b\");;IF([.B1]>3;\"c\";\"d\")" + suffix + ")";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "string", "bd" + new string('x', 252)), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains("_xlfn.CONCAT(_xlfn.CONCAT(IF(", formula, StringComparison.Ordinal);
            Assert.Contains("\"b\"),\"\",IF(", formula, StringComparison.Ordinal);
            Assert.EndsWith("\"d\"))" + suffix.Replace(';', ',') + "))", formula, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task LogicalCompositionChecksComputedErrorsBeforeReferenceErrors()
    {
        const string authored = "AND([.C1];EXACT(LEFT(IF([.B1]>3;NA();\"aa\");1);\"a\");EXACT(RIGHT(IF([.B1]>3;1/0;\"aa\");1);\"a\"))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "boolean", "true"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains("_xlpm.lc.0.0,AND(C1,TRUE())", formula, StringComparison.Ordinal);
            Assert.Contains(".error,IF(ISERROR(_xlpm.lc.0.1),_xlpm.lc.0.1,IF(ISERROR(_xlpm.lc.0.2),_xlpm.lc.0.2,IF(ISERROR(_xlpm.lc.0.0)",
                formula, StringComparison.Ordinal);
            Assert.EndsWith(")*1=1)", formula, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ComposedIfUsesLogicalFalseForAnAbsentArm()
    {
        const string authored = "IF([.B1]>3;EXACT(LEFT(IF([.B1]>3;\"ax\";\"bq\");1);\"b\"))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "boolean", "false"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.EndsWith(",FALSE()))*1=1)", formula, StringComparison.Ordinal);
            Assert.Equal("b", cell.Attribute("t")?.Value);
            Assert.Equal("0", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task IfWithOnlyAPredicateWritesBothLogicalDefaults()
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=IF([.B1])", "boolean", "false"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            Assert.Equal("IF(B1,TRUE(),FALSE())", cell.Element(SpreadsheetPrintTests.S + "f")?.Value);
        });
    }

    [Theory]
    [InlineData("IF([.B1]>3;EXACT(LEFT(IF([.B1]>3;\"ab\";\"ba\");1);\"a\");)", "float", "0", ",)")]
    [InlineData("IF(3<[.B1];LEFT(IF([.B1]>3;NA();\"ba\");1))", "boolean", "false", ",1))")]
    public async Task MixedIfKeepsItsNativeResultAndSharesOnlyTheBranch(string authored, string cacheType, string cacheValue, string ending)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, cacheType, cacheValue), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("IF(", formula, StringComparison.Ordinal);
            Assert.Contains("STANDARDIZE(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.EndsWith(ending, formula, StringComparison.Ordinal);
            Assert.Equal("0", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }
}
