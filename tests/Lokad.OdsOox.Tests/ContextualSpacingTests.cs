using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ContextualSpacingTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace S = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace F = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/contextual-spacing-expectations.json");

    [Fact]
    public async Task AuthoredCommonStylePairsAutomaticFormattingAndMixedResetsMeetIntent()
    { var fixture = await FeatureFixtureSource.CreateAsync("contextual-spacing.odt.xml"); await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "contextual-spacing"))); }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task BothSourceFlagsMustBeEnabledDespiteDifferentAutomaticStyles(bool first, bool second)
    {
        using var input = Pair(first, second); var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output)); var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        if (first && second) { Assert.Equal(StyleId(paragraphs[0]), StyleId(paragraphs[1])); }
        else if (first || second) { Assert.NotEqual(StyleId(paragraphs[0]), StyleId(paragraphs[1])); }
        Assert.Equal(first ? "1" : "0", Flag(paragraphs[0])); Assert.Equal(second ? "1" : "0", Flag(paragraphs[1]));
        await PairIntent(output, first && second, false);
    }

    [Fact]
    public async Task DifferentNamedStylesStayDistinctEvenWhenTheyShareAParentAndFormatting()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">First</text:p><text:p text:style-name=\"Q\">Second</text:p>", "", "<office:styles>" + Named("P", null, true) + Named("Q", "P", true) + "</office:styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await PairIntent(output, false, false);
        using var zip = new ZipArchive(new MemoryStream(output)); var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray(); Assert.NotEqual(StyleId(paragraphs[0]), StyleId(paragraphs[1]));
    }

    [Fact]
    public async Task ParentlessAutomaticStylesAndUnstyledParagraphsShareTheEnabledDefaultGroup()
    {
        using var input = TextDocumentConversionTests.Package("<text:p>First</text:p><text:p text:style-name=\"A\">Second</text:p>", """
            <style:style style:name="A" style:family="paragraph">
              <style:paragraph-properties style:contextual-spacing="true" fo:margin-top="0pt"/>
            </style:style>
            """, """
            <office:styles><style:default-style style:family="paragraph">
              <style:paragraph-properties style:contextual-spacing="true" fo:margin-top="6pt" fo:margin-bottom="12pt"/>
            </style:default-style></office:styles>
            """);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await PairIntent(output, true, false);
        var margins = JsonSerializer.SerializeToElement(new[] { new { index = 0, before = 120, after = 240 }, new { index = 1, before = 0, after = 240 } });
        await Inspect(output, path => Assert.Empty(ParagraphFormattingExpectations.Check(path, margins)));
        using var edited = Copy(output);
        Change(edited, "word/styles.xml", xml => xml.Descendants(W + "pPrDefault").Single().Descendants(W + "spacing").Single()
            .SetAttributeValue(W + "before", "300"));
        await Inspect(edited.ToArray(), path => Assert.Equal("Paragraph spacing differs: before", Assert.Single(ParagraphFormattingExpectations.Check(path, margins))));
    }

    [Fact]
    public async Task AutomaticParagraphMarkFontsSurviveTheCommonStyleBinding()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("contextual-spacing.odt.xml"); using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml => xml.Descendants(S + "style").Single(style => (string?)style.Attribute(S + "name") == "A1").Element(S + "text-properties")?.SetAttributeValue(F + "font-size", "20pt"));
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        var p = Read(zip, "word/document.xml").Descendants(W + "p").First(); var mark = p.Element(W + "pPr")?.Element(W + "rPr");
        Assert.Equal("40", (string?)mark?.Element(W + "sz")?.Attribute(W + "val")); Assert.Equal("0000FF", (string?)mark?.Element(W + "color")?.Attribute(W + "val"));
        Assert.Equal("40", (string?)p.Element(W + "r")?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
    }

    [Fact]
    public async Task EquivalentBooleanWhitespaceKeepsIdenticalBytes()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("contextual-spacing.odt.xml"); using var input = Copy(fixture.Input);
        foreach (var part in new[] { "content.xml", "styles.xml" })
        { Change(input, part, xml => { foreach (var attr in xml.Descendants().Attributes(S + "contextual-spacing")) { attr.Value = attr.Value == "true" ? " true " : "\tfalse\t"; } }); }
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("True")]
    [InlineData("FALSE")]
    [InlineData("2")]
    [InlineData("-1")]
    [InlineData("1")]
    [InlineData("0")]
    public async Task MalformedKnownBooleansFailUnderBothPolicies(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Pair(true, false); Change(input, "content.xml", xml => xml.Descendants(S + "paragraph-properties").First().SetAttributeValue(S + "contextual-spacing", value));
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy)); Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Fact]
    public async Task AFalseResetInAnAutomaticStyleKeepsTheUnsuppressedBoundary()
    {
        using var input = Pair(true, false); var output = await TextDocumentConversionTests.ConvertBytes(input); await PairIntent(output, false, false);
        using var mutated = Copy(output); Change(mutated, "word/document.xml", xml =>
        {
            var paragraphs = xml.Descendants(W + "p").ToArray(); paragraphs[1].Element(W + "pPr")?.Element(W + "pStyle")?.SetAttributeValue(W + "val", StyleId(paragraphs[0]));
        });
        // Both declared flags and margins are unchanged; this mutation introduces
        // one-sided native suppression and must still fail independent intent.
        await PairIntent(mutated.ToArray(), false, true);
    }

    [Fact]
    public async Task BreakingTheCommonStyleBindingFailsEvenWithEveryDirectPropertyIntact()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("contextual-spacing.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => xml.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "pStyle")?.SetAttributeValue(W + "val", "CDefault"));
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph pair spacing suppression differs.", ContentExpectations.CheckNative(path, Expectations, "contextual-spacing")));
    }

    [Fact]
    public async Task AttributeLevelSpacingInheritanceFollowsTheLiveRenamedStylePart()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("contextual-spacing.odt.xml"); using var output = Copy(fixture.Output);
        NativeDocumentMutation.Redirect(output, "styles.xml", "active-styles.xml", "styles"); await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "contextual-spacing")));
        Change(output, "word/active-styles.xml", xml => xml.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "P")
            .Element(W + "pPr")?.Element(W + "spacing")?.SetAttributeValue(W + "after", "300"));
        var expectedMargins = JsonSerializer.SerializeToElement(new[] { 300, 300, 300, 300, 240, 240 }
            .Select((after, index) => new { index, before = 120, after }));
        await Inspect(output.ToArray(), path => Assert.Empty(ParagraphFormattingExpectations.Check(path, expectedMargins)));
    }

    [Theory]
    [InlineData("6pt", "120")]
    [InlineData("0pt", "0")]
    public async Task AutomaticLocalMarginSurvivesIndependentlyOfTheCommonStyle(string localMargin, string twips)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("contextual-spacing.odt.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml => xml.Descendants(S + "style").Single(style => (string?)style.Attribute(S + "name") == "A1")
            .Element(S + "paragraph-properties")?.SetAttributeValue(F + "margin-top", localMargin));
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").Take(2).ToArray();
        Assert.Equal(StyleId(paragraphs[1]), StyleId(paragraphs[0]));
        var spacing = paragraphs[0].Element(W + "pPr")?.Element(W + "spacing");
        Assert.Equal(twips, (string?)spacing?.Attribute(W + "before"));
        Assert.Null(spacing?.Attribute(W + "after"));
    }

    [Fact]
    public async Task PairedMarginsWithAnExplicitResetKeepFixedLineHeightInherited()
    {
        const string body = """
            <text:p text:style-name="Off">first reset</text:p>
            <text:p text:style-name="Off">second reset</text:p>
            <text:p text:style-name="On">enabled</text:p>
            <text:p text:style-name="Equal">authored height</text:p>
            <text:p text:style-name="Left">extra margin</text:p>
            """;
        const string parent = """
            <office:styles>
              <style:style style:name="Fixed" style:family="paragraph">
                <style:paragraph-properties fo:line-height="24pt" style:contextual-spacing="true"/>
              </style:style>
            </office:styles>
            """;
        var profiles = new[]
        {
            (Name: "Off", Flag: "false", Extra: "", Inherits: true),
            (Name: "On", Flag: "true", Extra: "", Inherits: false),
            (Name: "Equal", Flag: "false", Extra: """ fo:line-height="24pt" """, Inherits: false),
            (Name: "Left", Flag: "false", Extra: """ fo:margin-left="3pt" """, Inherits: false)
        };
        var automatic = string.Concat(profiles.Select(row => $"""
            <style:style style:name="{row.Name}" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" style:contextual-spacing="{row.Flag}"{row.Extra}/>
            </style:style>
            """));
        using var input = TextDocumentConversionTests.Package(body, automatic, parent);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var styles = Read(zip, "word/styles.xml").Descendants(W + "style").ToArray();
        XElement Named(string name) => Assert.Single(styles, style => (string?)style.Element(W + "name")?.Attribute(W + "val") == name);
        var fixedStyle = Named("Fixed");
        var fixedId = (string?)fixedStyle.Attribute(W + "styleId");
        Assert.Equal("1", Flag(fixedStyle));
        AssertLine(fixedStyle, false);

        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(5, paragraphs.Length);
        Assert.Equal(StyleId(paragraphs[0]), StyleId(paragraphs[1]));
        Assert.Equal("0", Flag(paragraphs[1]));
        AssertLine(paragraphs[1], true);
        foreach (var (paragraph, row) in new[] { paragraphs[0], paragraphs[2], paragraphs[3], paragraphs[4] }.Zip(profiles))
        {
            var style = Named(row.Name);
            Assert.Equal(fixedId, (string?)style.Element(W + "basedOn")?.Attribute(W + "val"));
            var spacing = style.Element(W + "pPr")?.Element(W + "spacing");
            Assert.Equal("100", (string?)spacing?.Attribute(W + "before"));
            Assert.Equal("140", (string?)spacing?.Attribute(W + "after"));
            Assert.Equal(row.Flag == "true" ? "1" : "0", Flag(style));
            AssertLine(style, row.Inherits);
            AssertLine(paragraph, row.Inherits);
            Assert.Equal(row.Flag == "true" ? "1" : "0", Flag(paragraph));
            if (row.Flag == "false") { Assert.Equal((string?)style.Attribute(W + "styleId"), StyleId(paragraph)); }
            else { Assert.NotEqual((string?)style.Attribute(W + "styleId"), StyleId(paragraph)); }
        }

        static void AssertLine(XElement owner, bool inherited)
        {
            var spacing = owner.Element(W + "pPr")?.Element(W + "spacing");
            Assert.Equal(inherited ? null : "480", (string?)spacing?.Attribute(W + "line"));
            Assert.Equal(inherited ? null : "exact", (string?)spacing?.Attribute(W + "lineRule"));
        }
    }

    [Fact]
    public async Task AnOmittedNativeContextualFlagUsesTheDisabledDefault()
    {
        using var input = Pair(false, false); using var output = Copy(await TextDocumentConversionTests.ConvertBytes(input));
        foreach (var part in new[] { "word/document.xml", "word/styles.xml" }) { Change(output, part, xml => { foreach (var node in xml.Descendants(W + "contextualSpacing").ToArray()) { node.Remove(); } }); }
        await PairIntent(output.ToArray(), false, false);
    }

    [Fact]
    public async Task ParagraphStyleSelectionStillDiagnosesConditionalStyles()
    {
        using var input = Pair(true, true); Change(input, "content.xml", xml => xml.Descendants(XName.Get("p", "urn:oasis:names:tc:opendocument:xmlns:text:1.0")).First().SetAttributeValue(XName.Get("cond-style-name", "urn:oasis:names:tc:opendocument:xmlns:text:1.0"), "P"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
    }

    [Fact]
    public async Task HeaderNoteAndCellParagraphsUseCommonStyleIdentityWithinEachArea()
    {
        const string pair = "<text:p text:style-name=\"P\">First</text:p><text:p text:style-name=\"P\">Second</text:p>";
        var header = "<text:p text:style-name=\"HA\">First</text:p><text:p text:style-name=\"HB\">Second</text:p>";
        var headerStyles = "<style:style style:name=\"HA\" style:family=\"paragraph\" style:parent-style-name=\"P\"><style:text-properties fo:font-size=\"14pt\"/></style:style><style:style style:name=\"HB\" style:family=\"paragraph\" style:parent-style-name=\"P\"/>";
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"Page\">body<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body>" + pair + "</text:note-body></text:note></text:p><table:table><table:table-column/><table:table-row><table:table-cell>" + pair + "</table:table-cell></table:table-row></table:table>", "", "<office:styles>" + Named("P", null, true) + "<style:style style:name=\"Page\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles><office:automatic-styles><style:page-layout style:name=\"Layout\"/>" + headerStyles + "</office:automatic-styles><office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header>" + header + "</style:header></style:master-page></office:master-styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var part in new[] { "word/document.xml", "word/header1.xml", "word/footnotes.xml" })
        {
            var paragraphs = Read(zip, part).Descendants(W + "p").Where(p => TextDocumentConversionTests.Text(p) is "First" or "Second").ToArray(); Assert.Equal(2, paragraphs.Length); Assert.Equal(StyleId(paragraphs[0]), StyleId(paragraphs[1])); Assert.All(paragraphs, p => Assert.Equal("1", Flag(p)));
            if (part.EndsWith("header1.xml", StringComparison.Ordinal)) { Assert.Equal("28", (string?)paragraphs[0].Element(W + "pPr")?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val")); }
        }
    }

    [Fact]
    public async Task HeldStyleWritesRemainOwnedThroughCancellationAndPermitReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("contextual-spacing.odt.xml"); using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try { await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); }
        finally { output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { } }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); input.Position = 0; using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public async Task AdmissionAndCancellationAcrossStyleGroupingRefundTheBorrowedRoot()
    { var fixture = await FeatureFixtureSource.CreateAsync("contextual-spacing.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024); }

    private static string Named(string name, string? parent, bool enabled) => "<style:style style:name=\"" + name + "\" style:family=\"paragraph\"" + (parent is null ? "" : " style:parent-style-name=\"" + parent + "\"") + "><style:paragraph-properties style:contextual-spacing=\"" + (enabled ? "true" : "false") + "\" fo:margin-top=\"6pt\" fo:margin-bottom=\"12pt\"/></style:style>";
    private static MemoryStream Pair(bool first, bool second) => TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">First</text:p><text:p text:style-name=\"B\">Second</text:p>", Automatic("A", first) + Automatic("B", second), "<office:styles>" + Named("P", null, true) + "</office:styles>");
    private static string Automatic(string name, bool enabled) => "<style:style style:name=\"" + name + "\" style:family=\"paragraph\" style:parent-style-name=\"P\"><style:paragraph-properties style:contextual-spacing=\"" + (enabled ? "true" : "false") + "\"/></style:style>";
    private static string? Flag(XElement paragraph) => (string?)paragraph.Element(W + "pPr")?.Element(W + "contextualSpacing")?.Attribute(W + "val");
    private static string? StyleId(XElement paragraph) => (string?)paragraph.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val");
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static MemoryStream Copy(byte[] bytes) { var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0; return stream; }
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static void Change(MemoryStream stream, string part, Action<XDocument> change) { using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true)) { var xml = Read(zip, part); change(xml); Write(zip, part, xml); } stream.Position = 0; }

    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy)
    { using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); return output.ToArray(); } finally { Assert.Equal(0, budget.Current); } }
    private static async Task PairIntent(byte[] bytes, bool suppressed, bool differs)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try { await File.WriteAllTextAsync(path, "{\"documents\":{\"pair\":{\"paragraphs\":[\"First\",\"Second\"],\"paragraphSpacingPairs\":[{\"first\":0,\"second\":1,\"suppressed\":" + (suppressed ? "true" : "false") + "}]}}}"); await Inspect(bytes, package => { var errors = ContentExpectations.CheckNative(package, path, "pair"); if (differs) { Assert.Contains("Paragraph pair spacing suppression differs.", errors); } else { Assert.Empty(errors); } }); }
        finally { File.Delete(path); }
    }
    private static async Task Inspect(byte[] bytes, Action<string> check)
    { var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx"); try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); } finally { File.Delete(path); } }
}
