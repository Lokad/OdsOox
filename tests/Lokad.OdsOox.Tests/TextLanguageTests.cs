using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TextLanguageTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/language-expectations.json");
    private const string GraphicLabel = """
        <text:p><draw:rect draw:name="Label" text:anchor-type="as-char" svg:width="2cm" svg:height="1cm">
          <text:p>Label</text:p>
        </draw:rect></text:p>
        """;
    private const string ParagraphDefaults = """
        <style:default-style style:family="paragraph">
          <style:text-properties fo:language="en" fo:country="GB" style:language-asian="ja" style:country-asian="JP"
            style:language-complex="he" style:country-complex="IL"/>
        </style:default-style>
        """;
    private const string LatinNone = """fo:language="none" fo:country="none" """;

    [Fact]
    public async Task AuthoredThreeScriptLanguagesHaveIndependentResolvedNativeIntent()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("languages.odt.xml");
        await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "languages")));
    }

    [Fact]
    public async Task XmlTokenWhitespaceAndNamespaceAliasesKeepIdenticalLanguageBytes()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("languages.odt.xml");
        using var input = Copy(fixture.Input);
        foreach (var part in new[] { "content.xml", "styles.xml" })
        {
            Change(input, part, xml =>
            {
                foreach (var attribute in xml.Descendants(Style + "text-properties").Attributes()) { attribute.Value = " \t" + attribute.Value + "\n "; }
                xml.Root?.SetAttributeValue(XNamespace.Xmlns + "alias", Fo.NamespaceName);
                xml.Root?.Attribute(XNamespace.Xmlns + "fo")?.Remove();
            });
        }
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task ComponentsInheritThroughParentsAndNestedSpansAndRestoreOnExit()
    {
        using var input = TextDocumentConversionTests.Package("""
            <text:p text:style-name="P">base<text:span text:style-name="Canada">outer<text:span text:style-name="Script">inner</text:span>restored</text:span>tail</text:p>
            """, "", """
            <office:styles>
              <style:style style:name="P" style:family="paragraph"><style:text-properties fo:language="fr" fo:country="FR"/></style:style>
              <style:style style:name="Ancestor" style:family="text"><style:text-properties fo:language="fr" fo:country="FR"/></style:style>
              <style:style style:name="Canada" style:family="text" style:parent-style-name="Ancestor"><style:text-properties fo:country="CA"/></style:style>
              <style:style style:name="Script" style:family="text"><style:text-properties fo:script="Latn"/></style:style>
            </office:styles>
            """);
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var runs = Read(zip, "word/document.xml").Descendants(W + "r").Where(run => run.Element(W + "t") is not null).ToArray();
        Assert.Equal(new[] { "base", "outer", "inner", "restored", "tail" }, runs.Select(TextDocumentConversionTests.Text));
        Assert.Equal(new[] { "fr-FR", "fr-CA", "fr-Latn-CA", "fr-CA", "fr-FR" }, runs.Select(run => Language(run, "val")));
    }

    [Theory]
    [InlineData("", "val")]
    [InlineData("-asian", "eastAsia")]
    [InlineData("-complex", "bidi")]
    public async Task AFullTagOverridesImplementationDependentLegacyFallbacksAndTheirDescendants(string suffix, string attribute)
    {
        var prefix = suffix.Length == 0 ? "fo:" : "style:";
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">outer<text:span text:style-name=\"C\">child</text:span></text:p>",
            "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:rfc-language-tag" + suffix + "=\"de-CH-1996\" " + prefix + "language" + suffix + "=\"none\" " + prefix + "country" + suffix + "=\"none\"/></style:style>"
            + "<style:style style:name=\"C\" style:family=\"text\"><style:text-properties " + prefix + "language" + suffix + "=\"fr\" " + prefix + "country" + suffix + "=\"CA\"/></style:style>", "");
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        Assert.All(Read(zip, "word/document.xml").Descendants(W + "r").Where(run => run.Element(W + "t") is not null), run => Assert.Equal("de-CH-1996", Language(run, attribute)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefaultGraphicNonePairsUseInheritedLanguageWithLossPermission(bool includeLabel)
    {
        var body = "<text:p>Keep</text:p>" + (includeLabel ? GraphicLabel : "");
        using var baseline = TextDocumentConversionTests.Package(body, "", GraphicDefaults(""));
        using var source = TextDocumentConversionTests.Package(body, "", GraphicDefaults(LatinNone
            + """style:language-asian="none" style:country-asian="none" style:language-complex="none" style:country-complex="none" """));
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict,
            new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("styles.xml", strict.Diagnostic.Part);
        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var native = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), native);
        Assert.Collection(sink.Diagnostics,
            diagnostic => CheckOmittedGraphicLanguage(diagnostic, "Latin"),
            diagnostic => CheckOmittedGraphicLanguage(diagnostic, "East Asian"),
            diagnostic => CheckOmittedGraphicLanguage(diagnostic, "complex-script"));
        await Inspect(native, _ => { });
    }

    [Fact]
    public async Task DefaultGraphicNonePairKeepsValidOtherSlotsAndFullTagPrecedence()
    {
        const string retained = """
            style:rfc-language-tag-asian="zh-Hant-TW" style:language-asian="none" style:country-asian="none"
            style:language-complex="ar" style:country-complex="EG"
            """;
        using var source = TextDocumentConversionTests.Package(GraphicLabel, "", GraphicDefaults(LatinNone + retained));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        CheckOmittedGraphicLanguage(Assert.Single(sink.Diagnostics), "Latin");
        using var zip = new ZipArchive(new MemoryStream(output));
        var textbox = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "txbxContent"));
        var label = Assert.Single(textbox.Descendants(W + "r"), run => TextDocumentConversionTests.Text(run) == "Label");
        Assert.Equal("en-GB", Language(label, "val"));
        Assert.Equal("zh-Hant-TW", Language(label, "eastAsia"));
        Assert.Equal("ar-EG", Language(label, "bidi"));
    }

    [Theory]
    [InlineData("style:default-style", """style:family="paragraph" """, LatinNone)]
    [InlineData("style:style", """style:family="graphic" style:name="Named" """, LatinNone)]
    [InlineData("style:default-style", """style:family="graphic" """, """fo:language="none" """)]
    [InlineData("style:default-style", """style:family="graphic" """, """fo:country="none" """)]
    [InlineData("style:default-style", """style:family="graphic" """, """fo:language="inherit" fo:country="none" """)]
    [InlineData("style:default-style", """style:family="graphic" """, LatinNone + """fo:script="Latn" """)]
    public async Task GraphicLanguageExceptionStillRejectsUnqualifiedValues(string element, string family, string attributes)
    {
        using var source = TextDocumentConversionTests.Package("<text:p>Keep</text:p>", "",
            $"<office:styles><{element} {family}><style:text-properties {attributes}/></{element}></office:styles>");
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            source.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("styles.xml", error.Diagnostic.Part);
        }
    }

    [Theory]
    [InlineData("fo:language", "e")]
    [InlineData("fo:language", "none")]
    [InlineData("fo:language", "INHERIT")]
    [InlineData("fo:country", "USA")]
    [InlineData("fo:script", "Latin")]
    [InlineData("fo:script", "none")]
    [InlineData("style:language-asian", "1a")]
    [InlineData("style:country-asian", "_")]
    [InlineData("style:script-complex", "12ab")]
    [InlineData("style:rfc-language-tag", "en--US")]
    [InlineData("style:rfc-language-tag-asian", "-ja")]
    [InlineData("style:rfc-language-tag-complex", "ar_Arab")]
    [InlineData("style:rfc-language-tag", "")]
    public async Task MalformedKnownLanguagePropertiesFailUnderBothPolicies(string name, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", ParagraphStyle(name + "=\"" + value + "\""), "");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("content.xml", error.Diagnostic.Part);
        }
    }

    [Theory]
    [InlineData("fo:country=\"CA\"")]
    [InlineData("style:script-asian=\"Hant\"")]
    [InlineData("style:country-complex=\"EG\"")]
    public async Task UnresolvedActiveComponentsRequireLossPermissionAndKeepTheText(string properties)
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", ParagraphStyle(properties), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Severity == ConversionDiagnosticSeverity.Warning && diagnostic.Message.Contains("after inheritance", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Equal("keep", TextDocumentConversionTests.Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "lang"));
    }

    [Theory]
    [InlineData("val")]
    [InlineData("eastAsia")]
    [InlineData("bidi")]
    [InlineData(null)]
    public async Task SchemaValidLanguageLossOrMutationFailsTheIndependentIntent(string? attribute)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("languages.odt.xml");
        using var output = Copy(fixture.Output);
        foreach (var part in new[] { "word/document.xml", "word/styles.xml" })
        {
            Change(output, part, xml =>
            {
                foreach (var language in xml.Descendants(W + "lang").ToArray())
                { if (attribute is null) { language.Remove(); } else { language.SetAttributeValue(W + attribute, "es-ES"); } }
            });
        }
        await Inspect(output.ToArray(), path => Assert.NotEmpty(ContentExpectations.CheckNative(path, Expectations, "languages")));
    }

    [Fact]
    public async Task APartialNativeLanguageElementInheritsEachMissingAttributeFromTheLiveCharacterStyle()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("languages.odt.xml");
        using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml =>
        {
            var run = xml.Descendants(W + "r").Single(run => TextDocumentConversionTests.Text(run) == "Canada");
            var properties = run.Element(W + "rPr") ?? throw new InvalidDataException();
            properties.Element(W + "lang")?.Attribute(W + "val")?.Remove();
            properties.Element(W + "rStyle")?.Remove();
            properties.AddFirst(new XElement(W + "rStyle", new XAttribute(W + "val", "LocaleControl")));
        });
        Change(output, "word/styles.xml", xml => xml.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", "LocaleControl"),
            new XElement(W + "name", new XAttribute(W + "val", "Locale control")), new XElement(W + "rPr", new XElement(W + "lang", new XAttribute(W + "val", "fr-CA"))))));
        NativeDocumentMutation.Redirect(output, "styles.xml", "active-styles.xml", "styles");
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "languages")));
        Change(output, "word/active-styles.xml", xml => xml.Descendants(W + "style").Single(style => (string?)style.Attribute(W + "styleId") == "LocaleControl").Descendants(W + "lang").Single().SetAttributeValue(W + "val", "es-ES"));
        await Inspect(output.ToArray(), path => Assert.NotEmpty(ContentExpectations.CheckNative(path, Expectations, "languages")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BodyIntentFollowsTheLiveMainRelationshipWithTheOldCanonicalPartLeftIntact(bool mutateTail)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("languages.odt.xml");
        using var output = Copy(fixture.Output);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var document = Read(zip, "word/document.xml");
            if (mutateTail) { document.Descendants(W + "t").Single(text => text.Value == "Unchanged tail.").Value = "Changed tail."; }
            NativeDocumentMutation.RedirectRelatedPart(zip, "", "word/document.xml", "word/active.xml", "officeDocument", document);
        }
        await Inspect(output.ToArray(), path =>
        {
            var errors = ContentExpectations.CheckNative(path, Expectations, "languages");
            if (mutateTail) { Assert.Contains("Paragraph text/order/whitespace differs.", errors); }
            else { Assert.Empty(errors); }
        });
    }

    [Fact]
    public async Task TemporalFieldLocaleOverridesOnlyLatinAndKeepsOtherScriptLanguages()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">before<text:date style:data-style-name=\"Date\">cache</text:date>after</text:p>",
            ParagraphStyle("fo:language=\"en\" fo:country=\"US\" style:language-asian=\"ja\" style:country-asian=\"JP\" style:language-complex=\"ar\" style:country-complex=\"EG\"")
            + "<number:date-style xmlns:number=\"urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0\" style:name=\"Date\" number:language=\"fr\" number:country=\"CA\"><number:year/></number:date-style>", "");
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var runs = Read(zip, "word/document.xml").Descendants(W + "r").Where(run => run.Element(W + "t") is not null).ToArray();
        Assert.Equal(new[] { "en-US", "fr-CA", "en-US" }, runs.Select(run => Language(run, "val")));
        Assert.All(runs, run => { Assert.Equal("ja-JP", Language(run, "eastAsia")); Assert.Equal("ar-EG", Language(run, "bidi")); });
    }

    [Fact]
    public async Task HeaderNoteTableAndListTextUseTheSameScopedLanguagePath()
    {
        using var input = TextDocumentConversionTests.Package("""
            <text:p text:style-name="P">body<text:note text:id="note" text:note-class="footnote"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name="P">note</text:p></text:note-body></text:note></text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell><text:p text:style-name="P">cell</text:p></table:table-cell></table:table-row></table:table>
            <text:list text:style-name="L"><text:list-item><text:p text:style-name="P">item</text:p></text:list-item></text:list>
            """, "", """
            <office:styles>
              <style:style style:name="P" style:family="paragraph" style:master-page-name="Page"><style:text-properties fo:language="fr" fo:country="CA"/></style:style>
              <text:list-style style:name="L"><text:list-level-style-number text:level="1" style:num-format="1"><style:text-properties style:language-complex="ar" style:country-complex="EG"/></text:list-level-style-number></text:list-style>
            </office:styles>
            <office:automatic-styles><style:page-layout style:name="Layout"/><style:style style:name="H" style:family="paragraph"><style:text-properties fo:language="de" fo:country="CH"/></style:style></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Page" style:page-layout-name="Layout"><style:header><text:p text:style-name="H">header</text:p></style:header></style:master-page></office:master-styles>
            """);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var (part, text, tag) in new[] { ("word/document.xml", "cell", "fr-CA"), ("word/document.xml", "item", "fr-CA"), ("word/footnotes.xml", "note", "fr-CA"), ("word/header1.xml", "header", "de-CH") })
        { Assert.Equal(tag, Language(Read(zip, part).Descendants(W + "r").Single(run => TextDocumentConversionTests.Text(run) == text), "val")); }
        Assert.Contains(Read(zip, "word/numbering.xml").Descendants(W + "lang"), language => (string?)language.Attribute(W + "bidi") == "ar-EG");
    }

    [Fact]
    public async Task APartialNumberingLabelLocaleDoesNotBorrowOneParagraphsLanguageForEveryOccurrence()
    {
        using var input = TextDocumentConversionTests.Package("<text:list text:style-name=\"L\"><text:list-item><text:p text:style-name=\"P\">item</text:p></text:list-item></text:list>",
            ParagraphStyle("fo:language=\"fr\" fo:country=\"FR\"") + "<text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"><style:text-properties fo:country=\"CA\"/></text:list-level-style-number></text:list-style>", "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("after inheritance", StringComparison.Ordinal));
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        Assert.DoesNotContain(Read(zip, "word/numbering.xml").Descendants(W + "lang"), language => (string?)language.Attribute(W + "val") == "fr-CA");
        Assert.Equal("fr-FR", Language(Read(zip, "word/document.xml").Descendants(W + "r").Single(run => TextDocumentConversionTests.Text(run) == "item"), "val"));
    }

    [Fact]
    public async Task OutstandingLanguageStyleWritesRetainAdmissionThroughCancellationAndReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("languages.odt.xml");
        using var input = Copy(fixture.Input); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/styles.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var held = budget.Current; Assert.True(held > 0);
            cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current);
        }
        finally
        {
            output.Release.TrySetResult();
            try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        input.Position = 0; using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public async Task AdmissionAndCancellationAcrossLanguageReadsAndWritesRefundTheBorrowedRoot()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("languages.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static string ParagraphStyle(string attributes) => "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties " + attributes + "/></style:style>";
    private static string GraphicDefaults(string attributes) => $"""
        <office:styles>
          {ParagraphDefaults}
          <style:default-style style:family="graphic">
            <style:graphic-properties draw:fill="solid" draw:fill-color="#eeeeee" draw:stroke="none"/>
            <style:text-properties fo:font-weight="bold" {attributes}/>
          </style:default-style>
        </office:styles>
        """;

    private static void CheckOmittedGraphicLanguage(ConversionDiagnostic diagnostic, string slot)
    {
        Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code);
        Assert.Equal("styles.xml", diagnostic.Part);
        Assert.Contains(slot + " language and country", diagnostic.Message, StringComparison.Ordinal);
    }

    private static string? Language(XElement run, string attribute) => (string?)run.Element(W + "rPr")?.Element(W + "lang")?.Attribute(W + attribute);
    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); }
    }
    private static MemoryStream Copy(byte[] bytes) { var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0; return stream; }
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static void Change(MemoryStream input, string part, Action<XDocument> change)
    { using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true)) { var xml = Read(zip, part); change(xml); Write(zip, part, xml); } input.Position = 0; }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }

    private static async Task Inspect(byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
}
