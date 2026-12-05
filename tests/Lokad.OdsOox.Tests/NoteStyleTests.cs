using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentNoteTests;

namespace Lokad.OdsOox.Tests;

public sealed class NoteStyleTests
{
    private const string Definitions = "<style:default-style style:family=\"paragraph\"><style:text-properties fo:font-size=\"20pt\" fo:color=\"#000000\" fo:font-weight=\"normal\" fo:font-style=\"normal\"/></style:default-style>"
        + "<style:style style:name=\"Reference\" style:family=\"text\"><style:text-properties fo:color=\"#CC0000\"/></style:style>"
        + "<style:style style:name=\"Citation\" style:family=\"text\"><style:text-properties fo:color=\"#0000CC\"/></style:style>"
        + "<style:style style:name=\"Create\" style:family=\"paragraph\"><style:text-properties fo:font-size=\"32pt\" fo:font-weight=\"bold\"/></style:style>"
        + "<style:style style:name=\"Body\" style:family=\"paragraph\"><style:text-properties fo:font-size=\"14pt\"/></style:style>";

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public async Task DistinctReferenceAndCitationStylesKeepTheirSourceRoles(string kind)
    {
        var bytes = await Convert(kind, "text:citation-body-style-name=\"Reference\" text:citation-style-name=\"Citation\"", "<text:p>body</text:p>");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal("CC0000", Color(Read(zip, "word/document.xml").Descendants(W + (kind + "Reference")).Single().Parent));
        Assert.Equal("0000CC", Color(Read(zip, "word/" + kind + "s.xml").Descendants(W + (kind + "Ref")).Single().Parent));
    }

    [Theory]
    [InlineData("footnote", true)]
    [InlineData("footnote", false)]
    [InlineData("endnote", true)]
    [InlineData("endnote", false)]
    public async Task OneConfiguredSlotDoesNotStyleTheOtherMarker(string kind, bool reference)
    {
        var bytes = await Convert(kind, reference ? "text:citation-body-style-name=\"Reference\"" : "text:citation-style-name=\"Citation\"", "<text:p>body</text:p>");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal(reference ? "CC0000" : "000000", Color(Read(zip, "word/document.xml").Descendants(W + (kind + "Reference")).Single().Parent));
        Assert.Equal(reference ? "000000" : "0000CC", Color(Read(zip, "word/" + kind + "s.xml").Descendants(W + (kind + "Ref")).Single().Parent));
    }

