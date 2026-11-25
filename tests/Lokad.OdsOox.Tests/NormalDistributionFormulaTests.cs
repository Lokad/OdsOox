using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class NormalDistributionFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("NORMDIST([.A2];0;1)", "A2", false)]
    [InlineData("NORMDIST(1;0;1;)", "_xlfn.NORM.S.DIST(", false)]
    [InlineData("NORMDIST(1E308;-1E308;1E308)", "IFERROR(", false)]
    [InlineData("NORMDIST(4E-299;0;1E-300;FALSE())", "EXP(", false)]
    [InlineData("NORMINV([.A2];1E308;3E307)", "_xlfn.NORM.S.INV(", false)]
    [InlineData("LEGACY.NORMSDIST(-8)", "_xlfn.NORM.S.DIST(", false)]
    [InlineData("LEGACY.NORMSINV(0.025)", "_xlfn.NORM.S.INV(", false)]
    [InlineData("COM.MICROSOFT.NORM.DIST(2;1;2;TRUE())", "_xlfn.NORM.S.DIST(", false)]
    [InlineData("COM.MICROSOFT.NORM.INV(0.95;1;2)", "_xlfn.NORM.S.INV(", false)]
    [InlineData("COM.MICROSOFT.NORM.S.DIST(0;FALSE())", "_xlfn.NORM.S.DIST(", false)]
    [InlineData("COM.MICROSOFT.NORM.S.INV(0.025)", "_xlfn.NORM.S.INV(", false)]
    [InlineData("STANDARDIZE(3;1;2)", "STANDARDIZE(", false)]
    [InlineData("NORMDIST([.A2:.D2];0;1)", "INDEX(", false)]
    [InlineData("NORMDIST(IF([.B2]>3;[.F2];[.A2]);0;1)", "F2", false)]
    [InlineData("SUMPRODUCT(NORMDIST([.A2:.E2];[.A3:.C3];1))", "_xlfn.SEQUENCE(", true)]
    [InlineData("LOGNORMDIST([.A2])", "LN(", false)]
    [InlineData("LOGNORMDIST([.A2];1)", "_xlfn.NORM.S.DIST(", false)]
    [InlineData("LOGNORMDIST([.A2];0;1;[.B2])", "B2", false)]
    [InlineData("LOGNORMDIST(1E-300;LN(1E-300)-40*2^-35;2^-35;FALSE())", "EXP(", false)]
    [InlineData("LOGINV([.A2])", "_xlfn.NORM.S.INV(", false)]
    [InlineData("COM.MICROSOFT.LOGNORM.INV([.A2])", "_xlfn.NORM.S.INV(", false)]
    [InlineData("COM.MICROSOFT.LOGNORM.DIST(0;0;1;TRUE())", "_xlfn.NORM.S.DIST(", false)]
    [InlineData("SUMPRODUCT(LOGNORMDIST([.A2:.E2];[.A3:.C3];1))", "_xlfn.SEQUENCE(", true)]
    [InlineData("CONFIDENCE([.A2];2;25)", "A2", false)]
    [InlineData("COM.MICROSOFT.CONFIDENCE.NORM(1E-300;2;25)", "_xlfn.NORM.S.INV(", false)]
    [InlineData("CONFIDENCE(2^-1022;1;1)", "LN(", false)]
    [InlineData("CONFIDENCE(0.05;1E308;100)", "SQRT(", false)]
    [InlineData("COM.MICROSOFT.CONFIDENCE.T(1-2^-53;1;2)", "TAN(", false)]
    [InlineData("COM.MICROSOFT.CONFIDENCE.T([.A2];1;25)", "_xlfn.T.INV.2T(", false)]
    [InlineData("COM.MICROSOFT.CONFIDENCE.T(2.5E-308;9E307;100001)", "SINH(", false)]
    [InlineData("COM.MICROSOFT.CONFIDENCE.T(2^-1022*2^-36;1E-300;2)", "LN(", false)]
    [InlineData("SUMPRODUCT(CONFIDENCE([.A2:.E2]/10;[.A3:.C3];25))", "_xlfn.SEQUENCE(", true)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.CONFIDENCE.T([.A2:.E2]/10;2;25))", "_xlfn.T.INV.2T(", true)]
    [InlineData("PHI([.A2])", "_xlfn.NORM.S.DIST(", false)]
    [InlineData("PHI(1E300)", "IF(ABS(", false)]
    [InlineData("GAUSS([.A2])", "_xlfn.ERF.PRECISE(", false)]
    [InlineData("GAUSS(IF([.B2]>3;[.F2];[.A2]))", "F2", false)]
    [InlineData("SUMPRODUCT(PHI([.A2:.E2]))", "_xlfn.NORM.S.DIST(", true)]
    [InlineData("SUMPRODUCT(GAUSS([.A2:.E2]))", "_xlfn.ERF.PRECISE(", true)]
    [InlineData("POISSON([.A2];[.B2])", "_xlfn.CHISQ.DIST.RT(", false)]
    [InlineData("COM.MICROSOFT.POISSON.DIST([.A2];1E16;FALSE())", "GAMMALN(", false)]
    [InlineData("POISSON(1000000000000;1000000000000;TRUE())", "_xlfn.ERFC.PRECISE(", false)]
    [InlineData("SUMPRODUCT(POISSON([.A2:.E2];[.A3:.C3];FALSE()))", "_xlfn.SEQUENCE(", true)]
    [InlineData("BINOMDIST([.A2];[.B2];[.C2];[.D2])", "_xlfn.BINOM.DIST(", false)]
    [InlineData("COM.MICROSOFT.BINOM.DIST(3-2^-51;8;0.25;FALSE())", "STANDARDIZE(", false)]
    [InlineData("BINOMDIST(2;8;;)", "_xlfn.BINOM.DIST(", false)]
    [InlineData("BINOM.DIST.RANGE([.B2];[.C2];[.A2])", "_xlfn.BINOM.DIST(", false)]
    [InlineData("BINOM.DIST.RANGE([.B2];[.C2];[.A2];[.D2])", "_xlfn.BINOM.DIST.RANGE(", false)]
    [InlineData("BINOM.DIST.RANGE(8;0.25;2;)", "#NUM!", false)]
    [InlineData("SUMPRODUCT(BINOMDIST([.A2:.E2];8;0.25;TRUE()))", "_xlfn.BINOM.DIST(", true)]
    [InlineData("SUMPRODUCT(BINOM.DIST.RANGE(15;0.25;[.A2:.E2];10))", "_xlfn.BINOM.DIST.RANGE(", true)]
    [InlineData("CRITBINOM([.A2];[.B2];[.C2])", "_xlfn.BINOM.INV(", false)]
    [InlineData("COM.MICROSOFT.BINOM.INV(100;0.25;1-2^-53)", "STANDARDIZE(", false)]
    [InlineData("SUMPRODUCT(CRITBINOM([.A2:.E2];0.25;0.6))", "_xlfn.BINOM.INV(", true)]
    [InlineData("NEGBINOMDIST([.A2];[.B2];[.C2])", "_xlfn.NEGBINOM.DIST(", false)]
    [InlineData("NEGBINOMDIST(-0.125;4;0.25)", "0*POWER(", false)]
    [InlineData("COM.MICROSOFT.NEGBINOM.DIST([.A2];[.B2];[.C2];[.D2])", "D2", false)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.NEGBINOM.DIST([.A2:.E2];5;0.25;TRUE()))", "_xlfn.NEGBINOM.DIST(", true)]
    [InlineData("HYPGEOMDIST([.A2];[.B2];[.C2];[.D2])", "_xlfn.HYPGEOM.DIST(", true)]
    [InlineData("HYPGEOMDIST(91;92;5*10^14;10^15;TRUE())", "MIN(1,SUMPRODUCT(EXP(MMULT(", true)]
    [InlineData("COM.MICROSOFT.HYPGEOM.DIST([.A2];[.B2];[.C2];[.D2];[.E2])", "E2", true)]
    [InlineData("HYPGEOMDIST(\"1\";\"4\";\"8\";\"20\";\"TRUE\")", "_xlfn.HYPGEOM.DIST(", true)]
    [InlineData("SUMPRODUCT(HYPGEOMDIST([.A2:.E2];8;5;20;TRUE()))", "_xlfn.MAP(", true)]
    [InlineData("WEIBULL([.A2];[.B2];[.C2];[.D2])", "D2", false)]
    [InlineData("COM.MICROSOFT.WEIBULL.DIST(1E300;0.0001;1E-300;TRUE())", "LN(", false)]
    [InlineData("WEIBULL(0;1-2^-53;3;FALSE())", "STANDARDIZE(", false)]
    [InlineData("SUMPRODUCT(WEIBULL([.A2:.E2];[.A3:.C3];4;FALSE()))", "_xlfn.SEQUENCE(", true)]
    [InlineData("EXPONDIST([.A2];[.B2])", "B2", false)]
    [InlineData("COM.MICROSOFT.EXPON.DIST(-1;3;[.C2])", "C2", false)]
    [InlineData("EXPONDIST(7.6E-298;1E300;FALSE())", "LN(", false)]
    [InlineData("SUMPRODUCT(EXPONDIST([.A2:.E2];[.A3:.C3]))", "_xlfn.SEQUENCE(", true)]
    [InlineData("GAMMA([.A2])", "_xlfn.GAMMA(", false)]
    [InlineData("GAMMA(-3+2^-51)", "STANDARDIZE(", false)]
    [InlineData("GAMMALN(2-2^-52)", "_xlfn.GAMMALN.PRECISE(", false)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.GAMMALN.PRECISE([.A2:.E2]))", "_xlfn.GAMMALN.PRECISE(", true)]
    [InlineData("GAMMADIST([.A2];[.B2];[.C2])", "_xlfn.ERFC.PRECISE(", false)]
    [InlineData("COM.MICROSOFT.GAMMA.DIST([.A2];[.B2];[.C2];[.D2])", "D2", false)]
    [InlineData("GAMMADIST(0;0.5;1;FALSE())", "#DIV/0!", false)]
    [InlineData("GAMMADIST(3E31;1E32;0.3;FALSE())", "134217729*", false)]
    [InlineData("SUMPRODUCT(GAMMADIST([.A2:.E2];[.A3:.C3];1))", "_xlfn.SEQUENCE(", true)]
    [InlineData("GAMMAINV([.A2]/10;[.B2];[.C2])", "_xlfn.GAMMA.INV(", false)]
    [InlineData("COM.MICROSOFT.GAMMA.INV(1-2^-53;1E-16;1)", "FACT(24)", false)]
    [InlineData("GAMMAINV(2.5E-308;8192;0.3)", "_xlfn.NORM.S.INV(", false)]
    [InlineData("GAMMAINV(1E-300;0.8;1E300)", "EXP(", false)]
    [InlineData("SUMPRODUCT(GAMMAINV([.A2:.E2]/10;1020+[.A2:.E2];0.3))", "_xlfn.SEQUENCE(", true)]
    [InlineData("CHISQDIST([.A2];[.B2])", "_xlfn.GAMMA.DIST(", false)]
    [InlineData("COM.MICROSOFT.CHISQ.DIST([.A2];[.B2];[.C2])", ">1E10)", false)]
    [InlineData("LEGACY.CHIDIST(10^12+10^7;10^12)", "_xlfn.CHISQ.DIST.RT(", false)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.CHISQ.DIST.RT([.A2:.E2];3-2^-51))", "_xlfn.ERFC.PRECISE(", true)]
    [InlineData("CHISQINV([.A2];[.B2])", "_xlfn.CHISQ.INV(", false)]
    [InlineData("LEGACY.CHIINV(1E-307;8192)", "_xlfn.CHISQ.INV.RT(", false)]
    [InlineData("COM.MICROSOFT.CHISQ.INV(1E-300;2)", "_xlfn.GAMMALN.PRECISE(", false)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.CHISQ.INV.RT([.A2:.E2]/64;[.B3]))", "_xlfn.NORM.S.INV(", true)]
    [InlineData("LEGACY.TDIST([.A2];[.B2];[.C2])", "_xlfn.T.DIST.RT(", false)]
    [InlineData("COM.MICROSOFT.T.DIST([.A2];1E308;0)", "ATANH(", false)]
    [InlineData("COM.MICROSOFT.T.DIST.RT(-25;1E20)", "SINH(", false)]
    [InlineData("COM.MICROSOFT.T.DIST.2T(2E307;1)", "ATAN(", false)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.T.DIST([.A2:.E2];16+[.B3:.F3];[.A4:.E4]))", "_xlfn.SEQUENCE(", true)]
    [InlineData("COM.MICROSOFT.T.DIST.RT([.A2];[.B2])+COM.MICROSOFT.T.DIST([.C2];[.B2];TRUE())", "_xlfn.T.DIST.RT(", false)]
    [InlineData("TINV([.A2];[.B2])", "_xlfn.T.INV.2T(", false)]
    [InlineData("COM.MICROSOFT.T.INV(0.5-2^-54;4)", "STANDARDIZE(", false)]
    [InlineData("COM.MICROSOFT.T.INV.2T(2.5E-308;16)", "SINH(", false)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.T.INV.2T([.A2:.E2]/64;12+[.A2:.E2]))", "_xlfn.NORM.S.INV(", true)]
    [InlineData("FDIST([.A2];[.B2];[.C2])", "SUMPRODUCT(", true)]
    [InlineData("FDIST(1.00001;10^9;10^9;0)", "_xlfn.GAMMALN.PRECISE(", false)]
    [InlineData("LEGACY.FDIST(9E307;2;1)", "SINH(", true)]
    [InlineData("COM.MICROSOFT.F.DIST(2;7;4;)", "SUMPRODUCT(", true)]
    [InlineData("COM.MICROSOFT.F.DIST.RT([.A2];[.B2]+1;[.C2])", "SUMPRODUCT(", true)]
    [InlineData("SUMPRODUCT(FDIST([.A1:.D1]/4;[.A1:.D1]+1;[.C1];1))", "_xlfn.WRAPROWS(", true)]
    [InlineData("FDIST([.A2];[.B2];[.C2];0)+COM.MICROSOFT.F.DIST([.A2];[.C2];[.B2];0)", "_xlfn.GAMMALN.PRECISE(", false)]
    [InlineData("FINV([.A2]/64;[.B2];[.C2])", "_xlfn.BETA.INV(", false)]
    [InlineData("LEGACY.FINV(2.5E-308;1;2)", "_xlfn.GAMMALN.PRECISE(", false)]
    [InlineData("COM.MICROSOFT.F.INV(0.125;1;1)", "TAN(", false)]
    [InlineData("COM.MICROSOFT.F.INV.RT([.A2];[.B2]+100000000;[.C2])", "_xlfn.GAMMA.INV(", false)]
    [InlineData("SUMPRODUCT(FINV([.A1:.D1]/64;[.A1:.D1]+1;8))", "_xlfn.LET(", true)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.F.INV.RT([.A1:.B2];[.D1:.E2];[.F1:.G2]))", "STANDARDIZE(", true)]
    [InlineData("BETADIST(0.75;3;4)", "SUMPRODUCT(", true)]
    [InlineData("BETADIST(1E154;1E308;1E308;-9E307;9E307;0)", "134217729*", false)]
    [InlineData("COM.MICROSOFT.BETA.DIST([.A1]/8;[.B1];[.C1];[.E1];[.F1];[.D1])", "CHOOSE(", true)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.BETA.DIST([.A10:.B11];[.D10:.E11];4;[.F10:.G11];0;1))", "_xlfn.WRAPROWS(", true)]
    [InlineData("BETADIST(0.4;2;3;0;1;)", "_xlfn.GAMMALN.PRECISE(", false)]
    [InlineData("BETADIST(-2.5E-308;3;1E-100;-9E307;0;1)", "0.5772156649015329", true)]
    [InlineData("BETAINV(2.5E-308;8192;128)", "_xlfn.SEQUENCE(", true)]
    [InlineData("COM.MICROSOFT.BETA.INV([.A2]/8;[.B2];[.C2];-3;4)", "_xlfn.BETA.INV(", true)]
    [InlineData("BETAINV(1E-100;2;1E-100)", "1E-12", true)]
    [InlineData("BETAINV(1-2^-53;1;1E308;0;8E307)", "STANDARDIZE(1,EXP(", true)]
    [InlineData("COM.MICROSOFT.BETA.INV(2.5E-308;1E308;1;-8E307;0)", "STANDARDIZE(1,EXP(", true)]
    [InlineData("ERF([.A2];)", "_xlfn.ERF.PRECISE(", false)]
    [InlineData("ERF(1;1+2^-52)", "EXP(-(", false)]
    [InlineData("ERF(1E-307;1.1E-307)", "*2^512", false)]
    [InlineData("ERF(;[.A2])", "#NUM!", false)]
    [InlineData("ERFC([.A2])", "_xlfn.ERFC.PRECISE(", false)]
    [InlineData("SUMPRODUCT(COM.MICROSOFT.ERF.PRECISE([.A2:.E2]))", "_xlfn.ERF.PRECISE(", true)]
    [InlineData("COM.MICROSOFT.ERFC.PRECISE([.A2])", "A2", false)]
    [InlineData("SUMPRODUCT(ERF([.A2:.E2];[.A3:.C3]))", "_xlfn.SEQUENCE(", true)]
    [InlineData("FISHER([.A2])", "ATANH(", false)]
    [InlineData("SUMPRODUCT(FISHERINV([.A2:.E2]))", "TANH(", true)]
    [InlineData("FISHERINV(FISHER([.A2]))", "ATANH(", false)]
    public async Task DistributionFormulasRetainLiveArgumentsAndSavedCaches(string source, string expected, bool array)
    {
        using var input = Input(Cell("of:=" + source, "float", "123"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("123", cell.Element(S + "v")?.Value);
        Assert.Equal(array ? "array" : null, (string?)formula.Attribute("t"));
        Assert.Contains(expected, formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public Task BetaInverseArrayFitsOneLetScopeAndStaysWithinExcelSaveLength()
        => AssertBetaInverseFitsExcelSaveLength(
            "of:=SUMPRODUCT(BETAINV([.A2:.D2]*1E-54;[.A2:.D2]/12;[.B2];0;9E307))", 52);

    [Fact]
    public Task BetaInverseScalarFitsOneLetScopeAndStaysWithinExcelSaveLength()
        => AssertBetaInverseFitsExcelSaveLength("of:=BETAINV([.A2]/8;[.B2];[.C2];-3;4)", 58);

    private static async Task AssertBetaInverseFitsExcelSaveLength(string source, int excelSaveExpansion)
    {
        using var input = Input(Cell(source, "float", "123"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        const string letOpen = "_xlfn.LET(";
        Assert.StartsWith(letOpen, formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(letOpen, formula.Value[letOpen.Length..], StringComparison.Ordinal);
        Assert.InRange(formula.Value.Length, 1, 8192 - excelSaveExpansion);
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("123", cell.Element(S + "v")?.Value);
    }

    [Fact]
    public async Task ErrorFunctionsShareBindingsWithTheirConsumer()
    {
        using var input = Input(Cell("of:=SUM(ERF([.A2];[.B2]);ERFC(0))", "float", "123"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Assert.Single(Cells(zip)).Element(S + "f"));
        Assert.StartsWith("_xlfn.LET(", formula.Value, StringComparison.Ordinal);
        Assert.Contains(",SUM(", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChiSquareTailsShareBindingsInArithmetic()
    {
        using var input = Input(Cell("of:=CHISQDIST(3;4)+LEGACY.CHIDIST(3;4)", "float", "123"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Assert.Single(Cells(zip)).Element(S + "f"));
        const string letOpen = "_xlfn.LET(";
        Assert.StartsWith(letOpen, formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(letOpen, formula.Value[letOpen.Length..], StringComparison.Ordinal);
        Assert.Contains("_xlfn.CHISQ.DIST.RT(", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChiSquareInversesShareBindingsInArithmetic()
    {
        using var input = Input(Cell("of:=CHISQINV([.A2]/64;[.B2])+LEGACY.CHIINV([.A2]/64;[.B2])", "float", "123"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Assert.Single(Cells(zip)).Element(S + "f"));
        const string letOpen = "_xlfn.LET(";
        Assert.StartsWith(letOpen, formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(letOpen, formula.Value[letOpen.Length..], StringComparison.Ordinal);
        Assert.Contains("_xlfn.CHISQ.INV.RT(", formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NORMDIST(1;0)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.NORM.DIST(1;0;1)", ConversionFailure.InvalidInput)]
    [InlineData("LEGACY.NORMSDIST()", ConversionFailure.InvalidInput)]
    [InlineData("NORMSDIST(1)", ConversionFailure.UnsupportedContent)]
    [InlineData("LOGNORMDIST()", ConversionFailure.InvalidInput)]
    [InlineData("LOGINV(0.5;0;1;TRUE())", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.LOGNORM.DIST(1;0;1)", ConversionFailure.InvalidInput)]
    [InlineData("CONFIDENCE(0.05;1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.CONFIDENCE.T(0.05;1;25;TRUE())", ConversionFailure.InvalidInput)]
    [InlineData("CONFIDENCE.T(0.05;1;25)", ConversionFailure.UnsupportedContent)]
    [InlineData("PHI()", ConversionFailure.InvalidInput)]
    [InlineData("GAUSS(0;1)", ConversionFailure.InvalidInput)]
    [InlineData("POISSON(0)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.POISSON.DIST(0;1)", ConversionFailure.InvalidInput)]
    [InlineData("BINOMDIST(2;8;0.25)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.BINOM.DIST(2;8;0.25;TRUE();0)", ConversionFailure.InvalidInput)]
    [InlineData("BINOM.DIST.RANGE(8;0.25)", ConversionFailure.InvalidInput)]
    [InlineData("BINOM.DIST.RANGE(8;0.25;2;3;4)", ConversionFailure.InvalidInput)]
    [InlineData("CRITBINOM(8;0.25)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.BINOM.INV(8;0.25;0.5;0)", ConversionFailure.InvalidInput)]
    [InlineData("NEGBINOMDIST(8;5;0.25;TRUE())", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.NEGBINOM.DIST(8;5;0.25)", ConversionFailure.InvalidInput)]
    [InlineData("HYPGEOMDIST(1;4;8)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.HYPGEOM.DIST(1;4;8;20)", ConversionFailure.InvalidInput)]
    [InlineData("HYPGEOMDIST(1;4;8;20;TRUE();0)", ConversionFailure.InvalidInput)]
    [InlineData("WEIBULL(1;2;3)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.WEIBULL.DIST(1;2;3;TRUE();4)", ConversionFailure.InvalidInput)]
    [InlineData("EXPONDIST(1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.EXPON.DIST(1;2)", ConversionFailure.InvalidInput)]
    [InlineData("GAMMA()", ConversionFailure.InvalidInput)]
    [InlineData("GAMMALN(1;2)", ConversionFailure.InvalidInput)]
    [InlineData("GAMMADIST(1;2)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.GAMMA.DIST(1;2;3)", ConversionFailure.InvalidInput)]
    [InlineData("GAMMAINV(0.5;2)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.GAMMA.INV(0.5;2;3;4)", ConversionFailure.InvalidInput)]
    [InlineData("GAMMA.INV(0.5;2;3)", ConversionFailure.UnsupportedContent)]
    [InlineData("CHISQDIST(1;2;TRUE();0)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.CHISQ.DIST(1;2)", ConversionFailure.InvalidInput)]
    [InlineData("LEGACY.CHIDIST(1;2;0)", ConversionFailure.InvalidInput)]
    [InlineData("CHISQINV(0.5)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.CHISQ.INV.RT(0.5;3;0)", ConversionFailure.InvalidInput)]
    [InlineData("CHISQ.INV(0.5;3)", ConversionFailure.UnsupportedContent)]
    [InlineData("LEGACY.TDIST(2;3)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.T.DIST.RT(2;3;1)", ConversionFailure.InvalidInput)]
    [InlineData("TDIST(2;3;1)", ConversionFailure.UnsupportedContent)]
    [InlineData("TINV(0.5)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.T.INV(0.5;3;1)", ConversionFailure.InvalidInput)]
    [InlineData("T.INV.2T(0.5;3)", ConversionFailure.UnsupportedContent)]
    [InlineData("FDIST(0.5;3)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.F.DIST.RT(0.5;3;4;1)", ConversionFailure.InvalidInput)]
    [InlineData("F.DIST(0.5;3;4;1)", ConversionFailure.UnsupportedContent)]
    [InlineData("FINV(0.5;3)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.F.INV.RT(0.5;3;4;1)", ConversionFailure.InvalidInput)]
    [InlineData("F.INV(0.5;3;4)", ConversionFailure.UnsupportedContent)]
    [InlineData("BETADIST(0.5;3)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.BETA.DIST(0.5;3;4)", ConversionFailure.InvalidInput)]
    [InlineData("BETA.DIST(0.5;3;4;1)", ConversionFailure.UnsupportedContent)]
    [InlineData("ERF()", ConversionFailure.InvalidInput)]
    [InlineData("ERFC(1;2)", ConversionFailure.InvalidInput)]
    [InlineData("ERF.PRECISE(1)", ConversionFailure.UnsupportedContent)]
    [InlineData("FISHER()", ConversionFailure.InvalidInput)]
    [InlineData("FISHERINV(0;1)", ConversionFailure.InvalidInput)]
    [InlineData("FISHER.INV(1)", ConversionFailure.UnsupportedContent)]
    public async Task InvalidAritiesAndUnknownSourceSpellingAreDiagnosed(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "123"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}
