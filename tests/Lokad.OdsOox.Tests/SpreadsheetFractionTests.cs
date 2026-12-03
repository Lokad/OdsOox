using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFractionTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string FractionExtension = "xmlns:loext=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\" ";
    private const string TwoDigitFraction = "number:max-denominator-value=\"99\" number:min-numerator-digits=\"2\" number:min-denominator-digits=\"2\" ";

    [Theory]
    [InlineData("number:denominator-value=\"8\"", "?/8")]
    [InlineData("number:min-integer-digits=\"0\" number:denominator-value=\"8\"", "# ?/8")]
    [InlineData("number:min-integer-digits=\"1\" number:denominator-value=\"+00032768\"", "0 ?/32768")]
    [InlineData("number:min-integer-digits=\"4\" number:grouping=\" true \" number:denominator-value=\"16\"", "#,0,000 ?/16")]
    [InlineData(FractionExtension + "number:min-integer-digits=\"0\" number:denominator-value=\"32\" number:min-numerator-digits=\"2\" loext:max-numerator-digits=\"2\"", "# ??/32")]
    [InlineData("number:min-integer-digits=\"0\" number:max-denominator-value=\"9\" number:min-denominator-digits=\"1\"", "# ?/?")]
    [InlineData("number:min-integer-digits=\"0\" number:max-denominator-value=\"99\" number:min-denominator-digits=\"1\"", "# ?/#?")]
    [InlineData("number:min-integer-digits=\"0\" number:min-numerator-digits=\"2\" number:max-denominator-value=\"99\" number:min-denominator-digits=\"2\"", "# ??/??")]
    [InlineData(FractionExtension + TwoDigitFraction + "loext:max-numerator-digits=\"3\"", "#??/??")]
    [InlineData("number:min-numerator-digits=\"0\" number:max-denominator-value=\"99\" number:min-denominator-digits=\"0\"", "#/##")]
    [InlineData("number:grouping=\"true\" number:denominator-value=\"8\"", "?/8")]
    [InlineData("number:denominator-value=\"8\" number:max-denominator-value=\"9999999999999999999999999999999999999999999\"", "?/8")]
    [InlineData("number:max-denominator-value=\"999999999999999999999999999999\"", "?/##############################")]
    public async Task FractionPicturesKeepTheirExactNumbersAndIndependentDigitConstraints(string attributes, string expected)
    {
        using var input = Source(attributes); var bytes = await Convert(input, UnsupportedContentHandling.Strict, new());
        await Inspect(bytes, zip =>
        {
            var cell = Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").Single();
            Assert.Equal("1234.567890123456789", cell.Element(S + "v")?.Value); Assert.Equal("n", (string?)cell.Attribute("t")); Assert.Equal(expected, Code(zip, cell));
        });
    }

    [Theory]
    [InlineData(TwoDigitFraction + "loext:max-numerator-digits=\"2\"", "??/??")]
    [InlineData(TwoDigitFraction + "loext:zeros-numerator-digits=\"1\"", "?0/??")]
    [InlineData(TwoDigitFraction + "number:min-integer-digits=\"0\" loext:max-numerator-digits=\"2\" loext:zeros-numerator-digits=\"2\"", "# 00/??")]
    [InlineData("number:max-denominator-value=\"999\" number:min-numerator-digits=\"6\" number:min-denominator-digits=\"3\" loext:max-numerator-digits=\"6\" loext:zeros-numerator-digits=\"2\"", "????00/???")]
    public async Task ExtendedZeroNumeratorsKeepTheirAuthoredDigitsAndExactValues(string attributes, string expected)
    {
        using var source = Source(FractionExtension + attributes);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Inspect(await Convert(source, UnsupportedContentHandling.Strict, sink), zip =>
        {
            var cell = Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").Single();
            Assert.Equal("1234.567890123456789", cell.Element(S + "v")?.Value);
            Assert.Equal(expected, Code(zip, cell));
        });
        Assert.Empty(sink.Diagnostics);
    }

    [Fact]
    public async Task ZeroFilledWorksheetDenominatorRetainsTheEditablePictureWithOneDisplayLoss()
    {
        const string message = "Excel omits the fraction when it rounds to zero, even with a zero-filled denominator.";
        using var source = ZeroDenominatorSource("2", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
        Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);

        using var lossy = ZeroDenominatorSource("2", "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").ToArray();
            Assert.Collection(cells,
                cell =>
                {
                    Assert.Equal("0.75", cell.Element(S + "v")?.Value);
                    Assert.Equal("[$-409]# ??/00", Code(zip, cell));
                },
                cell =>
                {
                    Assert.Equal("A1*2", cell.Element(S + "f")?.Value);
                    Assert.Equal("1.5", cell.Element(S + "v")?.Value);
                    Assert.Equal("[$-409]# ??/00", Code(zip, cell));
                });
        });
        Assert.Equal(message, Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData("1", "", "[$-409]# ??/??")]
    [InlineData("2", "<number:text> ft</number:text>", "[$-409]# ??/??\" ft\"")]
    public async Task PartialAndCompoundDenominatorPicturesKeepTheExistingFallback(string zeros, string suffix, string expected)
    {
        using var strict = ZeroDenominatorSource(zeros, suffix);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new()));
        Assert.Contains("zeros-denominator-digits", error.Diagnostic.Message, StringComparison.Ordinal);

        using var lossy = ZeroDenominatorSource(zeros, suffix);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), zip =>
        {
            var cell = Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").First();
            Assert.Equal(expected, Code(zip, cell));
        });
        Assert.Collection(sink.Diagnostics,
            first => Assert.Contains("zeros-denominator-digits", first.Message, StringComparison.Ordinal),
            second => Assert.Contains("max-numerator-digits", second.Message, StringComparison.Ordinal));
    }

    private static MemoryStream ZeroDenominatorSource(string zeros, string suffix)
    {
        var styles = "<office:automatic-styles><number:number-style style:name=\"N\" number:language=\"en\" number:country=\"US\">"
            + "<number:fraction " + FractionExtension + $"loext:zeros-denominator-digits=\"{zeros}\""
            + " loext:max-numerator-digits=\"2\" number:min-integer-digits=\"0\" " + TwoDigitFraction + "/>"
            + suffix + "</number:number-style><style:style style:name=\"C\" style:family=\"table-cell\" style:data-style-name=\"N\"/>"
            + "</office:automatic-styles>";
        var row = SpreadsheetConditionalTests.Row("",
            SpreadsheetConditionalTests.Cell("""table:style-name="C" office:value-type="float" office:value="0.75" """)
            + SpreadsheetConditionalTests.Cell("""table:style-name="C" table:formula="of:=[.A1]*2" office:value-type="float" office:value="1.5" """));
        return SpreadsheetStyleTests.Package("", styles, SpreadsheetConditionalTests.Table("<table:table-column/>", row));
    }

    [Theory]
    [InlineData(TwoDigitFraction, "loext:zeros-denominator-digits=\"1\"", "zeros-denominator-digits")]
    [InlineData(TwoDigitFraction, "loext:zeros-numerator-digits=\"3\"", "zeros-numerator-digits")]
    [InlineData(TwoDigitFraction, "loext:max-numerator-digits=\"bad\"", "max-numerator-digits")]
    [InlineData(TwoDigitFraction, "loext:max-numerator-digits=\"31\"", "max-numerator-digits")]
    [InlineData(TwoDigitFraction, "loext:zeros-numerator-digits=\"bad\"", "zeros-numerator-digits")]
    [InlineData(TwoDigitFraction, "loext:zeros-numerator-digits=\"31\"", "zeros-numerator-digits")]
    [InlineData(TwoDigitFraction, "loext:zeros-numerator-digits=\"-1\"", "zeros-numerator-digits")]
    [InlineData(TwoDigitFraction + "number:denominator-value=\"16\" ", "loext:zeros-numerator-digits=\"1\"", "zeros-numerator-digits")]
    [InlineData("number:denominator-value=\"16\" number:min-numerator-digits=\"2\" ", "loext:max-numerator-digits=\"3\"", "max-numerator-digits")]
    [InlineData("number:max-denominator-value=\"9999\" number:min-numerator-digits=\"2\" number:min-denominator-digits=\"4\" ", "loext:zeros-numerator-digits=\"1\"", "zeros-numerator-digits")]
    [InlineData("number:max-denominator-value=\"9\" number:min-numerator-digits=\"2\" number:min-denominator-digits=\"1\" ", "loext:zeros-numerator-digits=\"1\"", "zeros-numerator-digits")]
    public async Task OtherExtendedFractionProfilesRetainTheirLossyFallback(string standard, string extension, string attribute)
    {
        using var strict = Source(FractionExtension + standard + extension);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Unsupported XML attribute.", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains(attribute, error.Diagnostic.Message, StringComparison.Ordinal);

        using var baseline = Source(standard);
        using var lossy = Source(FractionExtension + standard + extension);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, new()),
            await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData("number:denominator-value=\"\"")] [InlineData("number:denominator-value=\"0\"")]
    [InlineData("number:denominator-value=\"-8\"")] [InlineData("number:denominator-value=\"1.5\"")]
    [InlineData("number:max-denominator-value=\"0\"")] [InlineData("number:max-denominator-value=\"9e1\"")]
    [InlineData("number:denominator-value=\"8\" number:max-denominator-value=\"bad\"")]
    [InlineData("number:min-numerator-digits=\"-1\" number:denominator-value=\"8\"")]
    public async Task MalformedKnownAttributesFailInUnusedDefinitionsUnderEitherPolicy(string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(attributes, false); var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new())); Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Theory]
    [InlineData("number:denominator-value=\"32769\"")]
    [InlineData("number:denominator-value=\"99999999999999999999999999\"")]
    [InlineData("number:max-denominator-value=\"9999999999999999999999999999999\"")]
    [InlineData("number:min-numerator-digits=\"31\" number:denominator-value=\"8\"")]
    public async Task NativeRepresentationBoundsNeverClampOrBecomeLossySuccess(string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(attributes); Assert.Equal(ConversionFailure.UnsupportedInput, (await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new()))).Failure);
        }
    }

    [Theory]
    [InlineData("", "General")]
    [InlineData("number:min-denominator-digits=\"2\"", "General")]
    [InlineData("number:min-numerator-digits=\"1\"", "General")]
    [InlineData("number:min-numerator-digits=\"30\" number:min-denominator-digits=\"9\"", "General")]
    [InlineData("number:max-denominator-value=\"999999998\" number:min-denominator-digits=\"9\"", "General")]
    [InlineData("number:max-denominator-value=\"999999999\" number:min-denominator-digits=\"10\"", "General")]
    [InlineData("number:denominator-value=\"8\" number:min-denominator-digits=\"2\"", "?/8")]
    public async Task UnmappedChoicesRequireLossPermissionWithoutChangingNumericContent(string attributes, string expected)
    {
        using var strict = Source(attributes); Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new()))).Failure);
        using var lossy = Source(attributes); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), zip =>
        {
            var cell = Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").Single(); Assert.Equal(expected, Code(zip, cell)); Assert.Equal("1234.567890123456789", cell.Element(S + "v")?.Value);
        }); Assert.Single(sink.Diagnostics);
    }

    [Theory]
    [InlineData("1", "", "?/#")]
    [InlineData("2", "number:min-integer-digits=\"0\" number:min-numerator-digits=\"0\" number:min-denominator-digits=\"0\"", "# #/#")]
    [InlineData("8", "number:min-integer-digits=\"1\" number:min-numerator-digits=\"2\" number:min-denominator-digits=\"1\"", "0 ??/?")]
    public Task SingleDigitLimitsRequireLossPermissionAndReuseTheOneDigitPicture(string maximum, string minima, string picture)
        => AssertWidenedFractionFallback(maximum, "9", minima, picture);

    [Theory]
    [InlineData("10", "99", "", "?/##")]
    [InlineData("98", "99", "number:min-integer-digits=\"1\" number:min-numerator-digits=\"2\" number:min-denominator-digits=\"2\"", "0 ??/??")]
    [InlineData("100", "999", "number:min-integer-digits=\"0\" number:min-numerator-digits=\"0\" number:min-denominator-digits=\"0\"", "# #/###")]
    [InlineData("998", "999", "number:min-numerator-digits=\"3\" number:min-denominator-digits=\"2\"", "???/#??")]
    public Task TwoAndThreeDigitLimitsUseTheCorrespondingNativeWidthWithLossPermission(string maximum, string widened, string minima, string picture)
        => AssertWidenedFractionFallback(maximum, widened, minima, picture);

    [Theory]
    [InlineData("1000", "9999", "", "?/####")]
    [InlineData("99999998", "99999999", "number:min-integer-digits=\"0\" number:min-denominator-digits=\"8\"", "# ?/????????")]
    public Task FourThroughEightDigitLimitsUseTheCorrespondingNativeWidthWithLossPermission(string maximum, string widened, string minima, string picture)
        => AssertWidenedFractionFallback(maximum, widened, minima, picture);

    [Theory]
    [InlineData("number:min-numerator-digits=\"0\" number:min-denominator-digits=\"0\"", "9", "#/#")]
    [InlineData("number:min-integer-digits=\"0\" number:min-numerator-digits=\"1\" number:min-denominator-digits=\"2\"", "99", "# ?/??")]
    [InlineData("number:min-numerator-digits=\"2\" number:min-denominator-digits=\"3\"", "999", "??/???")]
    [InlineData("number:min-numerator-digits=\"3\" number:min-denominator-digits=\"0\"", "9", "???/#")]
    [InlineData("number:min-integer-digits=\"0\" number:min-numerator-digits=\"30\" number:min-denominator-digits=\"8\"",
        "99999999", "# " + "??????????" + "??????????" + "??????????" + "/????????")]
    public Task ExplicitMinimaWithoutAMaximumUseAFinitePictureWithLossPermission(string minima, string maximum, string picture)
        => AssertFractionFallback(minima, $"number:max-denominator-value=\"{maximum}\" {minima}",
            $"A variable fraction with explicit digit minima has no maximum denominator. This fraction allows denominators through {maximum} in lossy mode.",
            picture);

    [Theory]
    [InlineData("2", "9", 2, 1, "number:min-integer-digits=\"0\"", "# ?/?")]
    [InlineData("9", "9", 30, 1, "number:min-numerator-digits=\"0\"", "#/?")]
    [InlineData("99", "99", 30, 2, "", "?/??")]
    [InlineData("999", "999", 4, 3, "number:min-integer-digits=\"0\"", "# ?/???")]
    [InlineData("42", "99", 3, 2, "number:min-integer-digits=\"0\"", "# ?/??")]
    [InlineData("998", "999", 4, 3, "", "?/???")]
    [InlineData("9999", "9999", 5, 4, "number:min-integer-digits=\"0\"", "# ?/????")]
    [InlineData("99999999", "99999999", 30, 8, "", "?/????????")]
    [InlineData("31415926", "99999999", 30, 8, "", "?/????????")]
    public Task ExcessVariableDenominatorPaddingClampsWithLossPermission(string maximum, string nativeMaximum, int padding, int width, string minima, string picture)
    {
        var correction = maximum == nativeMaximum ? $"limited to {width}." : $"limited to {width}, and the fraction allows denominators through {nativeMaximum}.";
        var message = $"Fraction denominator padding of {padding} exceeds the width of maximum denominator {maximum}. In lossy mode, the padding is {correction}";
        return AssertFractionFallback(
            $"number:max-denominator-value=\"{maximum}\" number:min-denominator-digits=\"{padding}\" {minima}",
            $"number:max-denominator-value=\"{nativeMaximum}\" number:min-denominator-digits=\"{width}\" {minima}",
            message, picture);
    }

    private static Task AssertWidenedFractionFallback(string maximum, string widened, string minima, string picture)
        => AssertFractionFallback(
            $"number:max-denominator-value=\"+00{maximum}\" {minima}",
            $"number:max-denominator-value=\"{widened}\" {minima}",
            $"A maximum fraction denominator of {maximum} has no exact native picture. This fraction allows denominators through {widened} in lossy mode.",
            picture);

    private static async Task AssertFractionFallback(string attributes, string nativeAttributes, string message, string picture)
    {
        using var strict = Source(attributes);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(message, error.Diagnostic.Message);

        using var lossy = Source(attributes);
        using var supported = Source(nativeAttributes);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var fallback = await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(await Convert(supported, UnsupportedContentHandling.Strict, new()), fallback);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(message, diagnostic.Message);
        await Inspect(fallback, zip =>
        {
            var cell = Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").Single();
            Assert.Equal("n", (string?)cell.Attribute("t"));
            Assert.Equal(picture, Code(zip, cell));
            Assert.Equal("1234.567890123456789", cell.Element(S + "v")?.Value);
        });
    }

    [Fact]
    public async Task LossySingleDigitLimitKeepsConditionalLocaleAndFormulaCache()
    {
        const string styles = """
            <office:styles>
              <number:number-style style:name="F" number:rfc-language-tag="fr-FR">
                <number:fraction number:min-integer-digits="0" number:min-denominator-digits="1" number:max-denominator-value="2"/>
              </number:number-style>
              <style:style style:name="Target" style:family="table-cell" style:data-style-name="F"/>
            </office:styles>
            """;
        var automatic = "<office:automatic-styles>" + SpreadsheetConditionalTests.Style("Guard",
            SpreadsheetConditionalTests.Map("cell-content()>0", "Target")) + "</office:automatic-styles>";
        var table = SpreadsheetConditionalTests.Table("<table:table-column/>", SpreadsheetConditionalTests.Row("",
            SpreadsheetConditionalTests.Cell("""table:style-name="Guard" table:formula="of:=1+0.25" office:value-type="float" office:value="1.25" """)));
        using var input = SpreadsheetStyleTests.Package(styles, automatic, table);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Inspect(await Convert(input, UnsupportedContentHandling.AllowLossy, sink), zip =>
        {
            var format = Read(zip, "xl/styles.xml").Descendants(S + "dxf").Single().Element(S + "numFmt");
            Assert.Equal("[$-40C]# ?/?", (string?)format?.Attribute("formatCode"));
            var cell = Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").Single();
            Assert.Equal("1+0.25", cell.Element(S + "f")?.Value);
            Assert.Equal("1.25", cell.Element(S + "v")?.Value);
        });
        Assert.Contains("allows denominators through 9", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamespaceAliasesLeadingZerosAndAttributeOrderKeepTheSamePicture()
    {
        using var a = Source("number:max-denominator-value=\"+0099\" number:min-numerator-digits=\"2\" number:min-denominator-digits=\"1\"");
        using var b = Source("xmlns:n=\"urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0\" n:min-denominator-digits=\"1\" n:min-numerator-digits=\"2\" n:max-denominator-value=\"99\"");
        Assert.Equal(await Convert(a, UnsupportedContentHandling.Strict, new()), await Convert(b, UnsupportedContentHandling.Strict, new()));
    }

    [Fact]
    public async Task ConditionalFractionPicturesUseTheSharedNumericFormatPath()
    {
        var common = "<office:styles><number:number-style style:name=\"F\"><number:fraction number:min-integer-digits=\"0\" number:min-numerator-digits=\"1\" number:min-denominator-digits=\"1\" number:max-denominator-value=\"9\"/></number:number-style><style:style style:name=\"Target\" style:family=\"table-cell\" style:data-style-name=\"F\"/></office:styles>";
        var automatic = "<office:automatic-styles>" + SpreadsheetConditionalTests.Style("Guard", SpreadsheetConditionalTests.Map("cell-content()>0", "Target")) + "</office:automatic-styles>";
        using var input = SpreadsheetStyleTests.Package(common, automatic, SpreadsheetConditionalTests.Table("<table:table-column/>", SpreadsheetConditionalTests.Row("", SpreadsheetConditionalTests.Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"1.25\""))));
        await Inspect(await Convert(input, UnsupportedContentHandling.Strict, new()), zip =>
        {
            Assert.Equal("# ?/?", (string?)Read(zip, "xl/styles.xml").Descendants(S + "dxf").Single().Element(S + "numFmt")?.Attribute("formatCode"));
            Assert.Equal("1.25", Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v").Single().Value);
        });
    }

    internal static MemoryStream Source(string attributes) => Source(attributes, true);
    private static MemoryStream Source(string attributes, bool use)
        => SpreadsheetStyleTests.Package("", "<office:automatic-styles><number:number-style style:name=\"N\"><number:fraction " + attributes + "/></number:number-style><style:style style:name=\"Cell\" style:family=\"table-cell\" style:data-style-name=\"N\"/></office:automatic-styles>",
            "<table:table table:name=\"Fractions\"><table:table-row><table:table-cell" + (use ? " table:style-name=\"Cell\"" : "") + " office:value-type=\"float\" office:value=\"1234.567890123456789\"/></table:table-row></table:table>");
    internal static async Task<byte[]> Convert(MemoryStream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        try { await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }
    internal static string Code(ZipArchive zip, XElement cell)
    {
        var styles = Read(zip, "xl/styles.xml"); var id = (string?)styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt(int.Parse((string?)cell.Attribute("s") ?? "0")).Attribute("numFmtId");
        return id == "0" ? "General" : (string?)styles.Descendants(S + "numFmt").Single(f => (string?)f.Attribute("numFmtId") == id).Attribute("formatCode") ?? throw new InvalidDataException();
    }
    private static XDocument Read(ZipArchive zip, string name) { using var input = (zip.GetEntry(name) ?? throw new InvalidDataException()).Open(); return XDocument.Load(input); }
    private static async Task Inspect(byte[] bytes, Action<ZipArchive> check)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); using var zip = ZipFile.OpenRead(path); check(zip); }
        finally { File.Delete(path); }
    }
}
