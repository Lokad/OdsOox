using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentLayoutSettingsTests
{
    [Theory]
    [InlineData("BalanceSpacesAndIdeographicSpaces", "balanceHalfFullWidthSpaces", false)]
    [InlineData("BalanceSpacesAndIdeographicSpaces", "balanceHalfFullWidthSpaces", true)]
    [InlineData("AddParaTableSpacing", "addParagraphTableSpacing", false)]
    [InlineData("AddParaTableSpacing", "addParagraphTableSpacing", true)]
    [InlineData("GutterAtTop", "gutterAtTop", false)]
    [InlineData("GutterAtTop", "gutterAtTop", true)]
    public async Task EachBooleanRetainsItsIndependentLayoutPolicy(string name, string intent, bool value)
    {
        using var input = Source(name, "boolean", value ? "true" : "false");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(DocumentSettingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new Dictionary<string, bool> { [intent] = value }))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonbreakingSpaceWidthUsesNativeSpacingAndRetainsTheCharacters(bool expands)
    {
        const string body = "<text:p text:style-name=\"Justified\">Able&#xA0;Baker and Charlie&#x202F;Delta</text:p>";
        const string styles = "<style:style style:name=\"Justified\" style:family=\"paragraph\">"
            + "<style:paragraph-properties fo:text-align=\"justify\"/></style:style>";
        using var baseline = TextDocumentConversionTests.Package(body, styles, "");
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        const string setting = "UseVariableWidthNBSP";
        DocumentSettingsTests.AddSettings(baseline, Group(""));
        DocumentSettingsTests.AddSettings(input, Group(Item(setting, "boolean", expands ? "true" : "false")));
        ConversionDiagnostic? strictDiagnostic = null;
        if (expands)
        {
            var strict = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input));
            Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
            Assert.Equal("settings.xml", strict.Diagnostic.Part);
            Assert.Contains(setting + "=true", strict.Diagnostic.Message);
            strictDiagnostic = strict.Diagnostic;
        }

        input.Position = 0;
        var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        var result = await DocumentSettingsTests.Convert(input,
            expands ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict, warnings);
        if (strictDiagnostic is { } diagnostic)
        {
            var warning = Assert.Single(warnings.Diagnostics);
            Assert.Equal(diagnostic.Part, warning.Part);
            Assert.Equal(diagnostic.Code, warning.Code);
            Assert.Equal(diagnostic.Message, warning.Message);
        }
        else { Assert.Empty(warnings.Diagnostics); }
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), result);
        await Inspect(result, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var w = TextDocumentConversionTests.W;
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            Assert.Equal("Able\u00A0Baker and Charlie\u202FDelta", string.Concat(document.Descendants(w + "t").Select(node => node.Value)));
        });
    }

    [Theory]
    [InlineData("true", false)]
    [InlineData(" 1 ", true)]
    public async Task EnabledPageStartSpacingUsesExistingWordLayout(string value, bool opacity)
    {
        const string body = "<text:p text:style-name=\"Gap\">keep</text:p>";
        var fill = opacity
            ? "<style:text-properties xmlns:loext=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\" fo:color=\"#FF0000\" loext:opacity=\"25%\"/>"
            : "";
        var styles = "<style:style style:name=\"Gap\" style:family=\"paragraph\"><style:paragraph-properties fo:margin-top=\"24pt\"/>" + fill + "</style:style>";
        using var baseline = TextDocumentConversionTests.Package(body, styles, "");
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        DocumentSettingsTests.AddSettings(input, Group(Item("AddParaTableSpacingAtStart", "boolean", value)));
        var native = await TextDocumentConversionTests.ConvertBytes(input);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), native);
        await Inspect(native, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var word = TextDocumentConversionTests.W;
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            Assert.Equal("keep", TextDocumentConversionTests.Text(document.Root ?? throw new InvalidDataException()));
            if (opacity)
            { Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { compatibilityMode = 14 }))); }
            else { Assert.Null(zip.GetEntry("word/settings.xml")); }
        });
    }

    [Fact]
    public async Task DisablingPageStartSpacingRequiresLossPermission()
    {
        using var input = Source("AddParaTableSpacingAtStart", "boolean", "false");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
        input.Position = 0;
        sink = new SpreadsheetConversionTests.DiagnosticSink();
        var result = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("AddParaTableSpacingAtStart=false", Assert.Single(sink.Diagnostics).Message);
        using var baseline = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), result);
    }

    [Theory]
    [InlineData(" &#x9;1 ", "before", false, true, null)]
    [InlineData("false", "before", false, false, "settings.xml")]
    [InlineData("0", "after", false, false, "settings.xml")]
    [InlineData("true", "after", false, false, "content.xml")]
    [InlineData("true", "after", true, true, null)]
    [InlineData("false", "before", true, true, "settings.xml")]
    [InlineData(null, "before", false, true, null)]
    public async Task WriterColumnBreakPolicyUsesTheEffectiveBodyColumns(string? value, string side,
        bool multipleColumns, bool retainsBreak, string? diagnosticPart)
    {
        var style = $"""<style:style style:name="Break" style:family="paragraph"><style:paragraph-properties fo:break-{side}="column"/></style:style>""";
        const string binding = """ text:style-name="Break" """;
        var paragraphs = $"<text:p{(side == "after" ? binding : "")}>before</text:p><text:p{(side == "before" ? binding : "")}>after</text:p>";
        if (multipleColumns) { paragraphs = $"""<text:section text:name="pair" text:style-name="Cols">{paragraphs}</text:section>"""; }
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">start</text:p>" + paragraphs,
            TextDocumentPageTests.FlowStyles + style, TextDocumentPageTests.PageStyles);
        if (value is not null)
        { DocumentSettingsTests.AddSettings(input, Group(Item("TreatSingleColumnBreakAsPageBreak", "boolean", value))); }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (diagnosticPart is not null)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(diagnosticPart, Assert.Single(sink.Diagnostics).Part);
            input.Position = 0;
            sink.Diagnostics.Clear();
        }
        var policy = diagnosticPart is null ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
        var bytes = await DocumentSettingsTests.Convert(input, policy, sink);
        if (diagnosticPart is null) { Assert.Empty(sink.Diagnostics); }
        else
        {
            var warning = Assert.Single(sink.Diagnostics);
            Assert.Equal(diagnosticPart, warning.Part);
            Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        }
        await Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var w = TextDocumentConversionTests.W;
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var body = document.Descendants(w + "p").ToArray();
            Assert.Equal(new[] { "start", "before", "after" }, body.Select(p => string.Concat(p.Descendants(w + "t").Select(t => t.Value))));
            Assert.Empty(document.Descendants(w + "pageBreakBefore"));
            Assert.Equal(retainsBreak ? 1 : 0, document.Descendants(w + "br").Count());
            if (retainsBreak) { Assert.Equal("column", (string?)Assert.Single(body[2].Descendants(w + "br")).Attribute(w + "type")); }
            Assert.Null(zip.GetEntry("word/settings.xml"));
        });
    }

    [Fact]
    public async Task InitialWriterSingleColumnBreakDoesNotAddABlankPageInLossyMode()
    {
        const string style = """
            <style:style style:name="Break" style:family="paragraph">
              <style:paragraph-properties fo:break-before="column"/>
            </style:style>
            """;
        using var input = TextDocumentConversionTests.Package("""<text:p text:style-name="Break">first</text:p>""", style, "");
        DocumentSettingsTests.AddSettings(input, Group(Item("TreatSingleColumnBreakAsPageBreak", "boolean", "true")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("initial single-column break", Assert.Single(sink.Diagnostics).Message);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        await Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var w = TextDocumentConversionTests.W;
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            Assert.Equal("first", TextDocumentConversionTests.Text(Assert.Single(document.Descendants(w + "p"))));
            Assert.Empty(document.Descendants(w + "sectPr"));
            Assert.Empty(document.Descendants(w + "pageBreakBefore"));
        });
    }

    [Fact]
    public async Task PageWideFootnotesKeepTextColumnsAndNativeNoteBodies()
    {
        using var baseline = FootnoteColumnSource(null);
        using var input = FootnoteColumnSource(" &#x9;1 ");
        var expected = await TextDocumentConversionTests.ConvertBytes(baseline);
        using var baselineZip = new ZipArchive(new MemoryStream(expected));
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var w = TextDocumentConversionTests.W;
            XNamespace w15 = "http://schemas.microsoft.com/office/word/2012/wordml";
            XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
            var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
            Assert.Equal("w15", (string?)doc.Root?.Attribute(mc + "Ignorable"));
            var sections = doc.Descendants(w + "sectPr").ToArray();
            Assert.Equal(new[] { "1", "2", "1" }, sections.Select(s => (string?)s.Element(w + "cols")?.Attribute(w + "num")));
            Assert.All(sections, section => Assert.Equal("1", (string?)Assert.Single(section.Elements(w15 + "footnoteColumns")).Attribute(w + "val")));
            var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
            var mode = Assert.Single(settings.Descendants(w + "compatSetting"), el => (string?)el.Attribute(w + "name") == "compatibilityMode");
            Assert.Equal("15", (string?)mode.Attribute(w + "val"));
            foreach (var el in doc.Descendants(w15 + "footnoteColumns").ToArray()) { el.Remove(); }
            doc.Root?.Attribute(mc + "Ignorable")?.Remove();
            doc.Root?.Attribute(XNamespace.Xmlns + "mc")?.Remove();
            doc.Root?.Attribute(XNamespace.Xmlns + "w15")?.Remove();
            Assert.True(XNode.DeepEquals(TextDocumentConversionTests.Read(baselineZip, "word/document.xml").Root, doc.Root));
            Assert.True(XNode.DeepEquals(TextDocumentConversionTests.Read(baselineZip, "word/footnotes.xml").Root,
                TextDocumentConversionTests.Read(zip, "word/footnotes.xml").Root));
        });
    }

    [Theory]
    [InlineData("false", true, true)]
    [InlineData("true", false, true)]
    [InlineData("true", true, false)]
    public async Task InactiveFootnoteColumnPolicyUsesIdenticalNativeLayout(string value, bool localColumns, bool footnote)
    {
        using var baseline = FootnoteColumnSource(null, localColumns, footnote);
        using var input = FootnoteColumnSource(value, localColumns, footnote);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task ActiveFootnoteColumnPolicyWithMultiColumnPagesRequiresLossPermission()
    {
        using var input = FootnoteColumnSource("true", multiColumnPage: true);
        using var baseline = FootnoteColumnSource(null, multiColumnPage: true);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
        sink.Diagnostics.Clear();
        input.Position = 0;
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("FootnoteInColumnToPageEnd", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), bytes);
    }

    [Theory]
    [InlineData("zone")]
    [InlineData("leading")]
    [InlineData("pageStart")]
    public async Task PageWideFootnotesRequireLossPermissionWithLegacyLayoutPolicies(string legacyLayout)
    {
        using var input = FootnoteColumnSource("true", legacyLayout: legacyLayout);
        using var baseline = FootnoteColumnSource(null, legacyLayout: legacyLayout);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
        sink.Diagnostics.Clear();
        input.Position = 0;
        using var output = new ZipArchive(new MemoryStream(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        using var expected = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(baseline)));
        Assert.Contains("FootnoteInColumnToPageEnd requires Word mode 15", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.True(XNode.DeepEquals(TextDocumentConversionTests.Read(expected, "word/settings.xml").Root,
            TextDocumentConversionTests.Read(output, "word/settings.xml").Root));
    }

    private static MemoryStream FootnoteColumnSource(string? value, bool localColumns = true, bool footnote = true,
        bool multiColumnPage = false, string? legacyLayout = null)
    {
        const string note = """
            <text:note text:note-class="footnote"><text:note-citation>1</text:note-citation>
              <text:note-body><text:p>Footnote text.</text:p></text:note-body></text:note>
            """;
        var zone = legacyLayout == "zone";
        var binding = zone ? " text:style-name=\"Zone\"" : "";
        var paragraph = $"<text:p{binding}>Middle{(footnote ? note : "")}</text:p>";
        if (localColumns) { paragraph = $"""<text:section text:name="pair" text:style-name="Cols">{paragraph}</text:section>"""; }
        var layouts = multiColumnPage
            ? TextDocumentPageTests.PageStyles.Replace("style:num-format=\"I\"/>", """
                style:num-format="I"><style:columns fo:column-count="2" fo:column-gap="0.2in"/></style:page-layout-properties>
                """, StringComparison.Ordinal)
            : TextDocumentPageTests.PageStyles;
        var body = $"""<text:p text:style-name="A">First</text:p>{paragraph}<text:p>Last</text:p>""";
        if (multiColumnPage) { body += """<text:p text:style-name="B">Next page</text:p>"""; }
        var styles = TextDocumentPageTests.FlowStyles;
        if (zone)
        {
            styles += """
                <style:style style:name="Zone" style:family="paragraph"><style:text-properties fo:hyphenate="true"
                  xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" loext:hyphenation-zone="720"/></style:style>
                """;
        }
        var input = TextDocumentConversionTests.Package(body, styles, layouts);
        var flags = value is null ? "" : Item("FootnoteInColumnToPageEnd", "boolean", value);
        if (legacyLayout == "leading") { flags += Item("AddExternalLeading", "boolean", "false"); }
        if (legacyLayout == "pageStart") { flags += Item("AddParaTableSpacingAtStart", "boolean", "true"); }
        if (flags.Length != 0) { DocumentSettingsTests.AddSettings(input, Group(flags)); }
        return input;
    }

    [Theory]
    [InlineData("true", "end")]
    [InlineData(" &#x9;1 ", "center")]
    public async Task WordCompatibleTabAlignmentRetainsEditableParagraphs(string value, string alignment)
    {
        const string body = "<text:p text:style-name=\"Tabbed\">before<text:tab/>after</text:p>";
        var styles = $"""
            <style:style style:name="Tabbed" style:family="paragraph">
              <style:paragraph-properties fo:text-align="{alignment}"><style:tab-stops>
                <style:tab-stop style:position="2in" style:type="left"/>
              </style:tab-stops></style:paragraph-properties>
            </style:style>
            """;
        using var baseline = TextDocumentConversionTests.Package(body, styles, "");
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        DocumentSettingsTests.AddSettings(input, Group(Item("AlignTabStopPosition", "boolean", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var result = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), result);
        await Inspect(result, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var w = TextDocumentConversionTests.W;
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            Assert.Single(document.Descendants(w + "r").Elements(w + "tab"));
            var styleId = (string?)Assert.Single(document.Descendants(w + "pStyle")).Attribute(w + "val");
            Assert.NotNull(styleId);
            var style = Assert.Single(TextDocumentConversionTests.Read(zip, "word/styles.xml").Descendants(w + "style"),
                s => (string?)s.Attribute(w + "styleId") == styleId);
            Assert.Equal(alignment, (string?)Assert.Single(style.Descendants(w + "jc")).Attribute(w + "val"));
            Assert.Equal("2880", (string?)Assert.Single(style.Descendants(w + "tabs").Elements(w + "tab")).Attribute(w + "pos"));
        });
    }

    [Fact]
    public async Task WriterSpecificTabAlignmentRequiresLossPermission()
    {
        using var input = Source("AlignTabStopPosition", "boolean", "false");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
        Assert.Contains("AlignTabStopPosition=false", Assert.Single(sink.Diagnostics).Message);

        input.Position = 0;
        var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        var result = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, warnings);
        Assert.Contains("AlignTabStopPosition=false", Assert.Single(warnings.Diagnostics).Message);
        using var baseline = Source("AlignTabStopPosition", "boolean", "true");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), result);
    }

    [Theory]
    [InlineData("false", "true")]
    [InlineData(" &#x9;0 ", " 1&#xA; ")]
    public async Task WordCompatibleLineSpacingRetainsTheAuthoredProportion(string former, string firstLine)
    {
        const string body = "<text:p text:style-name=\"Narrow\">first<text:line-break/>second</text:p>";
        const string styles = "<style:style style:name=\"Narrow\" style:family=\"paragraph\"><style:paragraph-properties fo:line-height=\"65%\"/></style:style>";
        using var baseline = TextDocumentConversionTests.Package(body, styles, "");
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        DocumentSettingsTests.AddSettings(input, Group(Item("UseFormerLineSpacing", "boolean", former)
            + Item("PropLineSpacingShrinksFirstLine", "boolean", firstLine)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var result = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), result);
        await Inspect(result, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Null(zip.GetEntry("word/settings.xml"));
            var w = TextDocumentConversionTests.W;
            var styleId = Assert.Single(TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(w + "pStyle"))
                .Attribute(w + "val")?.Value;
            Assert.NotNull(styleId);
            var paragraphStyle = Assert.Single(TextDocumentConversionTests.Read(zip, "word/styles.xml").Descendants(w + "style"),
                style => (string?)style.Attribute(w + "styleId") == styleId);
            var spacing = Assert.Single(paragraphStyle.Descendants(w + "spacing"));
            Assert.Equal("156", (string?)spacing.Attribute(w + "line"));
            Assert.Equal("auto", (string?)spacing.Attribute(w + "lineRule"));
        });
    }

    [Theory]
    [InlineData("UseFormerLineSpacing", "true", "PropLineSpacingShrinksFirstLine", "true")]
    [InlineData("PropLineSpacingShrinksFirstLine", "false", "UseFormerLineSpacing", "false")]
    [InlineData("AddParaSpacingToTableCells", "false", "AddParaLineSpacingToTableCells", "true")]
    [InlineData("AddParaLineSpacingToTableCells", "false", "AddParaSpacingToTableCells", "true")]
    public async Task EachWriterSpecificLineSpacingModeRequiresLossPermission(string name, string value, string other, string compatible)
    {
        using var baseline = Source(other, "boolean", compatible);
        using var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, Group(Item(other, "boolean", compatible) + Item(name, "boolean", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
        Assert.Contains(name + "=" + value, Assert.Single(sink.Diagnostics).Message);

        input.Position = 0;
        var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        var result = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, warnings);
        Assert.Contains(name + "=" + value, Assert.Single(warnings.Diagnostics).Message);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), result);
    }

    [Fact]
    public async Task EnabledCellBottomSpacingUsesNativeParagraphSpacing()
    {
        const string body = """
            <table:table table:name="Cell spacing"><table:table-column/>
              <table:table-row><table:table-cell><text:p text:style-name="Gap">first</text:p></table:table-cell></table:table-row>
              <table:table-row><table:table-cell><text:p>next row</text:p></table:table-cell></table:table-row>
            </table:table>
            """;
        const string styles = """
            <style:style style:name="Gap" style:family="paragraph">
              <style:paragraph-properties fo:margin-bottom="24pt" fo:line-height="200%"/>
            </style:style>
            """;
        using var baseline = TextDocumentConversionTests.Package(body, styles, "");
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        DocumentSettingsTests.AddSettings(input, Group(Item("AddParaSpacingToTableCells", "boolean", "true")
            + Item("AddParaLineSpacingToTableCells", "boolean", " &#x9;1 ")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var result = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), result);
        using var zip = new ZipArchive(new MemoryStream(result), ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("word/settings.xml"));
    }

    [Theory]
    [InlineData("false", false)]
    [InlineData(" &#x9;0 ", true)]
    public async Task ExplicitFontMetricSpacingUsesTheNativeLayout(string flag, bool graphicDefault)
    {
        using var baseline = FontMetricSource(null, graphicDefault);
        using var source = FontMetricSource(flag, graphicDefault);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline),
            await TextDocumentConversionTests.ConvertBytes(source));
    }

    [Theory]
    [InlineData("true", ConversionFailure.UnsupportedContent)]
    [InlineData("1", ConversionFailure.UnsupportedContent)]
    [InlineData("on", ConversionFailure.InvalidInput)]
    public async Task FontIndependentSpacingIsDiagnosedWithoutChangingHeight(string flag, ConversionFailure failure)
    {
        using var source = FontMetricSource(flag, false);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(failure, error.Failure);
        source.Position = 0; sink.Diagnostics.Clear();
        if (failure == ConversionFailure.InvalidInput)
        {
            var lossyError = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
            Assert.Equal(ConversionFailure.InvalidInput, lossyError.Failure);
            Assert.Equal("content.xml", lossyError.Diagnostic.Part);
            return;
        }
        using var baseline = FontMetricSource(null, false);
        var actual = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), actual);
    }

    private static MemoryStream FontMetricSource(string? flag, bool graphicDefault)
    {
        var attribute = flag is null ? "" : " style:font-independent-line-spacing=\"" + flag + "\"";
        var paragraph = "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:line-height=\"120%\""
            + (graphicDefault ? "" : attribute) + "/></style:style>";
        var common = graphicDefault
            ? "<office:styles><style:default-style style:family=\"graphic\"><style:paragraph-properties" + attribute + "/></style:default-style></office:styles>"
            : "";
        return TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">first<text:line-break/>second</text:p>", paragraph, common);
    }

    [Theory]
    [InlineData("disabled", true)]
    [InlineData("high-resolution", false)]
    public async Task PrinterMetricsFollowTheActualLayoutSelector(string mode, bool printerMetrics)
    {
        using var input = Source("PrinterIndependentLayout", "string", mode);
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(DocumentSettingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new { usePrinterMetrics = printerMetrics }))));
    }

    [Fact]
    public async Task LowResolutionRequiresLossPermissionWithoutInventingANativeDpiSetting()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("PrinterIndependentLayout", "string", "low-resolution"); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink(); var operation = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
            else
            {
                await operation; Assert.Single(sink.Diagnostics); Assert.Contains("low-resolution", sink.Diagnostics[0].Message);
                await Inspect(output.ToArray(), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { usePrinterMetrics = false }))));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("high")]
    [InlineData("HIGH-RESOLUTION")]
    [InlineData("true")]
    [InlineData("3")]
    public async Task InvalidLayoutModesFailUnderBothPolicies(string mode)
    { using var input = Source("PrinterIndependentLayout", "string", mode); await Invalid(input); }

    [Theory]
    [InlineData("BalanceSpacesAndIdeographicSpaces", "string", "true")]
    [InlineData("AddParaTableSpacing", "short", "1")]
    [InlineData("AddParaTableSpacingAtStart", "string", "true")]
    [InlineData("AddParaTableSpacingAtStart", "boolean", "on")]
    [InlineData("AlignTabStopPosition", "string", "true")]
    [InlineData("AlignTabStopPosition", "boolean", "on")]
    [InlineData("UseFormerLineSpacing", "string", "false")]
    [InlineData("UseVariableWidthNBSP", "string", "false")]
    [InlineData("UseVariableWidthNBSP", "boolean", "on")]
    [InlineData("JustifyLinesWithShrinking", "string", "false")]
    [InlineData("JustifyLinesWithShrinking", "boolean", "on")]
    [InlineData("MinRowHeightInclBorder", "string", "false")]
    [InlineData("MinRowHeightInclBorder", "boolean", "on")]
    [InlineData("DisableOffPagePositioning", "string", "false")]
    [InlineData("DisableOffPagePositioning", "boolean", "on")]
    [InlineData("HyphenateURLs", "string", "false")]
    [InlineData("HyphenateURLs", "boolean", "on")]
    [InlineData("AutoFirstLineIndentDisregardLineSpace", "string", "true")]
    [InlineData("AutoFirstLineIndentDisregardLineSpace", "boolean", "on")]
    [InlineData("PropLineSpacingShrinksFirstLine", "boolean", "on")]
    [InlineData("AddParaSpacingToTableCells", "short", "1")]
    [InlineData("AddParaLineSpacingToTableCells", "boolean", "on")]
    [InlineData("SmallCapsPercentage66", "string", "false")]
    [InlineData("TreatSingleColumnBreakAsPageBreak", "string", "false")]
    [InlineData("TreatSingleColumnBreakAsPageBreak", "boolean", "on")]
    [InlineData("GutterAtTop", "string", "false")]
    [InlineData("PrinterIndependentLayout", "boolean", "true")]
    [InlineData("UseOldPrinterMetrics", "string", "false")]
    [InlineData("UseOldPrinterMetrics", "boolean", "on")]
    [InlineData("UnxForceZeroExtLeading", "string", "false")]
    [InlineData("UnxForceZeroExtLeading", "boolean", "on")]
    [InlineData("MathBaselineAlignment", "string", "true")]
    [InlineData("MathBaselineAlignment", "boolean", "on")]
    [InlineData("OutlineLevelYieldsNumbering", "string", "false")]
    [InlineData("OutlineLevelYieldsNumbering", "boolean", "on")]
    [InlineData("ApplyParagraphMarkFormatToNumbering", "string", "true")]
    [InlineData("ApplyParagraphMarkFormatToNumbering", "boolean", "on")]
    [InlineData("ListLabelAlignmentIgnoresDirection", "string", "false")]
    [InlineData("ListLabelAlignmentIgnoresDirection", "boolean", "on")]
    public async Task KnownPropertiesRequireTheirOwnScalarType(string name, string type, string value)
    { using var input = Source(name, type, value); await Invalid(input); }

    [Theory]
    [InlineData("BalanceSpacesAndIdeographicSpaces", "boolean", "true")]
    [InlineData("AddParaTableSpacing", "boolean", "false")]
    [InlineData("AddParaTableSpacingAtStart", "boolean", "true")]
    [InlineData("AlignTabStopPosition", "boolean", "true")]
    [InlineData("TreatSingleColumnBreakAsPageBreak", "boolean", "true")]
    [InlineData("UseFormerLineSpacing", "boolean", "false")]
    [InlineData("UseVariableWidthNBSP", "boolean", "false")]
    [InlineData("JustifyLinesWithShrinking", "boolean", "false")]
    [InlineData("MinRowHeightInclBorder", "boolean", "false")]
    [InlineData("DisableOffPagePositioning", "boolean", "false")]
    [InlineData("HyphenateURLs", "boolean", "false")]
    [InlineData("ImagePreferredDPI", "int", "0")]
    [InlineData("AutoFirstLineIndentDisregardLineSpace", "boolean", "true")]
    [InlineData("SmallCapsPercentage66", "boolean", "false")]
    [InlineData("PropLineSpacingShrinksFirstLine", "boolean", "true")]
    [InlineData("AddParaSpacingToTableCells", "boolean", "true")]
    [InlineData("AddParaLineSpacingToTableCells", "boolean", "true")]
    [InlineData("GutterAtTop", "boolean", "false")]
    [InlineData("PrinterIndependentLayout", "string", "disabled")]
    [InlineData("UseOldPrinterMetrics", "boolean", "false")]
    [InlineData("UnxForceZeroExtLeading", "boolean", "false")]
    [InlineData("MathBaselineAlignment", "boolean", "true")]
    [InlineData("OutlineLevelYieldsNumbering", "boolean", "true")]
    [InlineData("ApplyParagraphMarkFormatToNumbering", "boolean", "false")]
    [InlineData("ListLabelAlignmentIgnoresDirection", "boolean", "false")]
    public async Task DuplicateKnownPropertiesCannotOverrideEarlierValues(string name, string type, string value)
    {
        using var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, Group(Item(name, type, value) + Item(name, type, value))); await Invalid(input);
    }

    [Fact]
    public async Task LegacyPrinterMetricsIsNotMistakenForTheLayoutSelector()
    {
        using var baseline = Source("PrinterIndependentLayout", "string", "disabled");
        using var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, Group(Item("PrinterIndependentLayout", "string", "disabled")
            + Item("UseOldPrinterMetrics", "boolean", "true")));
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData("true", "1")]
    [InlineData("0", "false")]
    public async Task RetiredFlagsProduceTheSameOutputAsOmission(string printer, string outline)
    {
        const string body = "<text:h text:outline-level=\"1\">Heading</text:h><text:p>Body</text:p>";
        var stable = Item("UseOldNumbering", "boolean", "false");
        using var baseline = TextDocumentConversionTests.Package(body, "", "");
        using var input = TextDocumentConversionTests.Package(body, "", "");
        DocumentSettingsTests.AddSettings(baseline, Group(stable));
        DocumentSettingsTests.AddSettings(input, Group(stable + Item("UseOldPrinterMetrics", "boolean", printer)
            + Item("OutlineLevelYieldsNumbering", "boolean", outline)));
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData(null, "0", true)]
    [InlineData(null, "true", false)]
    [InlineData("true", "false", true)]
    [InlineData("true", "true", false)]
    [InlineData("false", "1", true)]
    public async Task LegacyUnixLeadingOnlyQualifiesWhenInactive(string? external, string legacy, bool qualifies)
    {
        const string body = "<text:p>Before<text:line-break/>After</text:p>";
        var setting = external is null ? "" : Item("AddExternalLeading", "boolean", external);
        using var baseline = TextDocumentConversionTests.Package(body, "", "");
        using var input = TextDocumentConversionTests.Package(body, "", "");
        DocumentSettingsTests.AddSettings(baseline, Group(setting));
        DocumentSettingsTests.AddSettings(input, Group(Item("UnxForceZeroExtLeading", "boolean", legacy) + setting));
        var expected = await TextDocumentConversionTests.ConvertBytes(baseline);
        if (qualifies)
        {
            Assert.Equal(expected, await TextDocumentConversionTests.ConvertBytes(input));
            return;
        }

        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("UnxForceZeroExtLeading=true", error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(expected, await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Fact]
    public async Task BothMathBaselineValuesAreInactiveInDocumentsWithoutEquations()
    {
        const string body = "<text:p>Before<text:line-break/>After</text:p>";
        using var baseline = TextDocumentConversionTests.Package(body, "", "");
        DocumentSettingsTests.AddSettings(baseline, Group(""));
        var expected = await TextDocumentConversionTests.ConvertBytes(baseline);
        foreach (var value in new[] { "true", "false" })
        {
            using var input = TextDocumentConversionTests.Package(body, "", "");
            DocumentSettingsTests.AddSettings(input, Group(Item("MathBaselineAlignment", "boolean", value)));
            Assert.Equal(expected, await TextDocumentConversionTests.ConvertBytes(input));
        }
    }

    [Theory]
    [InlineData("false")]
    [InlineData(" &#x9;1 ")]
    public async Task InvertBorderSpacingIsInactiveWithOnlyCellBorders(string value)
    {
        const string body = """
            <text:p>Before</text:p><table:table table:name="T"><table:table-column/><table:table-row>
            <table:table-cell table:style-name="Cell"><text:p>Keep</text:p></table:table-cell></table:table-row></table:table>
            """;
        const string automatic = """
            <style:style style:name="Cell" style:family="table-cell">
            <style:table-cell-properties fo:border="1pt solid #123456" fo:padding="3pt"/></style:style>
            """;
        using var baseline = TextDocumentConversionTests.Package(body, automatic, "");
        using var input = TextDocumentConversionTests.Package(body, automatic, "");
        DocumentSettingsTests.AddSettings(baseline, Group(""));
        DocumentSettingsTests.AddSettings(input, Group(Item("InvertBorderSpacing", "boolean", value)));
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData("fo:border-left=\"1pt solid #123456\"", true, true)]
    [InlineData("fo:padding-right=\"0.001pt\"", false, true)]
    [InlineData("style:shadow=\"#000000 2pt 3pt\"", false, true)]
    [InlineData("fo:border=\"none\" fo:padding=\"0.00in\" style:shadow=\"none\"", true, false)]
    public async Task InvertBorderSpacingReportsApplicableParagraphLayout(string attributes, bool named, bool applicable)
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        var style = "<style:style style:name=\"Frame\" style:family=\"paragraph\"><style:paragraph-properties "
            + attributes + "/></style:style>";
        using var baseline = Package();
        using var input = Package();
        DocumentSettingsTests.AddSettings(baseline, Group(""));
        DocumentSettingsTests.AddSettings(input, Group(Item("InvertBorderSpacing", "boolean", named ? "false" : "true")));

        var strict = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal(named ? "styles.xml" : "content.xml", strict.Diagnostic.Part);
        Assert.Contains("paragraph property", strict.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var baselineSink = new SpreadsheetConversionTests.DiagnosticSink();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await DocumentSettingsTests.Convert(baseline, UnsupportedContentHandling.AllowLossy, baselineSink),
            await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        if (applicable)
        {
            var warning = Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Part == "settings.xml");
            Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
            Assert.Contains("InvertBorderSpacing can change the text inset", warning.Message, StringComparison.Ordinal);
        }
        Assert.Equal(baselineSink.Diagnostics, sink.Diagnostics.Where(diagnostic => diagnostic.Part != "settings.xml"));
        Assert.Equal(baselineSink.Diagnostics.Count + (applicable ? 1 : 0), sink.Diagnostics.Count);

        MemoryStream Package() => TextDocumentConversionTests.Package(body, named ? "" : style, named ? "<office:styles>" + style + "</office:styles>" : "");
    }

    [Theory]
    [InlineData("boolean", "2")]
    [InlineData("string", "true")]
    public async Task InvertBorderSpacingRequiresAnOdfBoolean(string type, string value)
    {
        using var input = Source("InvertBorderSpacing", type, value);
        await Invalid(input);
    }

    [Fact]
    public async Task InvertBorderSpacingRejectsDuplicateDeclarations()
    {
        using var input = TextDocumentConversionTests.Package("<text:p>Keep</text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, Group(Item("InvertBorderSpacing", "boolean", "false") + Item("InvertBorderSpacing", "boolean", "true")));
        await Invalid(input);
    }

    [Fact]
    public async Task WhitespaceAndBooleanAliasesProduceIdenticalNativeBytes()
    {
        using var plain = Source("PrinterIndependentLayout", "string", "high-resolution"); using var spaced = Source("PrinterIndependentLayout", "string", " &#x9;high-resolution&#xA; ");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(plain), await TextDocumentConversionTests.ConvertBytes(spaced));
        using var boolean = Source("GutterAtTop", "boolean", "true"); using var numeric = Source("GutterAtTop", "boolean", "1");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(boolean), await TextDocumentConversionTests.ConvertBytes(numeric));
    }

    [Fact]
    public async Task SourceAdmissionAndCancellationPermitReplay()
    { var fixture = await FeatureFixtureSource.CreateAsync("layout-settings.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024); }

    [Theory]
    [InlineData("notes.odt.xml")]
    [InlineData("headers.odt.xml")]
    [InlineData("variables.odt.xml")]
    public async Task LayoutPoliciesShareTheExistingNotesHeaderAndVariableSettingsPart(string source)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(source); using var input = new MemoryStream(); input.Write(fixture.Input); input.Position = 0;
        DocumentSettingsTests.AddSettings(input, Group(Item("GutterAtTop", "boolean", "true") + Item("PrinterIndependentLayout", "string", "disabled")
            + Item("AddParaTableSpacing", "boolean", "false") + Item("BalanceSpacesAndIdeographicSpaces", "boolean", "true")));
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(ContentExpectations.CheckNative(path, Path.Combine(AppContext.BaseDirectory, "fixtures/expectations.json"), source.Split('.')[0]));
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { gutterAtTop = true, usePrinterMetrics = true, addParagraphTableSpacing = false, balanceHalfFullWidthSpaces = true })));
            using var zip = ZipFile.OpenRead(path); Assert.Single(zip.Entries, entry => entry.FullName == "word/settings.xml");
        });
    }

    private static MemoryStream Source(string name, string type, string value)
    { var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", ""); DocumentSettingsTests.AddSettings(input, Group(Item(name, type, value))); return input; }
    private static string Group(string items) => "<c:config-item-set c:name=\"app:configuration-settings\">" + items + "</c:config-item-set>";
    private static string Item(string name, string type, string value) => "<c:config-item c:name=\"" + name + "\" c:type=\"" + type + "\">" + value + "</c:config-item>";
    private static async Task Invalid(MemoryStream input)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("settings.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
        }
    }
    internal static async Task Inspect(byte[] bytes, Action<string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); }
        finally { File.Delete(path); }
    }
}