    [Theory]
    [InlineData("footnote", false)]
    [InlineData("footnote", true)]
    [InlineData("endnote", false)]
    [InlineData("endnote", true)]
    public async Task CreationDefaultDoesNotRestyleExistingNoteParagraphs(string kind, bool explicitStyle)
    {
        var bytes = await Convert(kind, "text:default-style-name=\"Create\"", "<text:p" + (explicitStyle ? " text:style-name=\"Body\"" : "") + ">existing</text:p>");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = Read(zip, "word/" + kind + "s.xml").Descendants(W + "t").Single(text => text.Value == "existing").Parent;
        Assert.Equal(explicitStyle ? "28" : "40", (string?)run?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
        Assert.Equal("0", (string?)run?.Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val"));
        AssertNoteCreationStyle(Read(zip, "word/styles.xml"), kind);
    }

    [Theory]
    [InlineData("footnote", "1", false, false)]
    [InlineData("endnote", "i", false, false)]
    [InlineData("footnote", "1", true, false)]
    [InlineData("endnote", "i", false, true)]
    public async Task FutureNoteParagraphsInheritQualifiedNamedScriptFormatting(string kind, string citation,
        bool localOverride, bool separateAsianSize)
    {
        var local = localOverride ? """<style:text-properties style:language-asian="ko" style:country-asian="KR"/>""" : "";
        var asianSize = separateAsianSize ? 19 : 12;
        var definitions = $"""
            <office:styles>
              <style:style style:name="Owner" style:family="paragraph">
                <style:text-properties fo:font-family="Liberation Serif" fo:font-size="12pt" fo:color="#233f65"
                  style:font-family-asian="IPAGothic" style:font-size-asian="{asianSize}pt" style:language-asian="ja" style:country-asian="JP"
                  style:font-family-complex="DejaVu Sans" style:font-size-complex="17pt" style:language-complex="ar" style:country-complex="SA"/>
              </style:style>
              <style:style style:name="Create" style:family="paragraph" style:parent-style-name="Owner" style:next-style-name="Follow"/>
              <style:style style:name="Follow" style:family="paragraph" style:parent-style-name="Owner">{local}</style:style>
              <style:style style:name="Peer" style:family="paragraph" style:parent-style-name="Owner"/>
              <text:notes-configuration text:note-class="{kind}" text:default-style-name="Create"/>
            </office:styles>
            """;
        const string oldBody = """<text:p text:style-name="Peer">existing</text:p>""";
        using var input = Package("<text:p>call" + Note(kind, citation, oldBody, "") + "</text:p>", "", definitions);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var styles = Read(zip, "word/styles.xml");
        var creation = AssertNoteCreationStyle(styles, kind);
        var owner = NamedStyle("Owner");
        var follow = NamedStyle("Follow");
        var peer = NamedStyle("Peer");
        var role = Assert.Single(styles.Descendants(W + "style"), n => Id(n) == NoteRoleId(kind));
        Assert.Equal(Id(follow), (string?)role.Element(W + "next")?.Attribute(W + "val"));
        Assert.Equal(Id(follow), (string?)creation.Element(W + "next")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), (string?)creation.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), (string?)follow.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal("IPAGothic", RunValue(owner, "rFonts", "eastAsia"));
        Assert.Equal("DejaVu Sans", RunValue(owner, "rFonts", "cs"));
        Assert.Equal("34", RunValue(owner, "szCs", "val"));
        Assert.Equal("ar-SA", RunValue(owner, "lang", "bidi"));
        Assert.Equal("233F65", RunValue(owner, "color", "val"));
        Assert.Equal(separateAsianSize, creation.Element(W + "rPr") is not null);
        Assert.Equal(separateAsianSize || localOverride, follow.Element(W + "rPr") is not null);
        Assert.Equal(localOverride ? "ko-KR" : separateAsianSize ? "ja-JP" : null, RunValue(follow, "lang", "eastAsia"));
        Assert.Equal("ja-JP", RunValue(peer, "lang", "eastAsia"));
        var existing = Read(zip, "word/" + kind + "s.xml").Descendants(W + "p").Single(p => p.Descendants(W + "t").Any(t => t.Value == "existing"));
        Assert.Equal(Id(peer), (string?)existing.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));

        XElement NamedStyle(string name) => Assert.Single(styles.Descendants(W + "style"),
            n => (string?)n.Element(W + "name")?.Attribute(W + "val") == name);
        static string? Id(XElement e) => (string?)e.Attribute(W + "styleId");
        static string? RunValue(XElement e, string element, string attribute) =>
            (string?)e.Element(W + "rPr")?.Element(W + element)?.Attribute(W + attribute);
    }

