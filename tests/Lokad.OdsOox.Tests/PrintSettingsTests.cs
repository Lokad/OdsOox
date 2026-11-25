using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class PrintSettingsTests
{
    private const int BudgetLimit = 8 * 1024 * 1024;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefaultPrintSettingsProduceIdenticalPackagesToAnEmptyConfiguration(bool writer)
    {
        var settings = Item("PrinterName", "string", "") + Item("PrinterSetup", "base64Binary", "<![CDATA[ \t\n ]]>")
            + Item("AllowPrintJobCancel", "boolean", " 1 ") + Item("PrinterPaperFromSetup", "boolean", "0");
        if (writer)
        {
            settings += Item("PrintPaperFromSetup", "boolean", "false") + Item("PrintFaxName", "string", "")
                + Item("PrintTables", "boolean", "true") + Item("PrintReversed", "boolean", "false")
                + Item("PrintLeftPages", "boolean", "1") + Item("PrintRightPages", "boolean", "true")
                + Item("PrintProspect", "boolean", "0") + Item("PrintProspectRTL", "boolean", "false")
                + Item("PrintDrawings", "boolean", "true") + Item("PrintGraphics", "boolean", "1")
                + Item("PrintHiddenText", "boolean", "false") + Item("PrintEmptyPages", "boolean", "true")
                + Item("PrintControls", "boolean", "true") + Item("PrintTextPlaceholder", "boolean", "false")
                + Item("PrintBlackFonts", "boolean", "false");
        }
        using var baseline = Source(writer, "");
        using var input = Source(writer, settings);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await ConvertAsync(baseline, writer, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(expected, await ConvertAsync(input, writer, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(expected));
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.Contains("printerSettings", StringComparison.Ordinal));
        Assert.Null(zip.GetEntry("word/settings.xml"));
    }

    [Theory]
    [InlineData(false, "PrinterName", "string", "<![CDATA[ ]]>")]
    [InlineData(true, "PrinterName", "string", "Fixture printer")]
    [InlineData(false, "PrinterSetup", "base64Binary", "QU JD")]
    [InlineData(true, "PrinterSetup", "base64Binary", " Z g = = ")]
    [InlineData(false, "AllowPrintJobCancel", "boolean", "0")]
    [InlineData(true, "AllowPrintJobCancel", "boolean", "false")]
    [InlineData(false, "PrinterPaperFromSetup", "boolean", "true")]
    [InlineData(true, "PrinterPaperFromSetup", "boolean", "1")]
    [InlineData(true, "PrintPaperFromSetup", "boolean", "true")]
    [InlineData(true, "PrintFaxName", "string", "Fixture Fax Queue")]
    [InlineData(true, "PrintFaxName", "string", "<![CDATA[  ]]>")]
    [InlineData(true, "PrintTables", "boolean", "false")]
    [InlineData(true, "PrintReversed", "boolean", "true")]
    [InlineData(true, "PrintLeftPages", "boolean", "false")]
    [InlineData(true, "PrintRightPages", "boolean", "false")]
    [InlineData(true, "PrintProspect", "boolean", "true")]
    [InlineData(true, "PrintProspectRTL", "boolean", "true")]
    [InlineData(true, "PrintDrawings", "boolean", "false")]
    [InlineData(true, "PrintGraphics", "boolean", "0")]
    [InlineData(true, "PrintAnnotationMode", "short", "4")]
    [InlineData(true, "PrintAnnotationMode", "short", "-1")]
    [InlineData(true, "PrintBlackFonts", "boolean", "true")]
    public async Task ActivePrintSettingsRequireLossPermissionAndKeepLaterSettings(bool writer, string name, string type, string value)
    {
        var next = Item("LoadReadonly", "boolean", "true");
        using var baseline = Source(writer, next);
        using var input = Source(writer, Item(name, type, value) + next);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, writer, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(name, error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await ConvertAsync(baseline, writer, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(expected, await ConvertAsync(input, writer, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData("PrintDrawings", "PrintGraphics", true)]
    [InlineData("PrintDrawings", "PrintGraphics", false)]
    [InlineData("PrintGraphics", "PrintDrawings", true)]
    [InlineData("PrintGraphics", "PrintDrawings", false)]
    public async Task LastWriterDrawingPrintAliasSelectsTheEffectivePolicy(string first, string last, bool enabled)
    {
        using var baseline = Source(true, "");
        using var input = Source(true, Item(first, "boolean", enabled ? "0" : "1")
            + Item(last, "boolean", enabled ? "1" : "0"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await ConvertAsync(baseline, true, UnsupportedContentHandling.Strict, sink);
        if (enabled)
        {
            Assert.Equal(expected, await ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
            Assert.Empty(sink.Diagnostics);
            return;
        }
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.StartsWith(last + "=false", error.Diagnostic.Message);
        input.Position = 0;
        sink = new();
        Assert.Equal(expected, await ConvertAsync(input, true, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData(" +1 ")]
    [InlineData("2")]
    [InlineData("3")]
    public async Task WriterAnnotationPrintingIsInactiveWithoutComments(string mode)
    {
        using var baseline = Source(true, "");
        using var input = Source(true, Item("PrintAnnotationMode", "short", mode));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await ConvertAsync(baseline, true, UnsupportedContentHandling.Strict, sink),
            await ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    public async Task WriterAnnotationPrintingRequiresLossPermissionForLiveComments(string mode)
    {
        const string body = "<text:p>body<office:annotation><text:p>author comment</text:p></office:annotation></text:p>";
        using var baseline = Source(true, "", body);
        using var input = Source(true, Item("PrintAnnotationMode", "short", mode), body);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.StartsWith("PrintAnnotationMode sets comment inclusion and placement", error.Diagnostic.Message);
        input.Position = 0;
        sink = new();
        var expected = await ConvertAsync(baseline, true, UnsupportedContentHandling.Strict, sink);
        var converted = await ConvertAsync(input, true, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(expected, converted);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var package = new ZipArchive(new MemoryStream(converted));
        Assert.NotNull(package.GetEntry("word/comments.xml"));
    }

    [Fact]
    public async Task WriterHiddenTextPrintingIsInactiveWithoutHiddenContent()
    {
        using var baseline = Source(true, "");
        using var input = Source(true, Item("PrintHiddenText", "boolean", " 1 "));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await ConvertAsync(baseline, true, UnsupportedContentHandling.Strict, sink),
            await ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task WriterHiddenTextPrintPolicyRetainsAuthoredContent(bool field, bool print)
    {
        var body = field
            ? TextDocumentVariableTests.Declarations + "<text:p>Visible" + TextDocumentVariableTests.Set("hidden", "none") + "</text:p>"
            : "<text:p>Visible<text:span text:style-name=\"Hidden\">hidden</text:span></text:p>";
        var styles = field ? "" : "<style:style style:name=\"Hidden\" style:family=\"text\"><style:text-properties text:display=\"none\"/></style:style>";
        using var baseline = TextDocumentConversionTests.Package(body, styles, "");
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            Item("PrintHiddenText", "boolean", print ? "true" : "0")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await ConvertAsync(baseline, true, UnsupportedContentHandling.Strict, sink);
        if (!print)
        {
            Assert.Equal(expected, await ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
            Assert.Empty(sink.Diagnostics);
            return;
        }
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.StartsWith("PrintHiddenText=true", error.Diagnostic.Message);
        input.Position = 0;
        sink = new();
        Assert.Equal(expected, await ConvertAsync(input, true, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Fact]
    public async Task WriterBlankPageSuppressionLeavesAnAuthoredEmptyPageInPlace()
    {
        const string styles = "<style:style style:name=\"Next\" style:family=\"paragraph\"><style:paragraph-properties fo:break-before=\"page\"/></style:style>";
        const string body = "<text:p>before</text:p><text:p text:style-name=\"Next\"/><text:p text:style-name=\"Next\">after</text:p>";
        using var baseline = TextDocumentConversionTests.Package(body, styles, "");
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", Item("PrintEmptyPages", "boolean", "0")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await ConvertAsync(baseline, true, UnsupportedContentHandling.Strict, sink),
            await ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Fact]
    public async Task WriterBlankPageSuppressionRequiresLossPermissionAtNumberedRestarts()
    {
        const string body = "<text:p text:style-name=\"A\">before</text:p><text:p text:style-name=\"B\">after</text:p>";
        using var baseline = TextDocumentConversionTests.Package(body, TextDocumentPageTests.FlowStyles, TextDocumentPageTests.PageStyles);
        using var input = TextDocumentConversionTests.Package(body, TextDocumentPageTests.FlowStyles, TextDocumentPageTests.PageStyles);
        DocumentSettingsTests.AddSettings(baseline, DocumentSettingsTests.Group("configuration-settings", Item("PrintEmptyPages", "boolean", "true")));
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", Item("PrintEmptyPages", "boolean", "false")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await ConvertAsync(baseline, true, UnsupportedContentHandling.Strict, sink);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.StartsWith("PrintEmptyPages=false", error.Diagnostic.Message);
        input.Position = 0;
        sink = new();
        Assert.Equal(expected, await ConvertAsync(input, true, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Fact]
    public async Task WriterPrintSwitchesAreInactiveWithoutControlsOrPlaceholders()
    {
        using var baseline = Source(true, "");
        using var input = Source(true, Item("PrintControls", "boolean", "false")
            + Item("PrintTextPlaceholder", "boolean", "1"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await ConvertAsync(baseline, true, UnsupportedContentHandling.Strict, sink),
            await ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("PrintControls", "false")]
    [InlineData("PrintTextPlaceholder", "true")]
    public async Task ActiveWriterFormOrPlaceholderPrintSettingsAreDiagnosedAlongsideContent(string name, string value)
    {
        const string control = """
            <office:forms xmlns:form="urn:oasis:names:tc:opendocument:xmlns:form:1.0">
              <form:form form:name="Form"><form:button xml:id="Control" form:id="Control" form:name="Button" form:label="Submit"/></form:form>
            </office:forms>
            <text:p>Body<draw:control text:anchor-type="as-char" svg:width="1in" svg:height="0.25in" draw:control="Control"/></text:p>
            """;
        const string placeholder = """<text:p>Body<text:placeholder text:placeholder-type="text">Placeholder</text:placeholder></text:p>""";
        var body = name == "PrintControls" ? control : placeholder;
        using var baseline = Source(true, "", body);
        using var input = Source(true, Item(name, "boolean", value), body);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, true, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.StartsWith(name + "=" + value, error.Diagnostic.Message);
        input.Position = 0;
        sink = new();
        var before = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await ConvertAsync(baseline, true, UnsupportedContentHandling.AllowLossy, before),
            await ConvertAsync(input, true, UnsupportedContentHandling.AllowLossy, sink));
        Assert.NotEmpty(before.Diagnostics);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, sink.Diagnostics[0]);
        Assert.Equal(before.Diagnostics, sink.Diagnostics.Skip(1));
    }

    public static IEnumerable<object[]> MalformedPrintSettings()
    {
        var properties = new[]
        {
            Item("PrinterName", "boolean", ""),
            Item("AllowPrintJobCancel", "boolean", "yes"),
            Item("PrinterSetup", "base64Binary", "AB"),
            Item("PrinterSetup", "base64Binary", "AA==A"),
            Item("PrinterSetup", "base64Binary", "AA•="),
            Item("PrinterName", "string", "<c:config-item/>"),
            Item("PrinterSetup", "base64Binary", "") + Item("PrinterSetup", "base64Binary", "")
        };
        foreach (var writer in new[] { false, true })
        {
            foreach (var property in properties) { yield return [writer, property]; }
        }
        yield return [true, Item("PrintFaxName", "boolean", "")];
        yield return [true, Item("PrintProspect", "boolean", "off")];
        yield return [true, Item("PrintLeftPages", "boolean", "true") + Item("PrintLeftPages", "boolean", "true")];
        yield return [true, Item("PrintDrawings", "boolean", "off") + Item("PrintGraphics", "boolean", "true")];
        yield return [true, Item("PrintGraphics", "string", "true")];
        yield return [true, Item("PrintDrawings", "boolean", "true") + Item("PrintDrawings", "boolean", "false")];
        yield return [true, Item("PrintGraphics", "boolean", "true") + Item("PrintGraphics", "boolean", "false")];
        yield return [true, Item("PrintAnnotationMode", "int", "0")];
        yield return [true, Item("PrintAnnotationMode", "short", "32768")];
        yield return [true, Item("PrintAnnotationMode", "short", "2.0")];
        yield return [true, Item("PrintAnnotationMode", "short", "1") + Item("PrintAnnotationMode", "short", "0")];
        yield return [true, Item("PrintHiddenText", "short", "0")];
        yield return [true, Item("PrintHiddenText", "boolean", "off")];
        yield return [true, Item("PrintHiddenText", "boolean", "false") + Item("PrintHiddenText", "boolean", "true")];
        yield return [true, Item("PrintEmptyPages", "short", "0")];
        yield return [true, Item("PrintEmptyPages", "boolean", "false") + Item("PrintEmptyPages", "boolean", "true")];
        yield return [true, Item("PrintControls", "boolean", "off")];
        yield return [true, Item("PrintTextPlaceholder", "short", "0")];
        yield return [true, Item("PrintBlackFonts", "boolean", "false") + Item("PrintBlackFonts", "boolean", "true")];
    }

    [Theory]
    [MemberData(nameof(MalformedPrintSettings))]
    public async Task PrintSettingsRequireUniqueTypedScalarsUnderBothPolicies(bool writer, string properties)
    {
        using var input = Source(writer, properties);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, writer, policy, new()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("settings.xml", error.Diagnostic.Part);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LargeOpaquePrinterDataIsValidatedAndSkippedInBoundedMemory(bool writer)
    {
        // The final quartet spans text/CDATA nodes as well as the reader's chunks.
        var base64 = new string('A', 1024 * 1024) + " A<![CDATA[A]]>== ";
        using var input = Source(writer, Item("PrinterSetup", "base64Binary", base64));
        using var baseline = Source(writer, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await ConvertAsync(baseline, writer, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(expected, await ConvertAsync(input, writer, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("PrinterSetup", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriterPrintPaperPreferenceStaysUnsupportedInCalc()
    {
        using var input = Source(false, Item("PrintPaperFromSetup", "boolean", "false"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, false, UnsupportedContentHandling.Strict, new()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    [Fact]
    public async Task WriterBookletPreferenceStaysUnsupportedInCalc()
    {
        using var input = Source(false, Item("PrintProspect", "boolean", "false"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, false, UnsupportedContentHandling.Strict, new()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("PrintProspect", error.Diagnostic.Message, StringComparison.Ordinal);
    }

    private static string Item(string name, string type, string value)
        => "<c:config-item c:name=\"" + name + "\" c:type=\"" + type + "\">" + value + "</c:config-item>";

    private static MemoryStream Source(bool writer, string properties, string? body = null)
    {
        if (!writer) { return SpreadsheetConfigurationTests.Source(SpreadsheetConfigurationTests.Configuration(properties), true); }
        var input = TextDocumentConversionTests.Package(body ?? "<text:p>retain printer-neutral content</text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\">" + properties + "</c:config-item-set>");
        return input;
    }

    private static async Task<byte[]> ConvertAsync(MemoryStream input, bool writer, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(BudgetLimit);
        try
        {
            if (writer) { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); }
            else { await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); }
            return output.ToArray();
        }
        finally
        {
            Assert.Equal(0, budget.Current);
            Assert.True(input.CanRead && output.CanWrite);
        }
    }
}
