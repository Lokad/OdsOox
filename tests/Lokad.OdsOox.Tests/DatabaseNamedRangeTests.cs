using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DatabaseNamedRangeTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string ConditionalDistribution = "IF([.$R$1]=1;WEIBULL([.$O$1];[.$P$1];[.$Q$1];TRUE());EXPONDIST([.$O$1];[.$P$1];FALSE()))";

    [Fact]
    public async Task NamedComputedSelectorPositionRecalculatesOnAnAuxiliarySheet()
    {
        using var input = ComputedSelector("STANDARDIZE([$Data.$H$1];0;1)", "Data_Bank", """
            <table:table-cell table:formula="of:=SUM([$'_odsooxordinals'.$A$1])"/>
            <table:table-cell table:formula="of:=CELL(&quot;ADDRESS&quot;;[$_OdsOoxOrdinals3.$A$1])"/>
            <table:table-cell table:formula="of:=ISFORMULA([$_OdsOoxOrdinals3.$A$1])"/>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var sheet = Assert.Single(workbook.Descendants(S + "sheet"), item => (string?)item.Attribute("state") == "veryHidden");
        Assert.Equal("_OdsOoxOrdinals2", (string?)sheet.Attribute("name"));
        Assert.Equal(["SUM(INDEX(0,2,1))", "INDEX(0,2,1)", "ISREF(INDEX(0,2,1))"],
            SpreadsheetFormulaTests.Cells(package).Skip(1).Select(cell => cell.Element(S + "f")?.Value));
        var names = workbook.Descendants(S + "definedName");
        var position = Assert.Single(names, item => (string?)item.Attribute("hidden") == "1");
        Assert.Equal("'" + (string?)sheet.Attribute("name") + "'!$A$1", position.Value);
        var choice = Assert.Single(names, item => (string?)item.Attribute("name") == "Selected_Area");
        Assert.Equal("CHOOSE(" + (string?)position.Attribute("name") + ",Data_Bank,Other_Bank)", choice.Value);
        var calculation = Assert.Single(SpreadsheetFormulaTests.Read(package, "xl/worksheets/sheet2.xml").Descendants(S + "f"));
        Assert.StartsWith("_xlfn.LET(", calculation.Value, StringComparison.Ordinal);
        Assert.Contains("'Data'!$H$1", calculation.Value, StringComparison.Ordinal);
        Assert.Contains("STANDARDIZE(", calculation.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedComputedCallerPositionRetainsItsAddressInBothCalculations()
    {
        using var input = ComputedSelector("ABS(STANDARDIZE([.$H$1];0;1))");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        Assert.Single(workbook.Descendants(S + "sheet"));
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        Assert.StartsWith("CHOOSE(IF(IFERROR(_xlfn.ORG.LIBREOFFICE.REGEX(", definition.Value, StringComparison.Ordinal);
        Assert.Contains("ABS(STANDARDIZE(INDIRECT(\"R1C8\",FALSE()),0,1))", definition.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.LET(", definition.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedCallerPositionKeepsTheComparisonAndConditionalArms()
    {
        using var input = ComputedSelector("IF([.$H$1]=1;STANDARDIZE([.$I$1];4;1);STANDARDIZE([.$J$1];4;1))");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        Assert.Contains("IF(INDIRECT(\"R1C8\",FALSE())=1,STANDARDIZE(INDIRECT(\"R1C9\",FALSE()),4,1),"
            + "STANDARDIZE(INDIRECT(\"R1C10\",FALSE()),4,1)),_xlfn.LET(", definition.Value, StringComparison.Ordinal);
        Assert.Equal(2, definition.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length);
    }

    [Theory]
    [InlineData("&lt;", "<")]
    [InlineData("&lt;=", "<=")]
    [InlineData(">", ">")]
    [InlineData(">=", ">=")]
    [InlineData("=", "=")]
    [InlineData("&lt;>", "<>")]
    public async Task NamedCallerComputedComparisonsKeepTheNativePredicateAndScalarTolerance(string sourceOperator, string nativeOperator)
    {
        using var input = ComputedSelector($"IF(PHI([.$H$1]){sourceOperator}[.$I$1];2;1)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        var excel = definition.Value.IndexOf("_xlfn.LET(", StringComparison.Ordinal);
        Assert.True(excel > 0);
        Assert.Contains($"){nativeOperator}(INDIRECT(\"R1C9\",FALSE())),2,1)", definition.Value[..excel], StringComparison.Ordinal);
        Assert.Contains("SUM(IF(ISERROR(", definition.Value[excel..], StringComparison.Ordinal);
        Assert.Contains("STANDARDIZE(", definition.Value[excel..], StringComparison.Ordinal);
        Assert.DoesNotContain("_xlfn.LET(", definition.Value[(excel + "_xlfn.LET(".Length)..], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SQRT(PHI([.$H$1]))", "SQRT", false)]
    [InlineData("MOD(10*PHI([.$H$1]);[.$I$1])", "MOD", true)]
    [InlineData("LOG(PHI([.$H$1]);[.$I$1])", "LOG", true)]
    public async Task NamedCallerMathKeepsOneScopeAndPreservesEagerOperandErrors(string source, string nativeFunction, bool eagerError)
    {
        using var input = ComputedSelector($"IF({source}>[.$J$1];2;1)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        Assert.Single(workbook.Descendants(S + "sheet"));
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        var calculations = definition.Value.Split("_xlfn.LET(", StringSplitOptions.None);
        Assert.Equal(2, calculations.Length);
        Assert.Contains(nativeFunction + "(", calculations[0], StringComparison.Ordinal);
        Assert.Contains("_xlfn.NORM.S.DIST((INDIRECT(\"R1C8\",FALSE())),FALSE())", calculations[0], StringComparison.Ordinal);
        Assert.Equal(eagerError, calculations[0].Contains("AND(ISERROR(", StringComparison.Ordinal));
        Assert.Contains("STANDARDIZE(", calculations[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("POWER([.$H$1];[.$I$1])", "POWER(")]
    [InlineData("([.$H$1]^[.$I$1])", "POWER(")]
    [InlineData("MOD(POWER([.$H$1];[.$I$1]);2)", "MOD(POWER(")]
    public async Task NamedPowerPositionsKeepTheNativeCallAndScalarizeTheSharedScope(string source, string nativeCall)
    {
        using var input = ComputedSelector($"IF({source}>[.$J$1];2;1)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        Assert.Single(workbook.Descendants(S + "sheet"));
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        var calculations = definition.Value.Split("_xlfn.LET(", StringSplitOptions.None);
        Assert.Equal(2, calculations.Length);
        Assert.Contains(nativeCall + "INDIRECT(\"R1C8\",FALSE()),INDIRECT(\"R1C9\",FALSE()))", calculations[0], StringComparison.Ordinal);
        Assert.Contains("SUM(IF(", calculations[1], StringComparison.Ordinal);
        Assert.DoesNotContain("_xlpm.pw", calculations[1], StringComparison.Ordinal);
        var call = Assert.Single(SpreadsheetFormulaTests.Read(package, "xl/worksheets/sheet1.xml").Descendants(S + "f"));
        Assert.StartsWith("IF(ISREF(Selected_Area),_xlfn.LET(", call.Value, StringComparison.Ordinal);
        Assert.Equal(4, call.Value.Split("Selected_Area", StringSplitOptions.None).Length);
    }

    [Theory]
    [InlineData("NOT(PHI([.$H$1])>[.$I$1])", "IF(NOT(", true)]
    [InlineData("AND(PHI([.$H$1])>[.$I$1];[.$J$1])", "IF(AND(", false)]
    [InlineData("OR(PHI([.$H$1])>[.$I$1];[.$J$1])", "IF(OR(", false)]
    [InlineData("ISNA(AND(PHI([.$H$1])>[.$I$1];[.$J$1]))", "IF(ISNA(AND(", true)]
    [InlineData("AND(IFNA(PHI([.$H$1])>[.$I$1];FALSE());GAUSS([.$J$1])>0.25)", "IF(AND(", true)]
    [InlineData("AND(PHI([.$H$1])>[.$I$1];IFNA(GAUSS([.$J$1])>0.25;TRUE()))", "IF(AND(", true)]
    public async Task NamedCallerBooleanPredicatesKeepTheNativeErrorOrder(string predicate, string nativeCall, bool computedFirst)
    {
        using var input = ComputedSelector($"IF({predicate};2;1)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        var start = definition.Value.IndexOf(nativeCall, StringComparison.Ordinal);
        var excel = definition.Value.IndexOf("_xlfn.LET(", StringComparison.Ordinal);
        Assert.True(start >= 0 && start < excel);
        var calc = definition.Value[start..excel];
        var firstRead = calc.IndexOf("INDIRECT(", StringComparison.Ordinal);
        Assert.True(firstRead >= 0);
        var firstAddress = computedFirst ? "R1C8" : "R1C10";
        Assert.StartsWith($"INDIRECT(\"{firstAddress}\",FALSE())", calc[firstRead..], StringComparison.Ordinal);
        Assert.Equal(2, definition.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length);
    }

    [Theory]
    [InlineData("IFNA(IF(PHI([.$H$1])>[.$I$1];2;1);2)", "_xlfn.IFNA(IF(", false)]
    [InlineData("IF(IFNA(AND(PHI([.$H$1])>[.$I$1];[.$J$1]);TRUE());2;1)", "_xlfn.IFNA(AND(", false)]
    [InlineData("IF(IFNA(PHI([.$H$1])>[.$I$1];NOT(GAUSS([.$J$1])>0.25));2;1)", "_xlfn.IFNA(", true)]
    public async Task NamedCallerIfNaKeepsTheSelectiveFallbackInBothCalculations(string position, string nativeFallback, bool guardedFallback)
    {
        using var input = ComputedSelector(position);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        var pieces = definition.Value.Split("_xlfn.LET(", StringSplitOptions.None);
        Assert.Equal(2, pieces.Length);
        Assert.Contains(nativeFallback, pieces[0], StringComparison.Ordinal);
        Assert.Contains("_xlfn.IFNA(", pieces[1], StringComparison.Ordinal);
        if (guardedFallback) { Assert.Contains("IF(ISNA(", pieces[1], StringComparison.Ordinal); }
    }

    [Fact]
    public async Task NamedCallerPositionKeepsCaseSensitiveCellEquality()
    {
        using var input = ComputedSelector("IF([.$H$1]=[.$I$1];STANDARDIZE([.$J$1];4;1);STANDARDIZE([.$K$1];4;1))");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        const string left = "INDIRECT(\"R1C8\",FALSE())";
        const string right = "INDIRECT(\"R1C9\",FALSE())";
        Assert.Contains($"IF(ISTEXT({left})*ISTEXT({right}),EXACT({left},{right}),{left}={right})", definition.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedCallerDistributionPositionRetainsCumulativeDefaults()
    {
        using var input = ComputedSelector("NORMDIST([.$H$1];0;1)+NORMDIST([.$I$1];0;1;)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        Assert.Contains("_xlfn.NORM.DIST(INDIRECT(\"R1C8\",FALSE()),0,1,TRUE())"
            + "+_xlfn.NORM.DIST(INDIRECT(\"R1C9\",FALSE()),0,1,FALSE())", definition.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("LEGACY.NORMSDIST([.$H$1])", "NORM.S.DIST", ",TRUE()")]
    [InlineData("COM.MICROSOFT.NORM.S.DIST([.$H$1];[.$I$1])", "NORM.S.DIST", ",INDIRECT(\"R1C9\",FALSE())")]
    [InlineData("COM.MICROSOFT.NORM.S.DIST([.$H$1];)", "NORM.S.DIST", ",FALSE()")]
    [InlineData("LEGACY.NORMSINV([.$H$1])", "NORM.S.INV", "")]
    [InlineData("COM.MICROSOFT.NORM.S.INV([.$H$1])", "NORM.S.INV", "")]
    [InlineData("COM.MICROSOFT.NORM.DIST([.$H$1];0;1;[.$I$1])", "NORM.DIST", ",0,1,INDIRECT(\"R1C9\",FALSE())")]
    public async Task NamedCallerNormalAliasesKeepTheirArguments(string source, string function, string arguments)
    {
        using var input = ComputedSelector(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        Assert.Contains($"_xlfn.{function}(INDIRECT(\"R1C8\",FALSE()){arguments})", definition.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PHI([.$H$1])", "_xlfn.NORM.S.DIST(")]
    [InlineData("GAUSS([.$H$1])", "_xlfn.ERF.PRECISE(")]
    [InlineData("ERF([.$H$1])", "_xlfn.ERF.PRECISE(")]
    [InlineData("ERF([.$H$1];)", "_xlfn.ERF.PRECISE(")]
    [InlineData("COM.MICROSOFT.ERF.PRECISE([.$H$1])", "_xlfn.ERF.PRECISE(")]
    [InlineData("ERFC([.$H$1])", "_xlfn.ERFC.PRECISE(")]
    [InlineData("COM.MICROSOFT.ERFC.PRECISE([.$H$1])", "_xlfn.ERFC.PRECISE(")]
    [InlineData("ERF([.$H$1];[.$I$1])", "SUMPRODUCT({")]
    [InlineData("ERF(;[.$I$1])", "SQRT(-1)")]
    public async Task NamedCallerNormalAndErrorFunctionPositionsStayLive(string source, string calculation)
    {
        using var input = ComputedSelector($"1+2*MIN(MAX(0;SIGN({source}-[.$J$1]));0.75)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        var excel = definition.Value.IndexOf("_xlfn.LET(", StringComparison.Ordinal);
        Assert.True(excel > 0);
        Assert.Contains(calculation, definition.Value[..excel], StringComparison.Ordinal);
        Assert.InRange(definition.Value.Length, 1, 8192);
    }

    [Fact]
    public async Task NamedCallerInversePositionPreservesTheScaledFallback()
    {
        using var input = ComputedSelector("1.5+ABS(COM.MICROSOFT.NORM.INV([.$H$1];[.$I$1]+0;[.$J$1]*1))");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        const string probability = "INDIRECT(\"R1C8\",FALSE())";
        const string mean = "(INDIRECT(\"R1C9\",FALSE())+0)";
        const string deviation = "(INDIRECT(\"R1C10\",FALSE())*1)";
        Assert.Contains($"_xlfn.NORM.INV({probability},{mean}/{deviation},1)*{deviation}", definition.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedCallerLognormalPositionKeepsOmittedAndEmptyOperands()
    {
        using var input = ComputedSelector("LOGNORMDIST([.$H$1])+LOGNORMDIST([.$I$1];;[.$J$1];)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        Assert.Contains("_xlfn.LOGNORM.DIST(INDIRECT(\"R1C8\",FALSE()),0,1,TRUE())", definition.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.LOGNORM.DIST(INDIRECT(\"R1C9\",FALSE()),0,INDIRECT(\"R1C10\",FALSE()),FALSE())", definition.Value, StringComparison.Ordinal);
        Assert.Contains("STANDARDIZE(LN(INDIRECT(\"R1C9\",FALSE())),0,1)", definition.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedCallerLognormalInverseKeepsOmittedAndEmptyOperands()
    {
        using var input = ComputedSelector("LOGINV([.$H$1])+COM.MICROSOFT.LOGNORM.INV([.$I$1];[.$J$1];)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        Assert.Contains("_xlfn.LOGNORM.INV(INDIRECT(\"R1C8\",FALSE()),0,1)", definition.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.LOGNORM.INV(INDIRECT(\"R1C9\",FALSE()),INDIRECT(\"R1C10\",FALSE()),0)", definition.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("EXPONDIST([.$H$1];[.$I$1])", "EXPON.DIST", "TRUE()", "_xlfn.GAMMA.DIST(")]
    [InlineData("COM.MICROSOFT.EXPON.DIST([.$H$1];[.$I$1];)", "EXPON.DIST", "FALSE()", "EXP(LN(")]
    [InlineData("WEIBULL([.$H$1];[.$I$1];[.$J$1];[.$K$1])", "WEIBULL.DIST", "INDIRECT(\"R1C11\",FALSE())", "_xlfn.GAMMA.DIST(")]
    [InlineData("COM.MICROSOFT.WEIBULL.DIST([.$H$1];[.$I$1];[.$J$1];)", "WEIBULL.DIST", "FALSE()", "ATANH(")]
    public async Task NamedCallerDistributionTailsKeepTheLiveSelector(string source, string function, string flag, string calculation)
    {
        using var input = ComputedSelector(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        Assert.Contains($"_xlfn.{function}(IFERROR(SIGN(", definition.Value, StringComparison.Ordinal);
        Assert.Contains($",{flag})", definition.Value, StringComparison.Ordinal);
        Assert.Contains(calculation, definition.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.LET(", definition.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[.$S$1]", "Data_Bank", "INDIRECT(\"$S$1\")")]
    [InlineData("[.$S1]", "Data_Bank", "INDIRECT(\"RC19\",0)")]
    [InlineData("[.$S2]", "Data_Bank", "IF(ISREF(OFFSET(INDIRECT(\"RC19\",0),1,0)),OFFSET(INDIRECT(\"RC19\",0),1,0),INDIRECT(\"\"))")]
    [InlineData("[.$S$1]", "[.$A$1:.$B$4]", "INDIRECT(\"$A$1:$B$4\")")]
    public async Task LongNamedCallerPositionsKeepFixedAndRelativeAddresses(string divisor, string firstArea, string reference)
    {
        using var input = ComputedSelector($"1+2*MIN(({ConditionalDistribution})/{divisor};0.75)", firstArea);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        Assert.Single(workbook.Descendants(S + "sheet"));
        var definition = Assert.Single(workbook.Descendants(S + "definedName"), item => (string?)item.Attribute("name") == "Selected_Area");
        Assert.InRange(definition.Value.Length, 1, 8192);
        Assert.Contains("INDIRECT(\"$O$1\")", definition.Value, StringComparison.Ordinal);
        Assert.Contains(reference, definition.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.LET(", definition.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedCallerPositionsAboveTheBoundAfterCompactionReportFormatLimit()
    {
        var padding = string.Concat(Enumerable.Repeat("+0", 300));
        using var input = ComputedSelector($"1+2*MIN(({ConditionalDistribution})/[.$S$1];0.75){padding}");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, failure.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, Assert.Single(sink.Diagnostics).Code);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task AnUnqualifiedCallerPositionKeepsItsStrictDiagnostic()
    {
        using var input = ComputedSelector("POISSON([.$H$1];1;1)");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("depends on its caller", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private static MemoryStream ComputedSelector(string position) => ComputedSelector(position, "Data_Bank");

    private static MemoryStream ComputedSelector(string position, string firstArea, string additionalCells = "") => SpreadsheetStyleTests.Package("", "", $"""
        <table:calculation-settings table:use-regular-expressions="false"/>
        <table:table table:name="Data"><table:table-row>
          <table:table-cell table:formula="of:=DGET(Selected_Area;2;[.F1:.F2])"/>
          {additionalCells}
        </table:table-row></table:table>
        <table:named-expressions>
          <table:named-expression table:name="Selected_Area" table:expression="of:=CHOOSE({position};{firstArea};Other_Bank)" table:base-cell-address="$Data.$A$1"/>
          <table:named-range table:name="Data_Bank" table:cell-range-address="$Data.$A$1:.$B$4"/>
          <table:named-range table:name="Other_Bank" table:cell-range-address="$Data.$C$1:.$D$4"/>
        </table:named-expressions>
        """);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NamedSelectorsPreserveForwardAliasesAndTheDefinitionBaseScope(bool explicitBase)
    {
        var basis = explicitBase ? " table:base-cell-address=\"$Data.$A$1\"" : "";
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data">
              <table:table-row><table:table-cell table:formula="of:=DGET(Selected_Alias;2;[.F1:.F2])"/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="Data_Bank" table:cell-range-address="$Data.$H$1:.$I$3"/>
                <table:named-range table:name="Choice_Key" table:cell-range-address="$Data.$J$1"/>
              </table:named-expressions>
            </table:table>
            <table:named-expressions>
              <table:named-expression table:name="Selected_Alias" table:expression="of:=Selected_Area"/>
              <table:named-expression table:name="Selected_Area" table:expression="of:=CHOOSE(Choice_Key;Data_Bank;Other_Bank)"{basis}/>
              <table:named-range table:name="Data_Bank" table:cell-range-address="$Data.$A$1:.$B$4"/>
              <table:named-range table:name="Choice_Key" table:cell-range-address="$Data.$K$1"/>
              <table:named-range table:name="Other_Bank" table:cell-range-address="$Data.$C$1:.$D$4"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml").Descendants(S + "definedName");
        var selector = Assert.Single(names, name => (string?)name.Attribute("name") == "Selected_Area");
        Assert.Contains("'Data'!Choice_Key", selector.Value, StringComparison.Ordinal);
        Assert.EndsWith(",'Data'!Data_Bank,Other_Bank)", selector.Value, StringComparison.Ordinal);
        Assert.Equal("Selected_Area", Assert.Single(names, name => (string?)name.Attribute("name") == "Selected_Alias").Value);
        Assert.Contains("ISREF(Selected_Alias)", Assert.Single(SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f"))).Value,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("Selected_Area")]
    public async Task NamedSelectionOfAScalarOrCyclicBranchSuppliesNoDatabaseRange(string branch)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DGET(Selected_Area;2;[.F1:.F2])"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="Selected_Area" table:expression="of:=IF([.$J$1];Branch_Value;Other_Bank)" table:base-cell-address="$Data.$A$1"/>
              <table:named-expression table:name="Branch_Value" table:expression="of:={branch}"/>
              <table:named-range table:name="Other_Bank" table:cell-range-address="$Data.$C$1:.$D$4"/>
            </table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Contains("fixed cell range in its visible scope", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DatabaseReferenceChoiceCanUseAQualifiedWorkbookRangeAndLiveComparison()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data">
              <table:table-row><table:table-cell table:formula="of:=DAVERAGE(IF([.H1]=1;'Other_Data'.Data_Bank;[.D1:.E4]);2;[.F1:.F2])"/></table:table-row>
              <table:named-expressions><table:named-range table:name="Data_Bank" table:cell-range-address="$Data.$B$1"/></table:named-expressions>
            </table:table>
            <table:table table:name="Other_Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions><table:named-range table:name="Data_Bank" table:cell-range-address="$Data.$B$1:.$C$4"/></table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var alias = Assert.Single(workbook.Descendants(S + "definedName"), name => (string?)name.Attribute("hidden") == "1");
        Assert.Equal("1", (string?)alias.Attribute("localSheetId"));
        Assert.Equal("Data_Bank", alias.Value);
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f"))).Value;
        Assert.Contains("'Other_Data'!" + (string?)alias.Attribute("name") + ",D1:E4)", formula, StringComparison.Ordinal);
        Assert.Contains("ISREF(IF(", formula, StringComparison.Ordinal);
        Assert.Contains("H1", formula, StringComparison.Ordinal);
        Assert.InRange(formula.Length, 1, 8192);
    }

    [Fact]
    public async Task DatabaseCriteriaCanSelectAnIndexAreaAndKeepAnExplicitErrorBranch()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false" table:use-wildcards="true"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DCOUNT([.B1:.C4];2;IF([.K1];INDEX([.F1:.F2]~[.H1:.H3];0;0;[.J1]);NA()))"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f"))).Value;
        Assert.Contains("F1:F2,H1:H3", formula, StringComparison.Ordinal);
        Assert.Contains("J1", formula, StringComparison.Ordinal);
        Assert.Matches(@"ISREF\(IF\([^,]+,INDEX\(.+?\),NA\(\)\)\)", formula);
    }

    [Fact]
    public async Task OffsetAnchorUsesWorkbookFallbackOnAnUnshadowedWorksheet()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data">
              <table:table-row><table:table-cell table:formula="of:=DGET(OFFSET('Neutral'.Data_Window;0;0);2;[.F1:.F2])"/></table:table-row>
              <table:named-expressions><table:named-range table:name="Data_Window" table:cell-range-address="$Data.$B$1"/></table:named-expressions>
            </table:table>
            <table:table table:name="Neutral"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="Data_Window" table:expression="of:=OFFSET([$Data.$B$1];0;0;[$Data.$H$1];2)"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var alias = Assert.Single(workbook.Descendants(S + "definedName"), name => (string?)name.Attribute("hidden") == "1");
        Assert.Equal("1", (string?)alias.Attribute("localSheetId"));
        Assert.Equal("Data_Window", alias.Value);
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f"))).Value;
        Assert.Contains("'Neutral'!" + (string?)alias.Attribute("name"), formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DatabaseOperandCanUseInlineOffsetAndAnAliasOfAComputedCriteriaRange()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DGET(OFFSET(Data_Core;0;0);2;Query_Alias)"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Data_Core" table:cell-range-address="$Data.$B$1:.$C$4"/>
              <table:named-expression table:name="Query_Window" table:expression="of:=(OFFSET([$Data.$F$1];0;0;[$Data.$H$1];1))"/>
              <table:named-expression table:name="Query_Alias" table:expression="of:=(Query_Window)"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f"))).Value;
        Assert.Contains("ISREF(OFFSET(Data_Core,0,0))", formula, StringComparison.Ordinal);
        Assert.Contains("(ROWS(Query_Alias)-1)*COLUMNS(Query_Alias)", formula, StringComparison.Ordinal);
        var definitions = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml").Descendants(S + "definedName");
        Assert.Contains(definitions, name => (string?)name.Attribute("name") == "Query_Alias" && name.Value == "Query_Window");
        Assert.Contains(definitions, name => (string?)name.Attribute("name") == "Query_Window" && name.Value.StartsWith("(OFFSET(", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HeaderOnlyCriteriaSupplyNoConditions()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DCOUNT([.B1:.C4];;[.F1:.G1])"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f"))).Value;
        Assert.Contains("_xlfn.VSTACK(", formula, StringComparison.Ordinal);
        Assert.Contains("_xlfn.SEQUENCE(1,COLUMNS(", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExpressionUsingOffsetInArithmeticDoesNotDeclareAReference()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DGET(Computed_Value;2;[.F1:.F2])"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="Computed_Value" table:expression="of:=OFFSET([$Data.$B$1];0;0;3;2)+SUM(0)"/>
            </table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("fixed cell range in its visible scope", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedFieldChecksTheLiveShapeAndCountsOnlyAnIdenticalRectangle()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DCOUNT(Data_Bank;Field_Bank;Query_Bank)"/>
              <table:table-cell table:formula="of:=DGET(Data_Bank;Field_Bank;Query_Bank)"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Data_Bank" table:cell-range-address="$Data.$C$1:.$D$4"/>
              <table:named-range table:name="Field_Bank" table:cell-range-address="$Data.$C$1:.$D$4"/>
              <table:named-range table:name="Query_Bank" table:cell-range-address="$Data.$F$1:.$F$2"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f")).Select(f => f.Value).ToArray();
        Assert.Equal(2, formula.Length);
        Assert.All(formula, body => Assert.Contains("ROWS(Field_Bank)=1,COLUMNS(Field_Bank)=1", body, StringComparison.Ordinal));
        Assert.Contains("_xlfn.SHEET(Data_Bank)=_xlfn.SHEET(Field_Bank)", formula[0], StringComparison.Ordinal);
        Assert.Contains("ROW(INDEX(Data_Bank,1,1))=ROW(INDEX(Field_Bank,1,1))", formula[0], StringComparison.Ordinal);
        Assert.Contains("COLUMN(INDEX(Data_Bank,1,1))=COLUMN(INDEX(Field_Bank,1,1))", formula[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedDatabaseAliasesKeepEveryLinkAndBindTheVisibleLeaf()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Report">
              <table:table-row><table:table-cell table:formula="of:=DGET(Data_Alias;2;Query_Alias)"/></table:table-row>
              <table:named-expressions>
                <table:named-expression table:name="Query_Alias" table:expression="of:=Query_Core" table:base-cell-address="$Report.$A$1"/>
                <table:named-range table:name="Query_Core" table:cell-range-address="$Report.$H$1"/>
                <table:named-range table:name="Data_Core" table:cell-range-address="$Report.$I$1"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Neutral"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="Data_Alias" table:expression="of:=(Data_Link)"/>
              <table:named-expression table:name="Data_Link" table:expression="of:='Neutral'.Data_Core"/>
              <table:named-range table:name="Data_Core" table:cell-range-address="$Report.$C$1:.$D$4"/>
              <table:named-range table:name="Query_Core" table:cell-range-address="$Report.$F$1:.$F$2"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var names = workbook.Descendants(S + "definedName").ToLookup(name => (string?)name.Attribute("name"));
        Assert.Equal("Data_Link", Assert.Single(names["Data_Alias"]).Value);
        CheckWorkbookBinding("Data_Link", "Data_Core");
        CheckWorkbookBinding("Query_Alias", "Query_Core");
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f"))).Value;
        Assert.Contains("Data_Alias", formula, StringComparison.Ordinal);
        Assert.Contains("Query_Alias", formula, StringComparison.Ordinal);

        void CheckWorkbookBinding(string definition, string target)
        {
            var qualified = Assert.Single(names[definition]).Value;
            Assert.StartsWith("'Neutral'!", qualified, StringComparison.Ordinal);
            var helper = Assert.Single(names[qualified["'Neutral'!".Length..]]);
            Assert.Equal("1", (string?)helper.Attribute("localSheetId"));
            Assert.Equal("1", (string?)helper.Attribute("hidden"));
            Assert.Equal(target, helper.Value);
        }
    }

    [Fact]
    public async Task CyclicDatabaseAliasesHaveNoFixedGeometry()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Report"><table:table-row>
              <table:table-cell table:formula="of:=DGET(Data_Alias;2;[.F1:.F2])"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="Data_Alias" table:expression="of:=Data_Link"/>
              <table:named-expression table:name="Data_Link" table:expression="of:=Data_Alias"/>
            </table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("fixed cell range in its visible scope", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AbsoluteNamedExpressionsSupplyDatabaseAndCriteriaGeometry()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DGET(Data_Bank;2;Query_Bank)"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="Data_Bank" table:expression="of:=([$Data.$C$1:.$D$4])"/>
              <table:named-expression table:name="Query_Bank" table:expression="[$Data.$F$1:.$F$2]"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(package)).Element(S + "f")!.Value;
        Assert.Contains("Data_Bank", formula, StringComparison.Ordinal);
        Assert.Contains("Query_Bank", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuthoredDatabaseNamesKeepBothOperandsLiveAlongsideAutoFilter()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DGET(Data_Bank;2;Query_Bank)"/>
            </table:table-row></table:table>
            <table:database-ranges>
              <table:database-range table:name="Data_Bank" table:target-range-address="$Data.$C$1:.$D$4" table:display-filter-buttons="true"/>
              <table:database-range table:name="Query_Bank" table:target-range-address="$Data.$F$1:.$F$2"/>
            </table:database-ranges>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definitions = workbook.Descendants(S + "definedName").ToDictionary(name => (string)name.Attribute("name")!, name => name.Value);
        Assert.Equal("'Data'!$C$1:$D$4", definitions["Data_Bank"]);
        Assert.Equal("'Data'!$F$1:$F$2", definitions["Query_Bank"]);
        var sheet = SpreadsheetFormulaTests.Read(package, "xl/worksheets/sheet1.xml");
        Assert.Equal("C1:D4", (string?)Assert.Single(sheet.Descendants(S + "autoFilter")).Attribute("ref"));
        var formula = Assert.Single(sheet.Descendants(S + "f")).Value;
        Assert.Contains("Data_Bank", formula, StringComparison.Ordinal);
        Assert.Contains("Query_Bank", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DatabaseAliasCannotGiveFixedBoundsToCollidingScalarName()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DGET(Data_Bank;2;[.F1:.F2])" office:value-type="float" office:value="999"/>
            </table:table-row></table:table>
            <table:named-expressions><table:named-expression table:name="Data_Bank" table:expression="of:=2"/></table:named-expressions>
            <table:database-ranges>
              <table:database-range table:name="Data_Bank" table:target-range-address="$Data.$C$1:.$D$4"/>
            </table:database-ranges>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("fixed cell range in its visible scope", StringComparison.Ordinal));
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("collides with a native defined name", StringComparison.Ordinal));
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        Assert.Equal("2", Assert.Single(workbook.Descendants(S + "definedName")).Value);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(package));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
    }

    [Fact]
    public async Task QualifiedWorkbookRangeUsesOneHiddenAliasInTheUnshadowedWorksheet()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Report">
              <table:table-row>
                <table:table-cell table:formula="of:=DGET('Neutral'.Data_Bank;2;Query_Bank)"/>
                <table:table-cell table:formula="of:=DCOUNT('neutral'.DATA_BANK;'Neutral'.Data_Bank;Query_Bank)"/>
              </table:table-row>
              <table:named-expressions>
                <table:named-range table:name="Data_Bank" table:cell-range-address="$Report.$F$1:.$G$4"/>
                <table:named-range table:name="Query_Bank" table:cell-range-address="$Report.$J$1:.$J$2"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Neutral"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Data_Bank" table:cell-range-address="$Neutral.$A$1:.$B$4"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var alias = Assert.Single(workbook.Descendants(S + "definedName"), name => (string?)name.Attribute("hidden") == "1");
        var name = (string?)alias.Attribute("name");
        Assert.False(string.IsNullOrEmpty(name));
        Assert.Equal("1", (string?)alias.Attribute("localSheetId"));
        Assert.Equal("Data_Bank", alias.Value, ignoreCase: true);
        var formulas = SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f")).ToArray();
        Assert.Equal(2, formulas.Length);
        Assert.All(formulas, formula => Assert.Contains("'Neutral'!" + name, formula.Value, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Neutral")]
    [InlineData("Missing")]
    public async Task QualifiedScalarShadowOrMissingSheetCannotBorrowWorkbookRange(string qualifier)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Report"><table:table-row>
              <table:table-cell table:formula="of:=DGET('{qualifier}'.Data_Bank;2;[$Report.$J$1:.$J$2])" office:value-type="float" office:value="999"/>
            </table:table-row></table:table>
            <table:table table:name="Neutral">
              <table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions><table:named-expression table:name="Data_Bank" table:expression="of:=2"/></table:named-expressions>
            </table:table>
            <table:named-expressions><table:named-range table:name="Data_Bank" table:cell-range-address="$Report.$A$1:.$B$4"/></table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failed = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failed.Failure);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Contains("fixed cell range in its visible scope", diagnostic.Message, StringComparison.Ordinal);
    }
}