    [Theory]
    [InlineData("footnote", "1", "Create", "locale", true)]
    [InlineData("endnote", "i", "Follow", "locale", true)]
    [InlineData("footnote", "1", "Follow", "face", true)]
    [InlineData("endnote", "i", "Create", "face", true)]
    [InlineData("footnote", "1", "Create", "asian-face", true)]
    [InlineData("endnote", "i", "Follow", "asian-face", true)]
    [InlineData("footnote", "1", "Create", "complex-size", true)]
    [InlineData("endnote", "i", "Follow", "complex-size", true)]
    [InlineData("footnote", "1", "Follow", "size-dual", false)]
    [InlineData("endnote", "i", "Create", "size-relative", false)]
    [InlineData("footnote", "1", "Follow", "dual", false)]
    [InlineData("endnote", "i", "Create", "asian-dual", false)]
    [InlineData("endnote", "i", "Create", "partial-locale", false)]
    public async Task FutureNoteScriptOverrideKeepsOtherChannelsInherited(string kind, string citation,
        string editedStyle, string profile, bool eligible)
    {
        const string locale = """ style:language-asian="ko" style:country-asian="KR" """;
        const string face = """ style:font-family-complex="FreeMono" """;
        const string asianFace = """ style:font-family-asian="MS PGothic" """;
        const string complexSize = """ style:font-size-complex="21pt" """;
        var size = profile switch { "complex-size" or "size-dual" => "42", "size-relative" => "68", _ => "34" };
        var attributes = profile switch
        {
            "locale" => locale,
            "face" => face,
            "asian-face" => asianFace,
            "complex-size" => complexSize,
            "size-dual" => complexSize + locale,
            "size-relative" => """ style:font-size-complex="200%" """,
            "dual" => locale + face,
            "asian-dual" => locale + asianFace,
            _ => """ style:language-asian="ko" """
        };
        var local = $"<style:text-properties{attributes}/>";
        var definitions = $"""
            <office:styles>
              <style:style style:name="Owner" style:family="paragraph">
                <style:text-properties fo:font-family="Liberation Serif" fo:font-size="12pt" fo:color="#233f65"
                  style:font-family-asian="IPAGothic" style:font-size-asian="12pt" style:language-asian="ja" style:country-asian="JP"
                  style:font-family-complex="DejaVu Sans" style:font-size-complex="17pt" style:language-complex="ar" style:country-complex="SA"/>
              </style:style>
              <style:style style:name="Create" style:family="paragraph" style:parent-style-name="Owner" style:next-style-name="Follow">{Local("Create")}</style:style>
              <style:style style:name="Follow" style:family="paragraph" style:parent-style-name="Owner">{Local("Follow")}</style:style>
              <style:style style:name="Peer" style:family="paragraph" style:parent-style-name="Owner">{local}</style:style>
              <text:notes-configuration text:note-class="{kind}" text:default-style-name="Create"/>
            </office:styles>
            """;
        const string existing = """<text:p text:style-name="Peer">existing</text:p>""";
        using var input = Package("<text:p>call" + Note(kind, citation, existing, "") + "</text:p>" + existing, "", definitions);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var styles = Read(zip, "word/styles.xml");
        var creation = AssertNoteCreationStyle(styles, kind);
        var child = Run(editedStyle);
        var other = NamedStyle(editedStyle == "Create" ? "Follow" : "Create");
        Assert.Null(other.Element(W + "rPr"));
        Assert.Equal((string?)NamedStyle("Follow").Attribute(W + "styleId"),
            (string?)creation.Element(W + "next")?.Attribute(W + "val"));
        Assert.Equal((string?)NamedStyle("Owner").Attribute(W + "styleId"),
            (string?)NamedStyle(editedStyle).Element(W + "basedOn")?.Attribute(W + "val"));
        var peer = Run("Peer");
        Assert.Equal(size, (string?)peer.Element(W + "szCs")?.Attribute(W + "val"));
        Assert.Equal("233F65", (string?)Run("Owner").Element(W + "color")?.Attribute(W + "val"));
        if (eligible)
        {
            var property = Assert.Single(child.Elements());
            var attribute = Assert.Single(property.Attributes());
            var (elementName, attributeName, value) = profile switch
            {
                "face" => ("rFonts", "cs", "FreeMono"),
                "asian-face" => ("rFonts", "eastAsia", "MS PGothic"),
                "complex-size" => ("szCs", "val", size),
                _ => ("lang", "eastAsia", "ko-KR")
            };
            Assert.Equal(W + elementName, property.Name);
            Assert.Equal(W + attributeName, attribute.Name);
            Assert.Equal(value, attribute.Value);
        }
        else
        {
            Assert.Equal(size, (string?)child.Element(W + "szCs")?.Attribute(W + "val"));
            Assert.Equal("ar-SA", (string?)child.Element(W + "lang")?.Attribute(W + "bidi"));
            var asianLocale = profile switch { "size-relative" => "ja-JP", "partial-locale" => "ko-JP", _ => "ko-KR" };
            Assert.Equal(asianLocale, (string?)child.Element(W + "lang")?.Attribute(W + "eastAsia"));
            Assert.Equal(profile == "asian-dual" ? "MS PGothic" : "IPAGothic",
                (string?)child.Element(W + "rFonts")?.Attribute(W + "eastAsia"));
        }

        string Local(string name) => name == editedStyle ? local : "";
        XElement NamedStyle(string name) => Assert.Single(styles.Descendants(W + "style"),
            n => (string?)n.Element(W + "name")?.Attribute(W + "val") == name);
        XElement Run(string name) => Assert.Single(NamedStyle(name).Elements(W + "rPr"));
    }

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public async Task ContextualNoteCreationKeepsTheNamedParentWithLossPermission(string kind)
    {
        var definitions = $"""
            <office:styles>
                <style:style style:name="Create" style:family="paragraph">
                    <style:paragraph-properties style:contextual-spacing="true" fo:margin-bottom="18pt"/>
                </style:style>
                <text:notes-configuration text:note-class="{kind}" text:default-style-name="Create"/>
            </office:styles>
            """;
        using var input = Package("<text:p>template</text:p>", "", definitions);
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(long.MaxValue);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(input, strict, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code);
        Assert.Equal("styles.xml", diagnostic.Part);
        Assert.Contains($"previously inserted {kind}s after a later edit", diagnostic.Message);

        input.Position = 0;
        using var lossy = new MemoryStream();
        sink.Diagnostics.Clear();
        await TextDocumentConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var zip = new ZipArchive(lossy);
        var parent = AssertNoteCreationStyle(Read(zip, "word/styles.xml"), kind);
        Assert.Equal("1", (string?)parent.Element(W + "pPr")?.Element(W + "contextualSpacing")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("footnote", null)]
    [InlineData("endnote", null)]
    [InlineData("footnote", "Footnote Text")]
    [InlineData("endnote", "ENDNOTE")]
    public async Task TemplatesKeepTheNamedCreationRoleUnlessItsNativeNameConflicts(string kind, string? collision)
    {
        var conflict = collision is null ? "" : $"""
            <style:style style:name="Existing" style:display-name="{collision}" style:family="paragraph">
              <style:text-properties fo:font-size="17pt"/>
            </style:style>
            """;
        var config = $"""
            <office:styles>{Definitions}{conflict}
              <text:notes-configuration text:note-class="{kind}" text:default-style-name="Create"/>
            </office:styles>
            """;
        using var input = Package("<text:p>template</text:p>", "", config);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        Assert.Null(zip.GetEntry("word/" + kind + "s.xml"));
        var styles = Read(zip, "word/styles.xml");
        if (collision is null) { AssertNoteCreationStyle(styles, kind); }
        else
        {
            Assert.DoesNotContain(styles.Descendants(W + "style"), n => (string?)n.Attribute(W + "styleId") == NoteRoleId(kind));
            var existing = Assert.Single(styles.Descendants(W + "style"), n =>
                (string?)n.Element(W + "name")?.Attribute(W + "val") == collision);
            Assert.Equal("34", (string?)existing.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
        }
    }

    [Theory]
    [InlineData("footnote", "Footnote", false)]
    [InlineData("endnote", "Endnote", false)]
    [InlineData("footnote", "Footnote", true)]
    [InlineData("endnote", "Endnote", true)]
    public async Task WriterNoteAliasKeepsItsOldBindingWithASeparateCreationRole(string kind, string alias, bool shared)
    {
        var creation = shared ? "Legacy" : "Create";
        var config = $"""
            <office:styles>{Definitions}
              <style:style style:name="Legacy" style:display-name="{alias}" style:family="paragraph">
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
              <text:notes-configuration text:note-class="{kind}" text:default-style-name="{creation}"/>
            </office:styles>
            """;
        const string oldBody = """<text:p text:style-name="Legacy">old note</text:p>""";
        using var input = Package("<text:p>call" + Note(kind, "1", oldBody, "") + "</text:p>", "", config);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var styles = Read(zip, "word/styles.xml");
        var old = Assert.Single(styles.Descendants(W + "style"), n =>
            (string?)n.Element(W + "name")?.Attribute(W + "val") == alias);
        var note = Read(zip, "word/" + kind + "s.xml");
        var paragraph = Assert.Single(note.Descendants(W + "p"), n =>
            n.Descendants(W + "t").Any(text => text.Value == "old note"));
        Assert.Equal((string?)old.Attribute(W + "styleId"),
            (string?)paragraph.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        Assert.Equal("34", (string?)old.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
        if (shared)
        { Assert.DoesNotContain(styles.Descendants(W + "style"), n => (string?)n.Attribute(W + "styleId") == NoteRoleId(kind)); }
        else { AssertNoteCreationStyle(styles, kind); }
    }

    private static XElement AssertNoteCreationStyle(XDocument styles, string kind)
    {
        var parent = Assert.Single(styles.Descendants(W + "style"), n =>
            (string?)n.Element(W + "name")?.Attribute(W + "val") == "Create");
        var role = Assert.Single(styles.Descendants(W + "style"), n => (string?)n.Attribute(W + "styleId") == NoteRoleId(kind));
        Assert.Equal("paragraph", (string?)role.Attribute(W + "type"));
        Assert.Equal(kind + " text", (string?)role.Element(W + "name")?.Attribute(W + "val"));
        Assert.Equal((string?)parent.Attribute(W + "styleId"), (string?)role.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Null(role.Element(W + "pPr"));
        Assert.Null(role.Element(W + "rPr"));
        return parent;
    }

    private static string NoteRoleId(string kind) => kind == "footnote" ? "FootnoteText" : "EndnoteText";

    [Theory]
    [InlineData("footnote", "")]
    [InlineData("endnote", "")]
    [InlineData("footnote", "<table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table>")]
    [InlineData("endnote", "<table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table>")]
    public async Task EmptyAndTableFirstBodiesUseTheCitationStyleOnTheirCarrier(string kind, string body)
    {
        var bytes = await Convert(kind, "text:citation-body-style-name=\"Reference\" text:citation-style-name=\"Citation\" text:default-style-name=\"Create\"", body);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var note = Read(zip, "word/" + kind + "s.xml").Descendants(W + kind).Single(note => note.Attribute(W + "type") is null);
        Assert.Equal("0000CC", Color(note.Descendants(W + (kind + "Ref")).Single().Parent));
        Assert.Equal(W + "p", note.Elements().First().Name);
        if (body.Length != 0)
        { Assert.Equal("40", (string?)note.Descendants(W + "t").Single(text => text.Value == "cell").Parent?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val")); }
    }

    [Fact]
    public async Task StyledNotesAdmitReleaseAndReplayTheSameOdf14Source()
    {
        var source = await FeatureFixtureSource.CreateAsync("note-styles.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
        using var input = OdfVersionTests.Versioned(source.Input);
        Assert.Equal(source.Output, await ConvertBytes(input));
    }

    private static async Task<byte[]> Convert(string kind, string configuration, string body)
    {
        using var input = Package("<text:p>call" + Note(kind, "1", body, "") + "</text:p>", "",
            "<office:styles>" + Definitions + "<text:notes-configuration text:note-class=\"" + kind + "\" " + configuration + "/></office:styles>");
        return await ConvertBytes(input);
    }
    private static string? Color(XElement? run) => (string?)run?.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val");
}

public sealed class NoteBindingFixture() : SemanticFeatureFixture("notes.odt.xml", "expectations.json", ["notes"]) { }

public sealed class NoteBindingTests(NoteBindingFixture fixture) : IClassFixture<NoteBindingFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("officeDocument", "document.xml", "live-note-document.xml")]
    [InlineData("settings", "settings.xml", "live-note-settings.xml")]
    [InlineData("styles", "styles.xml", "live-note-styles.xml")]
    public async Task OriginalNoteIntentFollowsLivePartsWithCanonicalCopiesStillIntact(string kind, string original, string active)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput()); bytes.Position = 0;
        if (kind == "styles")
        {
            using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true);
            var xml = TextDocumentConversionTests.Read(zip, "word/footnotes.xml");
            xml.Descendants(W + "t").Single(t => t.Value == "bold").Parent?.Element(W + "rPr")?.Elements().Where(e => e.Name != W + "rStyle").Remove();
            Write(zip, "word/footnotes.xml", xml);
        }
        NativeDocumentMutation.Redirect(bytes, original, active, kind);
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/expectations.json");
        await TextDocumentHeadingTests.Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "notes")));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/" + active);
            if (kind == "officeDocument")
            {
                var refs = xml.Descendants(W + "footnoteReference").Where(r => r.Attribute(W + "customMarkFollows") is null).ToArray();
                var first = (string?)refs[0].Attribute(W + "id"); refs[0].SetAttributeValue(W + "id", (string?)refs[1].Attribute(W + "id")); refs[1].SetAttributeValue(W + "id", first);
            }
            else if (kind == "settings") { xml.Descendants(W + "footnotePr").Single().Element(W + "numStart")?.SetAttributeValue(W + "val", "7"); }
            else { xml.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == "Strong").Element(W + "rPr")?.Element(W + "b")?.SetAttributeValue(W + "val", "0"); }
            Write(zip, "word/" + active, xml);
        }
        await TextDocumentHeadingTests.Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, expected, "notes")));
    }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class NoteStyleFixture() : SemanticFeatureFixture("note-styles.odt.xml", "features/note-styles-expectations.json", ["note-styles"]) { }