public sealed class DocumentLayoutSettingsFixture() : SemanticFeatureFixture("layout-settings.odt.xml", "features/layout-settings-expectations.json", ["layout-settings"]) { }

public sealed class DocumentLayoutSettingsIntentTests(DocumentLayoutSettingsFixture fixture) : IClassFixture<DocumentLayoutSettingsFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/layout-settings-expectations.json");

    [Fact]
    public async Task AuthoredBodyAndIndependentLayoutIntentSurvive()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "layout-settings"))); }

    [Theory]
    [InlineData("balanceSingleByteDoubleByteWidth", "0")]
    [InlineData("doNotUseHTMLParagraphAutoSpacing", "1")]
    [InlineData("usePrinterMetrics", "0")]
    [InlineData("gutterAtTop", "0")]
    [InlineData("balanceSingleByteDoubleByteWidth", "omit")]
    public async Task SchemaValidPolicyChangesFailIntentWithAllBodyTextIntact(string name, string value)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = TextDocumentConversionTests.Read(zip, "word/settings.xml"); var node = xml.Descendants(W + name).Single();
                if (value == "omit") { node.Remove(); } else { node.SetAttributeValue(W + "val", value); } Write(zip, "word/settings.xml", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.StartsWith("Document settings behavior differs: ", Assert.Single(ContentExpectations.Check(path, expected, "layout-settings")));
        });
    }

    [Fact]
    public async Task DroppedParagraphMarginFailsIntentWithNativePolicyIntact()
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
                var before = styles.Descendants(W + "spacing").Attributes(W + "before").Single(value => value.Value == "480");
                before.Value = "0";
                Write(zip, "word/styles.xml", styles);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Equal("Paragraph spacing differs: before", Assert.Single(ContentExpectations.Check(path, expected, "layout-settings")));
        });
    }

    [Fact]
    public async Task EquivalentNativeFlagsAndLiveSettingsFollowTheRelationship()
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput()); bytes.Position = 0;
        NativeDocumentMutation.Redirect(bytes, "settings.xml", "active-settings.xml", "settings");
        NativeDocumentMutation.Redirect(bytes, "document.xml", "active-document.xml", "officeDocument");
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/active-settings.xml");
            xml.Descendants(W + "doNotUseHTMLParagraphAutoSpacing").Single().Remove();
            foreach (var node in xml.Descendants().Where(n => (string?)n.Attribute(W + "val") == "1")) { node.SetAttributeValue(W + "val", "on"); }
            Write(zip, "word/active-settings.xml", xml);
        }
        await DocumentLayoutSettingsTests.Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "layout-settings")));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/active-settings.xml"); xml.Descendants(W + "usePrinterMetrics").Single().SetAttributeValue(W + "val", "0"); Write(zip, "word/active-settings.xml", xml);
        }
        await DocumentLayoutSettingsTests.Inspect(bytes.ToArray(), path => Assert.Contains("Document settings behavior differs: usePrinterMetrics", ContentExpectations.Check(path, Expectations, "layout-settings")));
    }

    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}
