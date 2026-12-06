using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentSettingsTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace C = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/settings-expectations.json");

    [Theory]
    [InlineData("writer-default.odt", false)]
    [InlineData("writer-odf13.odt", false)]
    [InlineData("writer-default.odt", true)]
    public async Task OrdinaryBuiltInHeadingsKeepTheirEditableOwners(string sourceName, bool disableDefaults)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        if (disableDefaults)
        {
            Change(source, "settings.xml", settings => Assert.Single(settings.Descendants(C + "config-item"),
                item => (string?)item.Attribute(C + "name") == "StylesNoDefault").Value = "true");
        }
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Single(diagnostics.Diagnostics, item => item.Message.Contains("StylesNoDefault", StringComparison.Ordinal));
        using var package = new ZipArchive(new MemoryStream(output));
        var styles = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!;
        var numbering = TextDocumentConversionTests.Read(package, "word/numbering.xml").Root!;
        string? Value(XElement? node, string key) => (string?)node?.Element(W + key)?.Attribute(W + "val");
        XElement? Named(string id) => styles.Elements(W + "style").SingleOrDefault(style => (string?)style.Attribute(W + "styleId") == id);
        if (disableDefaults)
        {
            Assert.Null(Named("Heading1"));
            Assert.Null(Named("Title"));
            Assert.Empty(numbering.Descendants(W + "pStyle"));
            return;
        }

        string? Owner(string name) => (string?)Assert.Single(styles.Elements(W + "style"), style => Value(style, "name") == name).Attribute(W + "styleId");
        var heading = Owner("Heading");
        var body = Owner("Body Text");
        var active = Assert.Single(numbering.Elements(W + "num"));
        var levels = Assert.Single(numbering.Elements(W + "abstractNum")).Elements(W + "lvl").ToArray();
        Assert.Equal(9, levels.Length);
        for (var level = 0; level < levels.Length; level++)
        {
            var id = "Heading" + (char)('1' + level);
            var style = Assert.IsType<XElement>(Named(id));
            Assert.Equal(heading, Value(style, "basedOn"));
            Assert.Equal(body, Value(style, "next"));
            Assert.Equal(level, (int?)style.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val"));
            var list = style.Element(W + "pPr")?.Element(W + "numPr");
            Assert.Equal((string?)active.Attribute(W + "numId"), Value(list, "numId"));
            Assert.Equal(id, Value(levels[level], "pStyle"));
            Assert.Equal("none", Value(levels[level], "numFmt"));
            Assert.Equal("", Value(levels[level], "lvlText"));
            Assert.Null(style.Element(W + "rPr")?.Element(W + "rFonts"));
        }
        Assert.Equal("36", Value(Named("Heading1")?.Element(W + "rPr"), "sz"));
        Assert.Equal("1", Value(Named("Heading4")?.Element(W + "rPr"), "i"));
        Assert.Equal("56", Value(Named("Title")?.Element(W + "rPr"), "sz"));
        Assert.Null(Named("Title")?.Element(W + "pPr")?.Element(W + "spacing"));
        Assert.Equal("center", Value(Named("Subtitle")?.Element(W + "pPr"), "jc"));
    }

    [Theory]
    [InlineData("writer-default.odt", "ordinary")]
    [InlineData("writer-odf13.odt", "quote-collision")]
    [InlineData("writer-odf13.odt", "body-indent-collision")]
    [InlineData("writer-default.odt", "disabled")]
    public async Task OrdinaryBodyEditingStylesKeepTheirLocalGeometryAndNamedParents(string sourceName, string policy)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        if (policy == "disabled")
        {
            Change(source, "settings.xml", settings => Assert.Single(settings.Descendants(C + "config-item"),
                item => (string?)item.Attribute(C + "name") == "StylesNoDefault").Value = "true");
        }
        else if (policy is "quote-collision" or "body-indent-collision")
        {
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            var name = policy == "quote-collision" ? "Quotations" : "Body Text Indent";
            Change(source, "styles.xml", styles => Assert.Single(styles.Descendants(office + "styles")).Add(
                new XElement(style + "style", new XAttribute(style + "name", "CustomBodyStyle"),
                    new XAttribute(style + "display-name", name), new XAttribute(style + "family", "paragraph"))));
        }

        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Single(diagnostics.Diagnostics, item => item.Message.Contains("StylesNoDefault", StringComparison.Ordinal));
        using var package = new ZipArchive(new MemoryStream(output));
        var styles = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!;
        string? Value(XElement? node, string key) => (string?)node?.Element(W + key)?.Attribute(W + "val");
        XElement? Named(string id) => styles.Elements(W + "style").SingleOrDefault(style => (string?)style.Attribute(W + "styleId") == id);
        string? Owner(string name) => (string?)Assert.Single(styles.Elements(W + "style"), style => Value(style, "name") == name).Attribute(W + "styleId");
        var quote = Named("WriterQuotations");
        var first = Named("BodyTextFirstIndent");
        var bodyIndent = Named("BodyTextIndent");
        Assert.Null(Named("WriterHangingIndent"));
        if (policy is "ordinary" or "body-indent-collision")
        {
            Assert.NotNull(quote);
            Assert.Equal(Owner("Normal"), Value(quote, "basedOn"));
            var paragraph = quote.Element(W + "pPr");
            Assert.Equal("567", (string?)paragraph?.Element(W + "ind")?.Attribute(W + "left"));
            Assert.Equal("567", (string?)paragraph?.Element(W + "ind")?.Attribute(W + "right"));
            Assert.Equal("283", (string?)paragraph?.Element(W + "spacing")?.Attribute(W + "after"));
            Assert.Null(quote.Element(W + "rPr"));
        }
        else { Assert.Null(quote); }
        if (policy != "disabled")
        {
            Assert.NotNull(first);
            Assert.Equal(Owner("Body Text"), Value(first, "basedOn"));
            var paragraph = first.Element(W + "pPr");
            Assert.Equal("283", (string?)paragraph?.Element(W + "ind")?.Attribute(W + "firstLine"));
            Assert.Null(paragraph?.Element(W + "spacing"));
            Assert.Null(first.Element(W + "rPr"));
        }
        else { Assert.Null(first); }
        if (policy is "ordinary" or "quote-collision")
        {
            Assert.NotNull(bodyIndent);
            Assert.Equal(Owner("Body Text"), Value(bodyIndent, "basedOn"));
            var paragraph = bodyIndent.Element(W + "pPr");
            Assert.Equal("283", (string?)paragraph?.Element(W + "ind")?.Attribute(W + "left"));
            Assert.Equal("0", (string?)paragraph?.Element(W + "ind")?.Attribute(W + "firstLine"));
            Assert.Null(paragraph?.Element(W + "spacing"));
            Assert.Null(bodyIndent.Element(W + "rPr"));
        }
        else { Assert.Null(bodyIndent); }
    }

    [Theory]
    [InlineData("writer-default.odt", false)]
    [InlineData("writer-odf13.odt", true)]
    public async Task DeclaredWriterBodyIndentKeepsOnlyInheritedWesternFaceEditable(string sourceName, bool localFace)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        const string role = "Text_20_body_20_indent", direct = "BodyFaceDirect";
        Change(source, "styles.xml", styles =>
        {
            var named = Assert.Single(styles.Descendants(office + "styles"));
            var child = new XElement(style + "style", new XAttribute(style + "name", role),
                new XAttribute(style + "display-name", "Text body indent"), new XAttribute(style + "family", "paragraph"),
                new XAttribute(style + "parent-style-name", "Text_20_body"), new XAttribute(style + "class", "text"),
                new XElement(style + "paragraph-properties", new XAttribute(fo + "margin-left", "0.499cm"),
                    new XAttribute(fo + "text-indent", "0in"), new XAttribute(style + "auto-text-indent", "false")));
            if (localFace) { child.Add(new XElement(style + "text-properties", new XAttribute(fo + "font-family", "'Liberation Serif'"))); }
            named.Add(child, new XElement(style + "style", new XAttribute(style + "name", direct),
                new XAttribute(style + "family", "text"),
                new XElement(style + "text-properties", new XAttribute(fo + "font-family", "'Liberation Mono'"))));
        });
        Change(source, "content.xml", content => Assert.Single(content.Descendants(office + "text")).Add(
            new XElement(text + "p", new XAttribute(text + "style-name", role), "Inherited owner 世界"),
            new XElement(text + "p", new XAttribute(text + "style-name", role),
                new XElement(text + "span", new XAttribute(text + "style-name", direct), "Explicit face"))));
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Single(diagnostics.Diagnostics, item => item.Message.Contains("StylesNoDefault", StringComparison.Ordinal));
        using var package = new ZipArchive(new MemoryStream(output));
        var declarations = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!.Elements(W + "style");
        string? Value(XElement element, string property) => (string?)element.Element(W + property)?.Attribute(W + "val");
        var owner = Assert.Single(declarations, item => Value(item, "name") == "Body Text");
        var childStyle = Assert.Single(declarations, item => Value(item, "name") == "Text body indent");
        Assert.Equal((string?)owner.Attribute(W + "styleId"), Value(childStyle, "basedOn"));
        Assert.Equal(localFace ? "Liberation Serif" : null, WesternFace(childStyle));
        Assert.Equal("NSimSun", (string?)childStyle.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "eastAsia"));
        var roleId = (string?)childStyle.Attribute(W + "styleId");
        var runs = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p")
            .Where(item => item.Element(W + "pPr")?.Element(W + "pStyle") is { } binding && (string?)binding.Attribute(W + "val") == roleId)
            .SelectMany(item => item.Elements(W + "r"));
        XElement ForText(string value) => Assert.Single(runs, run => ((string?)run.Element(W + "t"))?.Contains(value, StringComparison.Ordinal) == true);
        Assert.Equal(localFace ? "Liberation Serif" : null, WesternFace(ForText("Inherited owner")));
        Assert.Equal("Liberation Mono", WesternFace(ForText("Explicit face")));
        Assert.Equal("NSimSun", (string?)ForText("世界").Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "eastAsia"));
        Assert.NotNull(ForText("Inherited owner").Element(W + "rPr")?.Element(W + "sz"));
        string? WesternFace(XElement item) => (string?)item.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii");
    }

    [Theory]
    [InlineData("writer-default.odt", false)]
    [InlineData("writer-odf13.odt", true)]
    public async Task AppliedWriterStandardKeepsInheritedScriptFacesAndComplexSizeEditable(string sourceName, bool localTitleFace)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        const string direct = "ExplicitSameWesternFont";
        Change(source, "content.xml", content =>
        {
            var definitions = Assert.Single(content.Descendants(office + "automatic-styles"));
            if (localTitleFace)
            {
                var title = Assert.Single(definitions.Elements(style + "style"), item => (string?)item.Attribute(style + "name") == "P1");
                var properties = Assert.IsType<XElement>(title.Element(style + "text-properties"));
                properties.SetAttributeValue(fo + "font-family", "'Times New Roman'");
            }
            definitions.Add(new XElement(style + "style", new XAttribute(style + "name", direct),
                new XAttribute(style + "family", "text"),
                new XElement(style + "text-properties", new XAttribute(fo + "font-family", "'Times New Roman'"),
                    new XAttribute(style + "font-family-asian", "NSimSun"), new XAttribute(style + "font-size-complex", "12pt"))));
            Assert.Single(content.Descendants(office + "text")).Add(new XElement(text + "p",
                new XAttribute(text + "style-name", "Standard"), "Inherited before ",
                new XElement(text + "span", new XAttribute(text + "style-name", direct), "Explicit same face 字形"), " inherited after."));
        });
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Single(diagnostics.Diagnostics, item => item.Message.Contains("StylesNoDefault", StringComparison.Ordinal));
        using var package = new ZipArchive(new MemoryStream(output));
        var declarations = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!.Elements(W + "style");
        string? Value(XElement element, string property) => (string?)element.Element(W + property)?.Attribute(W + "val");
        var normal = Assert.Single(declarations, item => Value(item, "name") == "Normal");
        Assert.Equal("Times New Roman", Font(normal, "ascii"));
        var paragraphs = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p");
        XElement ForRun(string value) => Assert.Single(paragraphs.SelectMany(item => item.Elements(W + "r")),
            item => ((string?)item.Element(W + "t"))?.Contains(value, StringComparison.Ordinal) == true);
        var title = ForRun("Purchase note");
        var titleParent = Assert.IsType<XElement>(title.Parent).Element(W + "pPr");
        var titleStyle = Assert.Single(declarations,
            item => (string?)item.Attribute(W + "styleId") == Value(Assert.IsType<XElement>(titleParent), "pStyle"));
        Assert.Equal((string?)normal.Attribute(W + "styleId"), Value(titleStyle, "basedOn"));
        Assert.Equal(localTitleFace ? "Times New Roman" : null, Font(titleStyle, "ascii"));
        Assert.Equal(localTitleFace ? "Times New Roman" : null, Font(title, "ascii"));
        Assert.Equal("1", Value(Assert.IsType<XElement>(titleStyle.Element(W + "rPr")), "b"));
        Assert.Equal("24", Size(normal, "szCs"));
        Assert.Equal(localTitleFace ? "24" : null, Size(titleStyle, "szCs"));
        Assert.Equal(localTitleFace ? "24" : null, Size(title, "szCs"));
        Assert.Equal("24", Size(title, "sz"));
        Assert.Null(Size(ForRun("Deliver three widgets"), "szCs"));
        Assert.Equal("24", Size(ForRun("Deliver three widgets"), "sz"));
        Assert.Null(Font(ForRun("Deliver three widgets"), "ascii"));
        Assert.Equal("NSimSun", Font(ForRun("Deliver three widgets"), "eastAsia"));
        Assert.Equal("NSimSun", Font(normal, "eastAsia"));
        var asian = ForRun("世界");
        Assert.Null(Font(asian, "eastAsia"));
        var asianProperties = Assert.IsType<XElement>(asian.Element(W + "rPr"));
        Assert.Null(Value(asianProperties, "rStyle"));
        Assert.Equal("21", Value(asianProperties, "sz"));
        Assert.Equal("Lucida Sans", Font(asian, "cs"));
        var explicitAsian = ForRun("字形");
        Assert.Equal("NSimSun", Font(explicitAsian, "eastAsia"));
        Assert.NotNull(Value(Assert.IsType<XElement>(explicitAsian.Element(W + "rPr")), "rStyle"));
        Assert.Null(Font(ForRun("Keep the quoted price"), "hAnsi"));
        Assert.Null(Font(ForRun("Inherited before"), "ascii"));
        Assert.Equal("Times New Roman", Font(ForRun("Explicit same face"), "ascii"));
        Assert.Equal("24", Size(ForRun("Explicit same face"), "szCs"));
        Assert.Null(Size(ForRun("世界"), "szCs"));
        Assert.Null(Size(ForRun("inherited after."), "szCs"));
        Assert.Null(Font(ForRun("inherited after."), "hAnsi"));
        string? Size(XElement item, string property) => item.Element(W + "rPr") is { } properties ? Value(properties, property) : null;
        string? Font(XElement item, string script) => (string?)item.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + script);
    }

    [Theory]
    [InlineData("writer-default.odt", false)]
    [InlineData("writer-odf13.odt", true)]
    public async Task AppliedWriterStandardKeepsPairKerningEditable(string sourceName, bool localTitleFace)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        Change(source, "content.xml", content =>
        {
            var definitions = Assert.Single(content.Descendants(office + "automatic-styles"));
            if (localTitleFace)
            {
                var title = Assert.Single(definitions.Elements(style + "style"), item => (string?)item.Attribute(style + "name") == "P1");
                var properties = Assert.IsType<XElement>(title.Element(style + "text-properties"));
                properties.SetAttributeValue(fo + "font-family", "'Times New Roman'");
            }
            definitions.Add(new XElement(style + "style", new XAttribute(style + "name", "KernOn"), new XAttribute(style + "family", "text"),
                new XElement(style + "text-properties", new XAttribute(style + "letter-kerning", "true"))));
            definitions.Add(new XElement(style + "style", new XAttribute(style + "name", "KernOff"), new XAttribute(style + "family", "text"),
                new XElement(style + "text-properties", new XAttribute(style + "letter-kerning", "false"),
                    new XAttribute(fo + "letter-spacing", "1.5pt"))));
            Assert.Single(content.Descendants(office + "text")).Add(new XElement(text + "p",
                new XAttribute(text + "style-name", "Standard"), "Inherited AV ",
                new XElement(text + "span", new XAttribute(text + "style-name", "KernOn"), "Explicit AV on"),
                new XElement(text + "span", new XAttribute(text + "style-name", "KernOff"), "Explicit AV off")));
        });
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink());
        using var package = new ZipArchive(new MemoryStream(output));
        var declarations = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!.Elements(W + "style");
        string? Value(XElement? element, string property) => (string?)element?.Element(W + property)?.Attribute(W + "val");
        string? Threshold(XElement element) => Value(element.Element(W + "rPr"), "kern");
        var normal = Assert.Single(declarations, item => Value(item, "name") == "Normal");
        Assert.Equal("2", Threshold(normal));
        var paragraphs = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p");
        XElement ForRun(string value) => Assert.Single(paragraphs.SelectMany(item => item.Elements(W + "r")),
            item => ((string?)item.Element(W + "t"))?.Contains(value, StringComparison.Ordinal) == true);
        var title = ForRun("Purchase note");
        var titleStyleId = Value(Assert.IsType<XElement>(title.Parent).Element(W + "pPr"), "pStyle");
        var titleStyle = Assert.Single(declarations, item => (string?)item.Attribute(W + "styleId") == titleStyleId);
        Assert.Equal((string?)normal.Attribute(W + "styleId"), Value(titleStyle, "basedOn"));
        Assert.Equal(localTitleFace ? "2" : null, Threshold(titleStyle));
        Assert.Equal(localTitleFace ? "2" : null, Threshold(title));
        Assert.Null(Threshold(ForRun("Deliver three widgets")));
        Assert.Null(Threshold(ForRun("世界")));
        Assert.Null(Threshold(ForRun("Inherited AV")));
        Assert.Equal("2", Threshold(ForRun("Explicit AV on")));
        var explicitOff = ForRun("Explicit AV off");
        Assert.Equal("3277", Threshold(explicitOff));
        Assert.Equal("30", Value(explicitOff.Element(W + "rPr"), "spacing"));
    }

    [Theory]
    [InlineData("writer-default.odt", true, false)]
    [InlineData("writer-odf13.odt", true, true)]
    [InlineData("writer-odf13.odt", false, false)]
    [InlineData("writer-default.odt", false, false)]
    [InlineData("writer-default.odt", false, true)]
    public async Task AppliedWriterCaptionKeepsItsInheritedWesternFaceEditable(string sourceName, bool applied, bool localFace)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        const string role = "Caption", direct = "ExplicitCaptionFace";
        if (applied || localFace)
        {
            Change(source, "styles.xml", styles =>
            {
                var named = Assert.Single(styles.Descendants(office + "styles"));
                if (localFace)
                {
                    var caption = Assert.Single(named.Elements(style + "style"), item => (string?)item.Attribute(style + "name") == role);
                    var properties = Assert.IsType<XElement>(caption.Element(style + "text-properties"));
                    properties.SetAttributeValue(fo + "font-family", "'Liberation Serif'");
                }
                if (applied)
                {
                    named.Add(new XElement(style + "style", new XAttribute(style + "name", direct),
                        new XAttribute(style + "family", "text"),
                        new XElement(style + "text-properties", new XAttribute(fo + "font-family", "'Times New Roman'"))));
                }
            });
        }
        if (applied)
        {
            Change(source, "content.xml", content => Assert.Single(content.Descendants(office + "text")).Add(
                new XElement(text + "p", new XAttribute(text + "style-name", role), "Inherited caption 世界"),
                new XElement(text + "p", new XAttribute(text + "style-name", role),
                    new XElement(text + "span", new XAttribute(text + "style-name", direct), "Explicit same caption face"))));
        }
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Single(diagnostics.Diagnostics, item => item.Message.Contains("StylesNoDefault", StringComparison.Ordinal));
        using var package = new ZipArchive(new MemoryStream(output));
        var declarations = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!.Elements(W + "style");
        string? Value(XElement element, string property) => (string?)element.Element(W + property)?.Attribute(W + "val");
        var namedCaption = Assert.Single(declarations, item => Value(item, "name") == role);
        var format = Assert.IsType<XElement>(namedCaption.Element(W + "pPr"));
        Assert.Equal("1", Value(format, "suppressLineNumbers"));
        Assert.Equal("120", (string?)format.Element(W + "spacing")?.Attribute(W + "before"));
        Assert.Equal("120", (string?)format.Element(W + "spacing")?.Attribute(W + "after"));
        var western = localFace ? "Liberation Serif" : null;
        Assert.Equal(western, Font(namedCaption, "ascii"));
        Assert.Equal(western, Font(namedCaption, "hAnsi"));
        Assert.Equal("NSimSun", Font(namedCaption, "eastAsia"));
        Assert.Equal("Lucida Sans", Font(namedCaption, "cs"));
        XElement Parent(XElement roleStyle) => Assert.Single(declarations,
            item => (string?)item.Attribute(W + "styleId") == Value(roleStyle, "basedOn"));
        var owner = Parent(namedCaption);
        if ((string?)owner.Attribute(W + "styleId") == "LineNumberEligibleBase")
        {
            Assert.Null(owner.Element(W + "rPr"));
            owner = Parent(owner);
        }
        Assert.True(Value(owner, "name") is "Normal" or "Standard");
        var roleId = (string?)namedCaption.Attribute(W + "styleId");
        var runs = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p")
            .Where(item => item.Element(W + "pPr") is { } properties && Value(properties, "pStyle") == roleId)
            .SelectMany(item => item.Elements(W + "r"));
        if (!applied) { Assert.Empty(runs); return; }
        XElement ForText(string value) => Assert.Single(runs, run => ((string?)run.Element(W + "t"))?.Contains(value, StringComparison.Ordinal) == true);
        Assert.Equal(western, Font(ForText("Inherited caption"), "ascii"));
        Assert.Equal("Times New Roman", Font(ForText("Explicit same caption face"), "ascii"));
        Assert.Equal("NSimSun", Font(ForText("世界"), "eastAsia"));
        string? Font(XElement item, string script) => (string?)item.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + script);
    }

    [Theory]
    [InlineData("writer-default.odt", null)]
    [InlineData("writer-odf13.odt", null)]
    [InlineData("writer-default.odt", "Times New Roman")]
    public async Task DeclaredWriterListKeepsItsInheritedWesternFaceEditable(string sourceName, string? localFace)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        if (localFace is not null)
        {
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
            Change(source, "styles.xml", styles =>
            {
                var list = Assert.Single(styles.Descendants(style + "style"), item => (string?)item.Attribute(style + "name") == "List");
                var text = Assert.IsType<XElement>(list.Element(style + "text-properties"));
                text.SetAttributeValue(fo + "font-family", $"'{localFace}'");
            });
        }
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Single(diagnostics.Diagnostics, item => item.Message.Contains("StylesNoDefault", StringComparison.Ordinal));
        using var package = new ZipArchive(new MemoryStream(output));
        var declarations = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!.Elements(W + "style");
        string? Value(XElement item, string property) => (string?)item.Element(W + property)?.Attribute(W + "val");
        var listRole = Assert.Single(declarations, item => Value(item, "name") == "List");
        var owner = Assert.Single(declarations, item => Value(item, "name") == "Body Text");
        Assert.Equal((string?)owner.Attribute(W + "styleId"), Value(listRole, "basedOn"));
        var pPr = Assert.IsType<XElement>(listRole.Element(W + "pPr"));
        Assert.Null(pPr.Element(W + "numPr"));
        var spacing = Assert.IsType<XElement>(pPr.Element(W + "spacing"));
        Assert.Equal("276", (string?)spacing.Attribute(W + "line"));
        Assert.Equal("auto", (string?)spacing.Attribute(W + "lineRule"));
        var fonts = Assert.IsType<XElement>(listRole.Element(W + "rPr")?.Element(W + "rFonts"));
        Assert.Equal(localFace, (string?)fonts.Attribute(W + "ascii"));
        Assert.Equal(localFace, (string?)fonts.Attribute(W + "hAnsi"));
        Assert.Equal("NSimSun", (string?)fonts.Attribute(W + "eastAsia"));
        Assert.Equal("Lucida Sans", (string?)fonts.Attribute(W + "cs"));
        var listId = (string?)listRole.Attribute(W + "styleId");
        var body = TextDocumentConversionTests.Read(package, "word/document.xml");
        Assert.DoesNotContain(body.Descendants(W + "pStyle"), item => (string?)item.Attribute(W + "val") == listId);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Times New Roman")]
    public async Task AppliedWriterListTextKeepsTheWesternFaceOwnerWithoutChangingNumbering(bool explicitLocalFace, string? western)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", "writer-default.odt")));
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        Change(source, "styles.xml", styles =>
        {
            var named = Assert.Single(styles.Descendants(office + "styles"));
            if (explicitLocalFace)
            {
                var list = Assert.Single(named.Elements(style + "style"), item => (string?)item.Attribute(style + "name") == "List");
                Assert.IsType<XElement>(list.Element(style + "text-properties")).SetAttributeValue(fo + "font-family", "'Times New Roman'");
            }
            named.Add(new XElement(text + "list-style", new XAttribute(style + "name", "Numbering_20_123"),
                new XElement(text + "list-level-style-number", new XAttribute(text + "level", 1),
                    new XAttribute(style + "num-format", "1"), new XAttribute(style + "num-suffix", "."),
                    new XElement(style + "list-level-properties", new XAttribute(text + "list-level-position-and-space-mode", "label-alignment"),
                        new XElement(style + "list-level-label-alignment", new XAttribute(text + "label-followed-by", "listtab"),
                            new XAttribute(text + "list-tab-stop-position", "0.2756in"),
                            new XAttribute(fo + "text-indent", "-0.2756in"), new XAttribute(fo + "margin-left", "0.5236in"))))));
        });
        Change(source, "content.xml", content =>
        {
            Assert.Single(content.Descendants(office + "automatic-styles")).Add(
                new XElement(style + "style", new XAttribute(style + "name", "AppliedList"), new XAttribute(style + "family", "paragraph"),
                    new XAttribute(style + "parent-style-name", "List"), new XAttribute(style + "list-style-name", "Numbering_20_123")),
                new XElement(style + "style", new XAttribute(style + "name", "InlineListFace"), new XAttribute(style + "family", "text"),
                    new XElement(style + "text-properties", new XAttribute(fo + "font-family", "'Liberation Mono'"))));
            Assert.Single(content.Descendants(office + "text")).Add(
                new XElement(text + "p", new XAttribute(text + "style-name", "List"), "Plain List text ",
                    new XElement(text + "span", new XAttribute(text + "style-name", "InlineListFace"), "explicit span")),
                new XElement(text + "list", new XAttribute(text + "style-name", "Numbering_20_123"),
                    new XElement(text + "list-item", new XElement(text + "p", new XAttribute(text + "style-name", "AppliedList"), "Numbered one")),
                    new XElement(text + "list-item", new XElement(text + "p", new XAttribute(text + "style-name", "AppliedList"), "Numbered two"))));
        });
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        await TextDocumentHeadingTests.Inspect(output, path =>
        {
            using var package = ZipFile.OpenRead(path);
            var paragraphs = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p").ToArray();
            var markers = new[] { "Plain List text explicit span", "Numbered one", "Numbered two" };
            var selected = markers.Select(label => Assert.Single(paragraphs, node => TextDocumentConversionTests.Text(node) == label)).ToArray();
            Assert.Collection(selected.SelectMany(node => node.Elements(W + "r")),
                run => CheckFace(run, western), run => CheckFace(run, "Liberation Mono"),
                run => CheckFace(run, western), run => CheckFace(run, western));
            var styles = TextDocumentConversionTests.Read(package, "word/styles.xml").Descendants(W + "style").ToArray();
            var automatic = Assert.Single(styles, node => (string?)node.Element(W + "name")?.Attribute(W + "val") == "AppliedList");
            CheckFace(automatic, western);
            var numbers = DocumentNumbering.Labels(path);
            Assert.Equal(new[] { null, "1.", "2." }, selected.Select(node => numbers[Array.IndexOf(paragraphs, node)]));
        });

        static void CheckFace(XElement carrier, string? expected)
        {
            var fonts = carrier.Element(W + "rPr")?.Element(W + "rFonts");
            Assert.Equal(expected, (string?)fonts?.Attribute(W + "ascii"));
            Assert.Equal(expected, (string?)fonts?.Attribute(W + "hAnsi"));
            Assert.Equal("NSimSun", (string?)fonts?.Attribute(W + "eastAsia"));
        }
    }

    [Theory]
    [InlineData("writer-default.odt", false, "1.4173in")]
    [InlineData("writer-odf13.odt", true, "1.4173in")]
    [InlineData("writer-odf13.odt", false, "0in")]
    public async Task DeclaredWriterHangingIndentKeepsOnlyItsAbsoluteLeftStopEditable(string sourceName, bool relative, string position)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        const string role = "Hanging_20_indent", marker = "Hanging marker";
        Change(source, "settings.xml", settings => Assert.Single(settings.Descendants(C + "config-item"),
            item => (string?)item.Attribute(C + "name") == "TabsRelativeToIndent").Value = relative ? "true" : "false");
        Change(source, "styles.xml", styles => Assert.Single(styles.Descendants(office + "styles")).Add(
            new XElement(style + "style", new XAttribute(style + "name", role),
                new XAttribute(style + "display-name", "Hanging indent"), new XAttribute(style + "family", "paragraph"),
                new XAttribute(style + "parent-style-name", "Text_20_body"), new XAttribute(style + "class", "text"),
                new XElement(style + "paragraph-properties", new XAttribute(fo + "margin-left", "0.3937in"),
                    new XAttribute(fo + "text-indent", "-0.1965in"), new XAttribute(style + "auto-text-indent", "false"),
                    new XElement(style + "tab-stops", new XElement(style + "tab-stop", new XAttribute(style + "position", position)))))));
        Change(source, "content.xml", content => Assert.Single(content.Descendants(office + "text")).Add(
            new XElement(text + "p", new XAttribute(text + "style-name", role), "Invoice A-2026", new XElement(text + "tab"), marker)));
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        if (relative)
        { Assert.Contains(diagnostics.Diagnostics, item => item.Message.Contains("indent-relative automatic tab grid", StringComparison.Ordinal)); }
        using var package = new ZipArchive(new MemoryStream(output));
        var declarations = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!.Elements(W + "style");
        string? Value(XElement element, string property) => (string?)element.Element(W + property)?.Attribute(W + "val");
        var named = Assert.Single(declarations, item => Value(item, "name") == "Hanging indent");
        var namedProperties = Assert.IsType<XElement>(named.Element(W + "pPr"));
        var namedTabs = Assert.IsType<XElement>(namedProperties.Element(W + "tabs"));
        var paragraph = Assert.Single(TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p"),
            item => item.Descendants(W + "t").Any(run => (string?)run == marker));
        var directProperties = Assert.IsType<XElement>(paragraph.Element(W + "pPr"));
        Assert.Equal((string?)named.Attribute(W + "styleId"), Value(directProperties, "pStyle"));
        Assert.Equal(namedProperties.Element(W + "ind")?.ToString(), directProperties.Element(W + "ind")?.ToString());
        Assert.Single(paragraph.Elements(W + "r").Elements(W + "tab"));
        if (!relative && position != "0in")
        {
            Assert.Null(directProperties.Element(W + "tabs"));
            Assert.Contains(namedTabs.Elements(W + "tab"),
                stop => (string?)stop.Attribute(W + "val") == "left" && (string?)stop.Attribute(W + "pos") == "2041");
        }
        else { Assert.Equal(namedTabs.ToString(), directProperties.Element(W + "tabs")?.ToString()); }
    }

    [Theory]
    [InlineData("writer-default.odt", "html", true)]
    [InlineData("writer-odf13.odt", "text", false)]
    public async Task DeclaredWriterPreformattedTextKeepsItsWesternFaceEditable(string sourceName, string classification, bool inheritsFace)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        const string role = "Preformatted_20_Text", direct = "ExplicitCodeFace", western = "Courier New";
        Change(source, "styles.xml", styles => Assert.Single(styles.Descendants(office + "styles")).Add(
            new XElement(style + "style", new XAttribute(style + "name", role),
                new XAttribute(style + "display-name", "Preformatted Text"), new XAttribute(style + "family", "paragraph"),
                new XAttribute(style + "parent-style-name", "Standard"), new XAttribute(style + "class", classification),
                new XElement(style + "paragraph-properties", new XAttribute(fo + "margin-top", "0in"),
                    new XAttribute(fo + "margin-bottom", "0in"), new XAttribute(style + "contextual-spacing", "false")),
                new XElement(style + "text-properties", new XAttribute(fo + "font-family", "'Courier New'"),
                    new XAttribute(style + "font-family-asian", "'Liberation Mono'"),
                    new XAttribute(style + "font-family-complex", "'Liberation Mono'"), new XAttribute(fo + "font-size", "10pt"))),
            new XElement(style + "style", new XAttribute(style + "name", direct), new XAttribute(style + "family", "text"),
                new XElement(style + "text-properties", new XAttribute(fo + "font-family", "'Times New Roman'")))));
        Change(source, "content.xml", content => Assert.Single(content.Descendants(office + "text")).Add(
            new XElement(text + "p", new XAttribute(text + "style-name", role), "Preformatted",
                new XElement(text + "s", new XAttribute(text + "c", 2)), "code",
                new XElement(text + "span", new XAttribute(text + "style-name", direct), "explicit face")),
            new XElement(text + "p", new XAttribute(text + "style-name", role), "世界")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Single(sink.Diagnostics, item => item.Message.Contains("StylesNoDefault", StringComparison.Ordinal));
        Assert.Single(sink.Diagnostics, item => item.Part == "styles.xml" && item.Message.Contains("style:1.0}class", StringComparison.Ordinal));
        using var package = new ZipArchive(new MemoryStream(output));
        var declarations = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!.Elements(W + "style");
        string? Value(XElement element, string property) => (string?)element.Element(W + property)?.Attribute(W + "val");
        string? Face(XElement element, string script) => (string?)element.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + script);
        var named = Assert.Single(declarations, item => Value(item, "name") == "Preformatted Text");
        Assert.Equal(western, Face(named, "ascii"));
        var id = (string?)named.Attribute(W + "styleId");
        var runs = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p")
            .Where(item => item.Element(W + "pPr") is { } properties && Value(properties, "pStyle") == id)
            .SelectMany(item => item.Elements(W + "r"));
        XElement ForText(string value) => Assert.Single(runs, run => (string?)run.Element(W + "t") == value);
        Assert.Equal(inheritsFace ? null : western, Face(ForText("Preformatted  code"), "ascii"));
        Assert.Equal(inheritsFace ? null : western, Face(ForText("Preformatted  code"), "hAnsi"));
        Assert.Equal("Times New Roman", Face(ForText("explicit face"), "ascii"));
        Assert.Equal("Liberation Mono", Face(ForText("世界"), "eastAsia"));
    }

    [Theory]
    [InlineData("writer-default.odt", false)]
    [InlineData("writer-odf13.odt", true)]
    public async Task DeclaredWriterInternetLinkKeepsNamedPaintUnlessNativeRoleIsOccupied(string sourceName, bool occupied)
    {
        using var source = Copy(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)));
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        XNamespace lo = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
        XNamespace xlink = "http://www.w3.org/1999/xlink";
        const string ordinary = "Internet_20_link", visited = "Visited_20_Internet_20_Link", direct = "ExplicitLinkPaint";
        const string url = "https://example.invalid/writer-link-style";
        Change(source, "styles.xml", styles =>
        {
            var named = Assert.Single(styles.Descendants(office + "styles"));
            named.Add(Paint(ordinary, "Internet link", "#682382", "single"),
                Paint(visited, "Visited Internet Link", "#6e571b", "single"), Paint(direct, direct, "#126550", "double"));
            if (occupied) { named.Add(Paint("MyLinkStyle", "Hyperlink", "#ffffff", "single")); }
        });
        Change(source, "content.xml", content => Assert.Single(content.Descendants(office + "text")).Add(
            new XElement(text + "p", Link("Owned ordinary link")),
            new XElement(text + "p", Link(new XElement(text + "span", new XAttribute(text + "style-name", direct), "Owned direct link")))));
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Equal(2, diagnostics.Diagnostics.Count(item => item.Message.Contains("separate visited-link style", StringComparison.Ordinal)));
        using var package = new ZipArchive(new MemoryStream(output));
        var declarations = TextDocumentConversionTests.Read(package, "word/styles.xml").Root!.Elements(W + "style");
        string? Value(XElement element, string property) => (string?)element.Element(W + property)?.Attribute(W + "val");
        var named = Assert.Single(declarations, item => Value(item, "name") == (occupied ? "Internet link" : "Hyperlink"));
        var links = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "hyperlink");
        XElement ForText(string value) => Assert.IsType<XElement>(Assert.Single(links,
            link => link.Descendants(W + "t").Any(node => node.Value == value)).Descendants(W + "rPr").Single());
        var owned = ForText("Owned ordinary link");
        var explicitPaint = ForText("Owned direct link");
        Assert.Equal((string?)named.Attribute(W + "styleId"), Value(owned, "rStyle"));
        Assert.Equal(occupied ? "682382" : null, Value(owned, "color"));
        Assert.Equal(occupied ? "single" : null, Value(owned, "u"));
        Assert.Equal("682382", Value(Assert.IsType<XElement>(named.Element(W + "rPr")), "color"));
        Assert.Equal("126550", Value(explicitPaint, "color"));
        Assert.Equal("double", Value(explicitPaint, "u"));
        Assert.Single(TextDocumentConversionTests.Read(package, "word/_rels/document.xml.rels").Root!.Elements(),
            item => (string?)item.Attribute("Target") == url);
        XElement Paint(string name, string display, string color, string line) => new(style + "style",
            new XAttribute(style + "name", name), new XAttribute(style + "display-name", display), new XAttribute(style + "family", "text"),
            new XElement(style + "text-properties", new XAttribute(fo + "color", color), new XAttribute(lo + "opacity", "100%"),
                new XAttribute(style + "text-underline-style", "solid"), new XAttribute(style + "text-underline-width", "auto"), new XAttribute(style + "text-underline-type", line),
                new XAttribute(style + "text-underline-color", "font-color")));
        XElement Link(object content) => new(text + "a", new XAttribute(xlink + "type", "simple"), new XAttribute(xlink + "href", url),
            new XAttribute(text + "style-name", ordinary), new XAttribute(text + "visited-style-name", visited), content);
    }

    [Theory]
    [InlineData(null, "0")]
    [InlineData("footnote", "false")]
    [InlineData("endnote", " 1 ")]
    public async Task InactiveOrContinuousWriterEndnotesUseNativeFlow(string? noteClass, string value)
    {
        using var baseline = EndnoteSource(noteClass, "");
        using var input = EndnoteSource(noteClass, Item("ContinuousEndnotes", "boolean", value));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Fact]
    public async Task SeparateWriterEndnotesRequireLossPermissionAndStayEditable()
    {
        using var baseline = EndnoteSource("endnote", Item("ContinuousEndnotes", "boolean", "true"));
        using var input = EndnoteSource("endnote", Item("ContinuousEndnotes", "boolean", "false"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.StartsWith("ContinuousEndnotes=false", error.Diagnostic.Message);
        input.Position = 0;
        sink = new();
        var target = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, new()), target);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var zip = new ZipArchive(new MemoryStream(target));
        Assert.Contains(TextDocumentConversionTests.Read(zip, "word/endnotes.xml").Descendants(W + "t"), node => node.Value == "Note body.");
    }

    [Theory]
    [InlineData("short", "0", false)]
    [InlineData("boolean", "off", false)]
    [InlineData("boolean", "true", true)]
    public async Task EndnotePlacementRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        var item = Item("ContinuousEndnotes", type, value);
        using var input = EndnoteSource(null, duplicate ? item + item : item);
        await AssertSettingsFailureUnderBothPolicies(input, ConversionFailure.InvalidInput, "settings.xml");
    }

    private static MemoryStream EndnoteSource(string? noteClass, string items)
    {
        var note = noteClass is null ? "" : $"<text:note text:note-class=\"{noteClass}\"><text:note-citation>1</text:note-citation>"
            + "<text:note-body><text:p>Note body.</text:p></text:note-body></text:note>";
        var input = TextDocumentConversionTests.Package("<text:p>Body" + note + "</text:p>", "", "");
        AddSettings(input, Group("configuration-settings", items));
        return input;
    }

    [Theory]
    [InlineData("true")]
    [InlineData("0")]
    public async Task ChartRefreshWithoutAChartLeavesThePackageUnchanged(string value)
    {
        using var baseline = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        using var source = Source(Group("configuration-settings", Item("ChartAutoUpdate", "boolean", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("short", "1", false)]
    [InlineData("boolean", "yes", false)]
    [InlineData("boolean", "true", true)]
    public async Task ChartRefreshRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        var item = Item("ChartAutoUpdate", type, value);
        using var source = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Theory]
    [InlineData("true")]
    [InlineData(" &#x9;0 ")]
    public async Task DropCapPunctuationWithoutDropCapsMatchesOmission(string value)
    {
        var chartRefresh = Item("ChartAutoUpdate", "boolean", "false");
        using var baseline = Source(Group("configuration-settings", chartRefresh));
        using var source = Source(Group("configuration-settings", chartRefresh + Item("DropCapPunctuation", "boolean", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline),
            await Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("string", "true", false)]
    [InlineData("boolean", "yes", false)]
    [InlineData("boolean", "false", true)]
    public async Task DropCapPunctuationRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        var item = Item("DropCapPunctuation", type, value);
        using var source = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task DropCapPunctuationRetainsTheDropCapDiagnostic(string value)
    {
        const string body = """<text:p text:style-name="Cap">“Alpha keeps its complete text.</text:p>""";
        const string style = """
            <office:styles>
              <style:style style:name="Cap" style:family="paragraph">
                <style:paragraph-properties><style:drop-cap style:lines="3" style:length="1"/></style:paragraph-properties>
              </style:style>
            </office:styles>
            """;
        using var baseline = TextDocumentConversionTests.Package(body, "", style);
        using var source = TextDocumentConversionTests.Package(body, "", style);
        AddSettings(source, Group("configuration-settings", Item("DropCapPunctuation", "boolean", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("drop-cap", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        source.Position = 0;
        sink.Diagnostics.Clear();
        var baselineSink = new SpreadsheetConversionTests.DiagnosticSink();
        var converted = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.AllowLossy, baselineSink),
            converted);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(Assert.Single(baselineSink.Diagnostics), warning);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, warning);
        using var package = new ZipArchive(new MemoryStream(converted));
        Assert.Equal("“Alpha keeps its complete text.",
            TextDocumentConversionTests.Text(TextDocumentConversionTests.Read(package, "word/document.xml").Root!));
    }

    [Theory]
    [InlineData(" &#x9;+000 ")]
    [InlineData("-2147483648")]
    public async Task NonpositivePreferredImageDpiUsesTheDefaultInsertionPolicy(string value)
    {
        using var baseline = Source(Group("configuration-settings", ""));
        using var source = Source(Group("configuration-settings", Item("ImagePreferredDPI", "int", value)));
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await TextDocumentConversionTests.ConvertBytes(source));
    }

    [Fact]
    public async Task PositivePreferredImageDpiRequiresLossPermissionEvenBeforeInsertingAPicture()
    {
        using var baseline = Source(Group("configuration-settings", ""));
        using var source = Source(Group("configuration-settings", Item("ImagePreferredDPI", "int", "144")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("ImagePreferredDPI", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        source.Position = 0;
        sink.Diagnostics.Clear();
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData("string", "0")]
    [InlineData("int", "0.0")]
    [InlineData("int", "2147483648")]
    [InlineData("int", "-2147483649")]
    public async Task PreferredImageDpiRequiresASignedInteger(string type, string value)
    {
        using var source = Source(Group("configuration-settings", Item("ImagePreferredDPI", type, value)));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData(" &#x9;+003 ")]
    public async Task WriterLinkUpdateModeMatchesOmission(string mode)
    {
        using var baseline = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        using var source = Source(Group("configuration-settings", Item("LinkUpdateMode", "short", mode)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("int", "1", false)]
    [InlineData("short", "1.0", false)]
    [InlineData("short", "-1", false)]
    [InlineData("short", "4", false)]
    [InlineData("short", "1", true)]
    public async Task WriterLinkUpdateModeRequiresOneTypedValueInRange(string type, string mode, bool duplicate)
    {
        var item = Item("LinkUpdateMode", type, mode);
        using var source = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Fact]
    public async Task WriterLinkUpdateModeRetainsTheLinkedSectionDiagnostic()
    {
        const string body = """
            <text:section text:name="Linked">
              <text:section-source xlink:type="simple" xlink:href="linked.odt"/>
              <text:p>Cached section text</text:p>
            </text:section>
            """;
        using var baseline = TextDocumentConversionTests.Package(body, "", "");
        using var source = TextDocumentConversionTests.Package(body, "", "");
        AddSettings(source, Group("configuration-settings", Item("LinkUpdateMode", "short", "2")));
        var baselineSink = new SpreadsheetConversionTests.DiagnosticSink();
        var sourceSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sourceSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Equal(error.Diagnostic, Assert.Single(sourceSink.Diagnostics));

        source.Position = 0;
        sourceSink.Diagnostics.Clear();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.AllowLossy, baselineSink),
            await Convert(source, UnsupportedContentHandling.AllowLossy, sourceSink));
        Assert.Equal(Assert.Single(baselineSink.Diagnostics), Assert.Single(sourceSink.Diagnostics));
    }

    [Theory]
    [InlineData("false")]
    [InlineData(" &#x9;0 ")]
    public async Task DisabledWriterLabelEditingMatchesOmission(string value)
    {
        using var baseline = Source(Group("configuration-settings", ""));
        using var source = Source(Group("configuration-settings", Item("IsLabelDocument", "boolean", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriterLabelEditingRetainsTheLinkedSectionFallback(bool synchronized)
    {
        const string body = """
            <text:section text:name="Original"><text:p>Source label</text:p></text:section>
            <text:section text:name="Linked">
              <text:section-source text:section-name="Original"/>
              <text:p>Cached label</text:p>
            </text:section>
            """;
        using var baseline = TextDocumentConversionTests.Package(body, "", "");
        using var source = TextDocumentConversionTests.Package(body, "", "");
        AddSettings(source, Group("configuration-settings", Item("IsLabelDocument", "boolean", synchronized ? "true" : "false")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await Convert(baseline, UnsupportedContentHandling.AllowLossy, sink);
        var sectionWarning = Assert.Single(sink.Diagnostics);
        Assert.Equal("content.xml", sectionWarning.Part);
        sink.Diagnostics.Clear();

        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        if (synchronized)
        {
            Assert.Equal("settings.xml", error.Diagnostic.Part);
            Assert.Contains("IsLabelDocument=true", error.Diagnostic.Message, StringComparison.Ordinal);
        }
        else { Assert.Equal(sectionWarning with { Severity = ConversionDiagnosticSeverity.Error }, error.Diagnostic); }

        source.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(expected, bytes);
        Assert.Equal(synchronized ? [error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, sectionWarning] : [sectionWarning],
            sink.Diagnostics);
        using var package = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal(new[] { "Source label", "Cached label" },
            TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "t").Select(run => run.Value));
    }

    [Theory]
    [InlineData("string", "false", false)]
    [InlineData("boolean", "YES", false)]
    [InlineData("boolean", "false", true)]
    public async Task WriterLabelEditingRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        var item = Item("IsLabelDocument", type, value);
        using var source = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Theory]
    [InlineData("string", "false", false)]
    [InlineData("boolean", "YES", false)]
    [InlineData("boolean", "false", true)]
    public async Task WriterOldNumberingRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        var item = Item("UseOldNumbering", type, value);
        using var source = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Theory]
    [InlineData("false")]
    [InlineData(" &#x9;0 ")]
    public async Task DisabledNumberingFontInheritanceUsesNativeNumbering(string value)
    {
        using var baseline = NumberingFontSource("");
        using var source = NumberingFontSource(Item("DoNotResetParaAttrsForNumFont", "boolean", value));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, sink), output);
        Assert.Empty(sink.Diagnostics);
        using var package = new ZipArchive(new MemoryStream(output));
        Assert.NotNull(package.GetEntry("word/numbering.xml"));
        Assert.Null(package.GetEntry("word/settings.xml"));
    }

    [Fact]
    public async Task EnabledNumberingFontInheritanceRequiresLossPermission()
    {
        using var source = NumberingFontSource(Item("DoNotResetParaAttrsForNumFont", "boolean", "true"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.StartsWith("DoNotResetParaAttrsForNumFont=true", error.Diagnostic.Message);
        source.Position = 0;
        sink.Diagnostics.Clear();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var baseline = NumberingFontSource("");
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), output);
    }

    [Theory]
    [InlineData("short", "0", false)]
    [InlineData("boolean", "no", false)]
    [InlineData("boolean", "false", true)]
    public async Task NumberingFontInheritanceRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        var item = Item("DoNotResetParaAttrsForNumFont", type, value);
        using var source = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    private static MemoryStream NumberingFontSource(string item)
    {
        var input = TextDocumentConversionTests.Package("""
            <text:list text:style-name="N"><text:list-item><text:p text:style-name="Rich">item</text:p></text:list-item></text:list>
            """, "", """
            <office:styles>
              <style:style style:name="Rich" style:family="paragraph">
                <style:text-properties fo:font-weight="bold" fo:font-style="italic" style:text-underline-style="solid"/>
              </style:style>
              <text:list-style style:name="N"><text:list-level-style-bullet text:level="1" text:bullet-char="•"/></text:list-style>
            </office:styles>
            """);
        AddSettings(input, Group("configuration-settings", item));
        return input;
    }

    [Theory]
    [InlineData("false", null)]
    [InlineData("true", null)]
    [InlineData(" 0 ", "false")]
    [InlineData("1", " 0 ")]
    public async Task MasterLinkSaveFlagIsInactiveInOrdinaryOdt(string saveLinks, string? master)
    {
        using var baseline = Source(Group("configuration-settings", ""));
        using var source = Source(Group("configuration-settings", Item("SaveGlobalDocumentLinks", "boolean", saveLinks)));
        if (master is not null) { SetGlobalMode(source, master); }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("true", "false")]
    [InlineData(" 1 ", "true")]
    public async Task DeprecatedMasterModeRequiresLossPermission(string master, string saveLinks)
    {
        using var baseline = Source(Group("configuration-settings", ""));
        using var source = Source(Group("configuration-settings", Item("SaveGlobalDocumentLinks", "boolean", saveLinks)));
        SetGlobalMode(source, master);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("content.xml", strict.Diagnostic.Part);
        Assert.Contains("Master-document editing", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);

        source.Position = 0;
        sink.Diagnostics.Clear();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(strict.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData("string", "true", false)]
    [InlineData("boolean", "YES", false)]
    [InlineData("boolean", "false", true)]
    public async Task MasterLinkSaveFlagRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        var item = Item("SaveGlobalDocumentLinks", type, value);
        using var source = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Fact]
    public async Task MalformedDeprecatedMasterModeFailsEvenWithLossPermission()
    {
        using var source = Source(Group("configuration-settings", ""));
        SetGlobalMode(source, "YES");
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "content.xml");
    }

    private static void SetGlobalMode(MemoryStream source, string value)
    {
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        Change(source, "content.xml", doc => Assert.Single(doc.Descendants(office + "text")).SetAttributeValue(text + "global", value));
    }

    [Fact]
    public async Task AuthoredSettingsRetainIndependentBodyAndBehaviorIntent()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("settings.odt.xml");
        await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "settings")));
    }

    [Theory]
    [InlineData(" &#x9;+000530696 ", "530696", 530696U, new uint[] { 530696U })]
    [InlineData("530696", null, 530696U, new uint[] { 530696U })]
    [InlineData(null, "530770", null, new uint[] { 530770U })]
    [InlineData("-2147483648", "-1", 2147483648U, new uint[] { 2147483648U, 4294967295U })]
    public async Task RevisionSessionTablePreservesIdentityBitsAndOptionalRoot(string? sourceRoot, string? sourceSession,
        uint? nativeRoot, uint[] nativeSessions)
    {
        using var source = Source(Group("configuration-settings", RevisionIds(sourceRoot, sourceSession)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.Strict, sink);
        Assert.Empty(sink.Diagnostics);
        await Inspect(output, path => Assert.Empty(DocumentSettingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new { revisionSessions = new { root = nativeRoot, sessions = nativeSessions } }))));
    }

    [Theory]
    [InlineData("0", "530770", null, "530770", "RsidRoot specifies a zero revision session ID")]
    [InlineData("530696", "0", "530696", null, "Rsid specifies a zero revision session ID")]
    [InlineData("-1", "530770", "-1", null, "Rsid precedes RsidRoot")]
    [InlineData("0", null, null, null, "RsidRoot specifies a zero revision session ID")]
    public async Task UnrepresentableRevisionSessionIdsRequireLossPermission(string sourceRoot, string? sourceSession,
        string? retainedRoot, string? retainedSession, string warning)
    {
        using var source = Source(Group("configuration-settings", RevisionIds(sourceRoot, sourceSession)));
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("settings.xml", strict.Diagnostic.Part);
        Assert.StartsWith(warning, strict.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.StartsWith(warning, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var equivalent = Source(Group("configuration-settings", RevisionIds(retainedRoot, retainedSession)));
        Assert.Equal(await Convert(equivalent, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), output);
    }

    [Theory]
    [InlineData("RsidRoot", "long", "1", false)]
    [InlineData("Rsid", "int", "4294967295", false)]
    [InlineData("RsidRoot", "int", "-2147483649", false)]
    [InlineData("Rsid", "int", "", false)]
    [InlineData("RsidRoot", "int", "123", true)]
    [InlineData("Rsid", "int", "456", true)]
    public async Task RevisionSessionSettingsRejectMalformedAndDuplicateValues(string name, string type, string value, bool duplicate)
    {
        var item = Item(name, type, value);
        using var source = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisabledBookmarkAndFieldProtectionMatchesOmissionWithOrWithoutFormMode(bool protectForm)
    {
        var form = protectForm ? Item("ProtectForm", "boolean", "true") : "";
        using var baseline = Source(Group("configuration-settings", form));
        using var source = Source(Group("configuration-settings", form
            + Item("ProtectBookmarks", "boolean", "false") + Item("ProtectFields", "boolean", " &#x9;0 ")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await Convert(baseline, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(expected, await Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(expected));
        if (protectForm)
        {
            var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
            Assert.Equal("1", (string?)Assert.Single(settings.Descendants(W + "documentProtection")).Attribute(W + "enforcement"));
        }
        else { Assert.Null(zip.GetEntry("word/settings.xml")); }
    }

    [Theory]
    [InlineData("true", "false", "ProtectBookmarks")]
    [InlineData("0", "1", "ProtectFields")]
    [InlineData("true", "true", "ProtectBookmarks,ProtectFields")]
    public async Task ActiveBookmarkAndFieldProtectionRequiresLossPermission(string bookmarks, string fields, string expectedWarnings)
    {
        using var source = Source(Group("configuration-settings", Item("ProtectBookmarks", "boolean", bookmarks)
            + Item("ProtectFields", "boolean", fields)));
        var expected = expectedWarnings.Split(',');
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("settings.xml", strict.Diagnostic.Part);
        Assert.StartsWith(expected[0] + "=true", strict.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(expected, sink.Diagnostics.Select(diagnostic => diagnostic.Message.Split('=')[0]));
        Assert.All(sink.Diagnostics, diagnostic =>
        {
            Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal("settings.xml", diagnostic.Part);
        });
        using var baseline = Source(Group("configuration-settings", ""));
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), output);
    }

    [Theory]
    [InlineData("ProtectBookmarks", "string", "false", false)]
    [InlineData("ProtectFields", "int", "0", false)]
    [InlineData("ProtectBookmarks", "boolean", "False", false)]
    [InlineData("ProtectFields", "boolean", "", false)]
    [InlineData("ProtectBookmarks", "boolean", "false", true)]
    [InlineData("ProtectFields", "boolean", "0", true)]
    public async Task MalformedBookmarkAndFieldProtectionFailsUnderEitherPolicy(string setting, string type, string value, bool duplicate)
    {
        var item = Item(setting, type, value);
        using var source = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(source, ConversionFailure.InvalidInput, "settings.xml");
    }

    public static IEnumerable<object[]> Flags()
    {
        foreach (var name in new[] { "InBrowseMode", "LoadReadonly", "AddExternalLeading", "MsWordUlTrailSpace", "DoNotJustifyLinesWithManualBreak", "AdjustTableLineHeightsToGridHeight" })
        {
            yield return [name, false];
            yield return [name, true];
        }
    }

    [Theory]
    [MemberData(nameof(Flags))]
    public async Task EachNativeFlagPreservesItsValueWithoutInventingOtherSourceSettings(string name, bool value)
    {
        using var input = Source(Group(name == "InBrowseMode" ? "view-settings" : "configuration-settings", Item(name, "boolean", value ? "true" : "false")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(input, UnsupportedContentHandling.Strict, sink);
        if (name == "LoadReadonly" && !value)
        {
            using var omitted = Source(Group("configuration-settings", ""));
            Assert.Equal(await Convert(omitted, UnsupportedContentHandling.Strict, sink), bytes);
            Assert.Empty(sink.Diagnostics);
            return;
        }
        await Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
            var (element, attribute, expected) = name switch
            {
                "InBrowseMode" => ("view", "val", value ? "web" : "print"),
                "LoadReadonly" => ("writeProtection", "recommended", "1"),
                "AddExternalLeading" => ("noLeading", "val", value ? "0" : "1"),
                "MsWordUlTrailSpace" => ("ulTrailSpace", "val", value ? "1" : "0"),
                "DoNotJustifyLinesWithManualBreak" => ("doNotExpandShiftReturn", "val", value ? "1" : "0"),
                _ => ("adjustLineHeightInTable", "val", value ? "1" : "0")
            };
            var implicitFalse = !value && name is "MsWordUlTrailSpace" or "DoNotJustifyLinesWithManualBreak";
            if (implicitFalse) { Assert.Empty(settings.Descendants(W + element)); }
            else { Assert.Equal(expected, (string?)Assert.Single(settings.Descendants(W + element)).Attribute(W + attribute)); }
            Assert.Equal(name is "InBrowseMode" or "LoadReadonly" ? 1 : implicitFalse ? 1 : 2, settings.Root?.Descendants().Count());
            Assert.Empty(settings.Descendants(W + "documentProtection"));
            Assert.Equal("keep 世界", TextDocumentConversionTests.Text(TextDocumentConversionTests.Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Theory]
    [InlineData("MsWordUlTrailSpace", "ulTrailSpace", "underlineTrailingSpace", false)]
    [InlineData("DoNotJustifyLinesWithManualBreak", "doNotExpandShiftReturn", "justifyManualBreak", true)]
    public async Task FalseSwitchesUseNativeDefaultsAndTheIndependentReaderAlsoAcceptsExplicitFalse(string sourceName, string nativeName, string propertyName, bool expected)
    {
        using var input = Source(Group("configuration-settings", Item(sourceName, "boolean", "false")));
        var output = await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        var intent = JsonSerializer.SerializeToElement(new Dictionary<string, bool> { [propertyName] = expected });
        await Inspect(output, path => Assert.Empty(DocumentSettingExpectations.Check(path, intent)));
        using var bytes = Copy(output);
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
            settings.Root?.Element(W + "compat")?.Add(new XElement(W + nativeName, new XAttribute(W + "val", "0")));
            Write(zip, "word/settings.xml", settings);
        }
        await Inspect(bytes.ToArray(), path => Assert.Empty(DocumentSettingExpectations.Check(path, intent)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpandedSetNamesAndEquivalentScalarFormsKeepIdenticalOutput(bool defaultNamespace)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("settings.odt.xml");
        using var input = Copy(fixture.Input);
        Change(input, "settings.xml", xml =>
        {
            foreach (var set in xml.Descendants(C + "config-item-set"))
            {
                var local = ((string?)set.Attribute(C + "name") ?? "").Split(':')[1];
                set.SetAttributeValue(C + "name", defaultNamespace ? local : "  renamed:" + local + "  ");
                set.SetAttributeValue(defaultNamespace ? "xmlns" : XNamespace.Xmlns + "renamed", "http://openoffice.org/2004/office");
            }
            foreach (var item in xml.Descendants(C + "config-item"))
            {
                var type = (string?)item.Attribute(C + "type");
                if (type is "long" or "int") { item.Value = " -000 "; }
                if (type == "boolean") { item.Value = item.Value == "true" ? " 1 " : " 0 "; }
            }
        });
        Assert.Equal(fixture.Output, await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
    }

    [Fact]
    public async Task UnboundDatabaseSettingsMatchAnEmptyConfigurationWithoutCreatingNativeSettings()
    {
        using var baseline = Source(Group("configuration-settings", ""));
        using var input = Source(Group("configuration-settings", UnboundDatabaseSettings));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await Convert(baseline, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(expected, await Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(expected));
        Assert.Null(zip.GetEntry("word/settings.xml"));
    }

    [Theory]
    [InlineData("true")]
    [InlineData(" &#x9;0 ")]
    public async Task EmptyDatabaseFieldPolicyWithoutFieldsMatchesOmission(string value)
    {
        using var baseline = Source(Group("configuration-settings", UnboundDatabaseSettings));
        using var input = Source(Group("configuration-settings", UnboundDatabaseSettings + Item("EmptyDbFieldHidesPara", "boolean", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("EmbeddedDatabaseName", "string", "Fixture storage")]
    [InlineData("CurrentDatabaseDataSource", "string", "Fixture source")]
    [InlineData("CurrentDatabaseCommand", "string", "<![CDATA[ ]]>")]
    [InlineData("CurrentDatabaseCommandType", "int", "1")]
    public async Task ActiveDatabaseSettingsRequireLossPermissionAndKeepLaterSettings(string name, string type, string value)
    {
        var next = Item("LoadReadonly", "boolean", "true");
        using var baseline = Source(Group("configuration-settings", next));
        using var input = Source(Group("configuration-settings", Item(name, type, value) + next));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(name, error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Fixture", error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await Convert(baseline, UnsupportedContentHandling.Strict, new());
        Assert.Equal(expected, await Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData("EmbeddedDatabaseName", "boolean", "", false)]
    [InlineData("CurrentDatabaseDataSource", "string", "<c:config-item/>", false)]
    [InlineData("CurrentDatabaseCommand", "string", "", true)]
    [InlineData("CurrentDatabaseCommandType", "int", "2147483648", false)]
    [InlineData("EmptyDbFieldHidesPara", "string", "true", false)]
    [InlineData("EmptyDbFieldHidesPara", "boolean", "yes", false)]
    [InlineData("EmptyDbFieldHidesPara", "boolean", "false", true)]
    public async Task DatabaseSettingsRequireUniqueTypedScalars(string name, string type, string value, bool duplicate)
    {
        var item = Item(name, type, value);
        using var input = Source(Group("configuration-settings", duplicate ? item + item : item));
        await AssertSettingsFailureUnderBothPolicies(input, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Fact]
    public async Task UnboundDatabaseSettingsDoNotSuppressTheLiveFieldWarning()
    {
        using var input = TextDocumentConversionTests.Package(
            "<text:p><text:database-display text:database-name=\"Fixture source\" text:table-name=\"Fixture table\" text:column-name=\"Fixture column\">cached field</text:database-display></text:p>", "", "");
        AddSettings(input, Group("configuration-settings", UnboundDatabaseSettings));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        Assert.Contains("database-display", error.Diagnostic.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        Assert.Equal("cached field", Assert.Single(document.Descendants(W + "t")).Value);
        Assert.Empty(document.Descendants(W + "instrText"));
    }

    [Theory]
    [InlineData("true", "")]
    [InlineData("true", "cached display")]
    [InlineData("false", "")]
    [InlineData("false", "cached display")]
    public async Task DatabaseFieldFallbackKeepsCacheAndParagraph(string policy, string cache)
    {
        const string field = """<text:database-display text:database-name="People" text:table-name="Contacts" text:column-name="Name">""";
        var body = "<text:p>Before</text:p><text:p>Visible:" + field + cache + "</text:database-display></text:p><text:p>After</text:p>";
        using var input = TextDocumentConversionTests.Package(body, "", "");
        AddSettings(input, Group("configuration-settings", Item("EmptyDbFieldHidesPara", "boolean", policy)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("database-display", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(policy == "true", error.Diagnostic.Message.Contains("EmptyDbFieldHidesPara", StringComparison.Ordinal));
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        Assert.Equal(new[] { "Before", "Visible:" + cache, "After" }, document.Descendants(W + "p").Select(TextDocumentConversionTests.Text));
        Assert.Empty(document.Descendants(W + "instrText"));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("configuration-set")]
    [InlineData("view-set")]
    [InlineData("settings")]
    [InlineData("missing-settings")]
    [InlineData("root")]
    [InlineData("type")]
    [InlineData("value")]
    [InlineData("empty")]
    [InlineData("child")]
    [InlineData("media")]
    [InlineData("version")]
    [InlineData("truncated")]
    [InlineData("dtd")]
    public async Task InvalidMappedSettingsFailUnderEitherPolicy(string change)
    {
        using var input = Source(Group("configuration-settings", Item("LoadReadonly", "boolean", "true")) + Group("view-settings", ""));
        if (change is "truncated" or "dtd")
        {
            using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
            {
                var raw = TextDocumentConversionTests.Read(zip, "settings.xml").ToString();
                zip.GetEntry("settings.xml")?.Delete();
                using var writer = new StreamWriter(zip.CreateEntry("settings.xml").Open());
                writer.Write(change == "truncated" ? raw[..^10] : "<!DOCTYPE o:document-settings SYSTEM 'https://invalid.example/settings.dtd'>" + raw);
            }
            input.Position = 0;
        }
        else if (change == "media")
        {
            Change(input, "META-INF/manifest.xml", xml => xml.Descendants().Single(node => node.Attributes().Any(a => a.Name.LocalName == "full-path" && a.Value == "settings.xml"))
                .SetAttributeValue(XName.Get("media-type", "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0"), "application/octet-stream"));
        }
        else
        {
            Change(input, "settings.xml", xml =>
            {
                var root = xml.Root ?? throw new InvalidDataException();
                var item = xml.Descendants(C + "config-item").Single();
                var configuration = item.Parent ?? throw new InvalidDataException();
                switch (change)
                {
                    case "duplicate": configuration.Add(new XElement(item)); break;
                    case "configuration-set": configuration.Parent?.Add(new XElement(configuration)); break;
                    case "view-set": configuration.Parent?.Add(new XElement(C + "config-item-set", new XAttribute(C + "name", "app:view-settings"))); break;
                    case "settings": root.Add(new XElement(root.Elements().Single())); break;
                    case "missing-settings": root.RemoveNodes(); break;
                    case "root": root.Name = root.Name.Namespace + "document-content"; break;
                    case "type": item.SetAttributeValue(C + "type", "string"); break;
                    case "value": item.Value = "True"; break;
                    case "empty": item.RemoveNodes(); break;
                    case "child": item.Add(new XElement(C + "config-item", "true")); break;
                    case "version": root.SetAttributeValue(root.Name.Namespace + "version", "1.5"); break;
                }
            });
        }
        await AssertSettingsFailureUnderBothPolicies(input,
            change == "version" ? ConversionFailure.UnsupportedInput : ConversionFailure.InvalidInput,
            change == "media" ? "META-INF/manifest.xml" : "settings.xml");
    }

    [Theory]
    [InlineData("0")]
    [InlineData(" &#x9;+000&#xD; ")]
    public async Task EmptyViewAreaUsesTheSameOutputAsAnAbsentArea(string zero)
    {
        using var input = Source(Group("view-settings", ViewArea(zero)));
        using var baseline = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("ViewAreaTop", "10")]
    [InlineData("ViewAreaLeft", "-1")]
    [InlineData("ViewAreaHeight", "9223372036854775807")]
    [InlineData("ViewAreaWidth", "1")]
    [InlineData("ViewAreaWidth", null)]
    public async Task NonzeroAndIncompleteViewAreasRequireLossPermission(string coordinate, string? value)
    {
        var settings = ViewArea("0").Replace(Item(coordinate, "long", "0"), value is null ? "" : Item(coordinate, "long", value),
            StringComparison.Ordinal);
        var browse = Item("InBrowseMode", "boolean", "true");
        using var input = Source(Group("view-settings", settings + browse));
        using var baseline = Source(Group("view-settings", browse));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("document view area", error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(error.Diagnostic.Message, warning.Message);
    }

    [Theory]
    [InlineData("int", "0")]
    [InlineData("long", "9223372036854775808")]
    [InlineData("long", "0.0")]
    [InlineData("long", "")]
    [InlineData("long", "<c:config-item/>")]
    public async Task MalformedViewCoordinatesFailUnderBothPolicies(string type, string value)
    {
        using var input = Source(Group("view-settings", ViewArea("0").Replace(
            Item("ViewAreaHeight", "long", "0"), Item("ViewAreaHeight", type, value), StringComparison.Ordinal)));
        await AssertSettingsFailureUnderBothPolicies(input, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Fact]
    public async Task DuplicateViewCoordinatesFailUnderBothPolicies()
    {
        using var input = Source(Group("view-settings", ViewArea("0") + Item("ViewAreaLeft", "long", "0")));
        await AssertSettingsFailureUnderBothPolicies(input, ConversionFailure.InvalidInput, "settings.xml");
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("foreign")]
    [InlineData("wrong-group")]
    [InlineData("nested")]
    [InlineData("view-area-in-configuration")]
    public async Task UnmappedSettingsRemainDiagnosedAndCannotAcquireNativeMeaningFromTheirNames(string kind)
    {
        var unknown = Group("configuration-settings", Item("UnknownPrintSetting", "boolean", "true"));
        if (kind == "foreign") { unknown = Group("configuration-settings", Item("LoadReadonly", "boolean", "true")).Replace("app:configuration-settings", "bad:configuration-settings", StringComparison.Ordinal).Replace("<c:config-item-set", "<c:config-item-set xmlns:bad=\"urn:foreign\"", StringComparison.Ordinal); }
        if (kind == "wrong-group") { unknown = Group("view-settings", Item("LoadReadonly", "boolean", "true")); }
        if (kind == "view-area-in-configuration") { unknown = Group("configuration-settings", Item("ViewAreaWidth", "long", "0")); }
        if (kind == "nested") { unknown = Group("view-settings", "<c:config-item-map-indexed c:name=\"Unknown\"><c:config-item-map-entry>" + Item("InBrowseMode", "boolean", "true") + "</c:config-item-map-entry></c:config-item-map-indexed>"); }
        using var input = Source(unknown);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("settings.xml", strict.Diagnostic.Part);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Null(zip.GetEntry("word/settings.xml"));
    }

    [Fact]
    public async Task NamedOmissionWarningsDoNotHideLaterMappedFlagsOrInventASettingsPartForAnEmptyDocument()
    {
        using var input = Source(Group("configuration-settings", Item("Unknown", "string", "unmapped") + Item("LoadReadonly", "boolean", "true") + Item("UnknownAgain", "int", "2")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.Contains("config:name \"Unknown\"", sink.Diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("config:name \"UnknownAgain\"", sink.Diagnostics[1].Message, StringComparison.Ordinal);
        using (var zip = new ZipArchive(new MemoryStream(output))) { Assert.Equal("1", (string?)TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "writeProtection").Single().Attribute(W + "recommended")); }
        using var empty = Source("");
        using var absent = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(absent), await Convert(empty, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
    }

    [Theory]
    [InlineData("view")]
    [InlineData("readOnlyRecommended")]
    [InlineData("externalLeading")]
    [InlineData("underlineTrailingSpace")]
    [InlineData("justifyManualBreak")]
    [InlineData("tableLineHeightsUseGrid")]
    [InlineData("missing")]
    [InlineData("live-settings")]
    [InlineData("equivalent-settings")]
    [InlineData("equivalent-onoff")]
    public async Task IndependentIntentFollowsTheLiveSettingsAndAcceptsEquivalentRepresentations(string mutation)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("settings.odt.xml");
        using var bytes = Copy(fixture.Output);
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
            var nodes = new Dictionary<string, (string Element, string Attribute)>
            {
                ["view"] = ("view", "val"), ["readOnlyRecommended"] = ("writeProtection", "recommended"),
                ["externalLeading"] = ("noLeading", "val"), ["underlineTrailingSpace"] = ("ulTrailSpace", "val"),
                ["justifyManualBreak"] = ("doNotExpandShiftReturn", "val"), ["tableLineHeightsUseGrid"] = ("adjustLineHeightInTable", "val")
            };
            if (mutation == "missing") { settings.Root?.RemoveNodes(); }
            else if (mutation == "equivalent-onoff")
            {
                foreach (var node in settings.Descendants().Where(node => node.Name != W + "view"))
                {
                    foreach (var attr in node.Attributes().Where(attr => attr.Name.Namespace == W).ToArray())
                    { if (attr.Value == "1") { if (attr.Name.LocalName == "val") { attr.Remove(); } else { attr.Value = "true"; } } else if (attr.Value == "0") { attr.Value = "off"; } }
                }
            }
            else if (mutation != "equivalent-settings")
            {
                var (element, attribute) = nodes[mutation == "live-settings" ? "view" : mutation];
                var node = settings.Descendants(W + element).Single();
                node.SetAttributeValue(W + attribute, element == "view" ? "print" : (string?)node.Attribute(W + attribute) == "1" ? "0" : "1");
            }
            if (mutation is "live-settings" or "equivalent-settings")
            {
                NativeDocumentMutation.RedirectRelatedPart(zip, "word/document.xml", "word/settings.xml", "word/current-settings.xml", "settings", settings);
            }
            else { Write(zip, "word/settings.xml", settings); }
        }
        await Inspect(bytes.ToArray(), path =>
        {
            var differences = ContentExpectations.CheckNative(path, Expectations, "settings");
            if (mutation.StartsWith("equivalent", StringComparison.Ordinal)) { Assert.Empty(differences); }
            else { Assert.NotEmpty(differences); }
        });
    }

    [Theory]
    [InlineData("notes.odt.xml")]
    [InlineData("headers.odt.xml")]
    [InlineData("variables.odt.xml")]
    public async Task NewFlagsShareOneSettingsPartWithExistingNotesHeadersAndStaticVariables(string fixtureName)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(fixtureName);
        using var input = Copy(fixture.Input);
        AddSettings(input, Group("configuration-settings", Item("LoadReadonly", "boolean", "true")));
        var output = await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        await Inspect(output, path =>
        {
            Assert.Empty(ContentExpectations.CheckNative(path, Path.Combine(AppContext.BaseDirectory, "fixtures/expectations.json"), fixtureName.Split('.')[0]));
            using var zip = ZipFile.OpenRead(path);
            Assert.Single(zip.Entries, entry => entry.FullName == "word/settings.xml");
            Assert.Single(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "writeProtection"));
        });
    }

    [Fact]
    public async Task SettingsAreReadOnceAndCorruptCrcNeverQualifies()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("settings.odt.xml");
        using var input = new ZipPartReadStream(fixture.Input, "settings.xml");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        await TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(1, input.PartReads);
        var raw = fixture.Input.ToArray();
        var central = raw.AsSpan().LastIndexOf(Encoding.UTF8.GetBytes("settings.xml")) - 46;
        Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(central)));
        var local = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(central + 42)));
        raw[central + 16] ^= 1; raw[local + 14] ^= 1;
        using var invalid = Copy(raw);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(invalid, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionDiagnosticCode.InvalidPackage, error.Diagnostic.Code);
    }

    [Fact]
    public async Task SettingsAdmissionAndCancellationRefundTheBorrowedRootForReplay()
    {
        var fixture = await FeatureFixtureSource.ReadInputAsync("settings.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task OutstandingSettingsWritesKeepTheirAdmissionUntilReleased()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("settings.odt.xml");
        using var input = Copy(fixture.Input);
        using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/settings.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var held = budget.Current;
            Assert.True(held > 1024 * 1024);
            cancellation.Cancel();
            Assert.False(operation.IsCompleted);
            Assert.Equal(held, budget.Current);
        }
        finally
        {
            output.Release.TrySetResult();
            try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, budget.Current);
        Assert.False(output.Disposed);
        input.Position = 0;
        using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, replay.ToArray());
    }

    private static MemoryStream Source(string groups)
    {
        var input = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        AddSettings(input, groups);
        return input;
    }
    internal static void AddSettings(MemoryStream input, string groups)
    {
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var settings = XDocument.Parse("<o:document-settings xmlns:o=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:c=\"" + C + "\" xmlns:app=\"http://openoffice.org/2004/office\" o:version=\"1.3\"><o:settings>" + groups + "</o:settings></o:document-settings>");
            Write(zip, "settings.xml", settings);
            var manifest = TextDocumentConversionTests.Read(zip, "META-INF/manifest.xml");
            XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            if (!manifest.Descendants(m + "file-entry").Any(node => (string?)node.Attribute(m + "full-path") == "settings.xml"))
            { manifest.Root?.Add(new XElement(m + "file-entry", new XAttribute(m + "full-path", "settings.xml"), new XAttribute(m + "media-type", "text/xml"))); }
            Write(zip, "META-INF/manifest.xml", manifest);
        }
        input.Position = 0;
    }
    internal static string Group(string name, string properties) => "<c:config-item-set c:name=\"app:" + name + "\">" + properties + "</c:config-item-set>";
    internal static string Item(string name, string type, string value) => "<c:config-item c:name=\"" + name + "\" c:type=\"" + type + "\">" + value + "</c:config-item>";
    private static string RevisionIds(string? root, string? session) => (root is null ? "" : Item("RsidRoot", "int", root))
        + (session is null ? "" : Item("Rsid", "int", session));
    private static string ViewArea(string value) => Item("ViewAreaTop", "long", value) + Item("ViewAreaLeft", "long", value)
        + Item("ViewAreaWidth", "long", value) + Item("ViewAreaHeight", "long", value);
    private static string UnboundDatabaseSettings => Item("EmbeddedDatabaseName", "string", "")
        + Item("CurrentDatabaseDataSource", "string", "") + Item("CurrentDatabaseCommand", "string", "")
        + Item("CurrentDatabaseCommandType", "int", " +000 ");

    private static async Task AssertSettingsFailureUnderBothPolicies(MemoryStream input, ConversionFailure failure, string part)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(failure, error.Failure);
            Assert.Equal(part, error.Diagnostic.Part);
        }
    }

    internal static async Task<byte[]> Convert(MemoryStream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }
    private static MemoryStream Copy(byte[] bytes) { var input = new MemoryStream(); input.Write(bytes); input.Position = 0; return input; }
    private static void Change(MemoryStream input, string part, Action<XDocument> change)
    {
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true)) { var xml = TextDocumentConversionTests.Read(zip, part); change(xml); Write(zip, part, xml); }
        input.Position = 0;
    }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    {
        zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
    }
    private static async Task Inspect(byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
}