public sealed class NoteStyleIntentTests(NoteStyleFixture fixture) : IClassFixture<NoteStyleFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public async Task IndependentNoteFormattingChecksBothMarkerRolesAndExistingBodyStyles()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "note-styles"))); }

    [Theory]
    [InlineData("reference-color")]
    [InlineData("citation-color")]
    [InlineData("body-size")]
    [InlineData("reference-alignment")]
    [InlineData("citation-alignment")]
    [InlineData("attachment")]
    public async Task SchemaValidMarkerBodyAndAttachmentChangesFailIntent(string mutation)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var main = mutation.StartsWith("reference", StringComparison.Ordinal) || mutation == "attachment";
                var part = main ? "word/document.xml" : "word/footnotes.xml";
                var xml = Read(zip, part);
                if (mutation == "attachment")
                {
                    var references = xml.Descendants(W + "footnoteReference").ToArray();
                    references[0].SetAttributeValue(W + "id", (string?)references[1].Attribute(W + "id"));
                }
                else
                {
                    var run = mutation == "body-size" ? xml.Descendants(W + "t").Single(t => t.Value == "plain foot").Parent
                        : xml.Descendants(W + (main ? "footnoteReference" : "footnoteRef")).First().Parent;
                    var property = mutation == "body-size" ? "sz" : mutation.EndsWith("color", StringComparison.Ordinal) ? "color" : "vertAlign";
                    run?.Element(W + "rPr")?.Element(W + property)?.SetAttributeValue(W + "val", mutation == "body-size" ? "64" : property == "color" ? "008800" : "baseline");
                }
                Write(zip, part, xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "note-styles"));
        });
    }

    [Theory]
    [InlineData("officeDocument", "document.xml", "active-document.xml")]
    [InlineData("styles", "styles.xml", "active-styles.xml")]
    [InlineData("footnotes", "footnotes.xml", "active-footnotes.xml")]
    [InlineData("endnotes", "endnotes.xml", "active-endnotes.xml")]
    [InlineData("settings", "settings.xml", "active-settings.xml")]
    public async Task IntactCanonicalPartsCannotHideChangedLiveNoteBindings(string kind, string original, string active)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput()); bytes.Position = 0;
        if (kind == "styles")
        {
            using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true);
            var main = Read(zip, "word/document.xml");
            main.Descendants(W + "footnoteReference").First().Parent?.Element(W + "rPr")?.Elements().Where(e => e.Name != W + "rStyle").Remove();
            Write(zip, "word/document.xml", main);
        }
        NativeDocumentMutation.Redirect(bytes, original, active, kind);
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/note-styles-expectations.json");
        await TextDocumentHeadingTests.Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "note-styles")));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = Read(zip, "word/" + active);
            if (kind == "officeDocument") { xml.Descendants(W + "footnoteReference").First().Parent?.Element(W + "rPr")?.Element(W + "color")?.SetAttributeValue(W + "val", "008800"); }
            else if (kind == "styles") { xml.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Reference").Element(W + "rPr")?.Element(W + "color")?.SetAttributeValue(W + "val", "008800"); }
            else if (kind == "settings") { xml.Descendants(W + "footnotePr").Single().Element(W + "numStart")?.SetAttributeValue(W + "val", "7"); }
            else { xml.Descendants(W + "t").First(t => t.Value == (kind == "footnotes" ? "plain foot" : "styled end")).Value = "altered"; }
            Write(zip, "word/" + active, xml);
        }
        await TextDocumentHeadingTests.Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, expected, "note-styles")));
    }

    [Theory]
    [InlineData("word/footnotes.xml")]
    [InlineData("word/endnotes.xml")]
    public async Task PendingNoteWritesRetainAdmissionThroughCancellationAndReplay(string part)
    {
        var source = await FeatureFixtureSource.CreateAsync("note-styles.odt.xml");
        using var input = new MemoryStream(source.Input);
        using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, part);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(conversion, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30));
        if (conversion.IsCompleted) { await conversion; }
        var held = budget.Current;
        Assert.True(held > 0);
        cancellation.Cancel();
        Assert.False(conversion.IsCompleted);
        Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.CopyOutput(), replay.ToArray());
        Assert.Equal(0, budget.Current);
    }
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}
