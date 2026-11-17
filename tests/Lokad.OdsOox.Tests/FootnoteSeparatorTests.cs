using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class FootnoteSeparatorFixture : IAsyncLifetime
{
    public byte[] Input { get; private set; } = [];
    public byte[] Output { get; private set; } = [];
    public async Task InitializeAsync() => (Input, Output) = await FeatureFixtureSource.CreateAsync("footnote-separators.odt.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class FootnoteSeparatorTests(FootnoteSeparatorFixture fixture) : IClassFixture<FootnoteSeparatorFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace V = "urn:schemas-microsoft-com:vml", O = "urn:schemas-microsoft-com:office:office";
    private static readonly XNamespace S = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", T = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/footnote-separators-expectations.json");

    [Fact]
    public Task OriginalBodyNotesAndSeparatorPoliciesHaveIndependentIntent() => Inspect(fixture.Output, path =>
    {
        Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry"));
    });

    [Theory]
    [InlineData("percentage")] [InlineData("height")] [InlineData("color")] [InlineData("alignment")]
    [InlineData("visibility")] [InlineData("shading")] [InlineData("before")] [InlineData("after")]
    [InlineData("automatic-spacing")] [InlineData("indent")]
    [InlineData("binding")] [InlineData("continuation")]
    [InlineData("baseline")] [InlineData("removed-baseline")]
    [InlineData("opacity")] [InlineData("shadow")] [InlineData("inactive-fallback")]
    [InlineData("hidden")] [InlineData("superscript")] [InlineData("paragraph-shading")]
    public async Task SchemaValidSeparatorCorruptionsFailWithoutChangingOriginalTextOrNotes(string mutation)
    {
        using var output = Copy(fixture.Output);
        Change(output, mutation == "binding" ? "word/settings.xml" : "word/footnotes.xml", xml =>
        {
            if (mutation == "binding") { xml.Descendants(W + "footnotePr").Single().Elements(W + "footnote").First().Remove(); return; }
            var note = xml.Root?.Elements(W + "footnote").Single(n => (string?)n.Attribute(W + "type") == (mutation == "continuation" ? "continuationSeparator" : "separator")) ?? throw new InvalidDataException();
            var rect = note.Descendants(V + "rect").Single(); var p = note.Element(W + "p") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "percentage": case "continuation": rect.SetAttributeValue(O + "hrpct", "500"); break;
                case "height": rect.SetAttributeValue("style", "width:0pt;height:3pt"); break;
                case "color": rect.SetAttributeValue("fillcolor", "#FF0000"); break;
                case "alignment": rect.SetAttributeValue(O + "hralign", "left"); break;
                case "visibility": rect.SetAttributeValue("filled", "f"); break;
                case "shading": rect.SetAttributeValue(O + "hrnoshade", "f"); break;
                case "before": case "after": p.Element(W + "pPr")?.Element(W + "spacing")?.SetAttributeValue(W + mutation, "0"); break;
                case "automatic-spacing": p.Element(W + "pPr")?.Element(W + "spacing")?.SetAttributeValue(W + "afterAutospacing", "1"); break;
                case "indent": p.Element(W + "pPr")?.Element(W + "ind")?.SetAttributeValue(W + "left", "100"); break;
                case "baseline": rect.Ancestors(W + "r").Single().Element(W + "rPr")?.Element(W + "position")?.SetAttributeValue(W + "val", "0"); break;
                case "removed-baseline": rect.Ancestors(W + "r").Single().Element(W + "rPr")?.Element(W + "position")?.Remove(); break;
                case "opacity": rect.Add(new XElement(V + "fill", new XAttribute("opacity", "0.5"))); break;
                case "shadow": rect.Add(new XElement(V + "shadow", new XAttribute("on", "t"))); break;
                case "hidden": rect.Ancestors(W + "r").Single().Element(W + "rPr")?.Element(W + "vanish")?.SetAttributeValue(W + "val", "1"); break;
                case "superscript": rect.Ancestors(W + "r").Single().Element(W + "rPr")?.Element(W + "vertAlign")?.SetAttributeValue(W + "val", "superscript"); break;
                case "paragraph-shading": p.Element(W + "pPr")?.Element(W + "shd")?.SetAttributeValue(W + "val", "clear"); p.Element(W + "pPr")?.Element(W + "shd")?.SetAttributeValue(W + "fill", "FF0000"); break;
                case "inactive-fallback":
                    XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
                    var run = rect.Ancestors(W + "r").Single(); var copy = new XElement(run);
                    run.ReplaceWith(new XElement(mc + "AlternateContent", new XAttribute(XNamespace.Xmlns + "wps", "http://schemas.microsoft.com/office/word/2010/wordprocessingShape"),
                        new XElement(mc + "Choice", new XAttribute("Requires", "wps"), new XElement(W + "r")), new XElement(mc + "Fallback", copy)));
                    break;
            }
        });
        await Inspect(output.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "geometry")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task ChangedNoteTextFailsContentAlone()
    {
        using var output = Copy(fixture.Output);
        Change(output, "word/footnotes.xml", xml => xml.Descendants(W + "t").Single().Value = "Changed note.");
        await Inspect(output.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")); Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task LivePartsStylesAndSpecialIdsControlSeparatorIntentWithCanonicalPartsIntact()
    {
        using var output = Copy(fixture.Output);
        foreach (var (part, kind) in new[] { ("footnotes", "footnotes"), ("settings", "settings"), ("styles", "styles"), ("document", "officeDocument") })
        { NativeDocumentMutation.Redirect(output, part + ".xml", "live-" + part + ".xml", kind); }
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")));
        Change(output, "word/live-footnotes.xml", xml =>
        {
            foreach (var p in xml.Descendants(W + "footnote").Where(n => n.Attribute(W + "type") is not null).Elements(W + "p"))
            {
                p.Element(W + "pPr")?.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", "SeparatorPolicy")));
                p.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "before")?.Remove();
            }
        });
        Change(output, "word/live-styles.xml", xml => xml.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "SeparatorPolicy"),
            new XElement(W + "pPr", new XElement(W + "spacing", new XAttribute(W + "before", "120"))))));
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")));
        Change(output, "word/live-styles.xml", xml => xml.Descendants(W + "style").Single(n => (string?)n.Attribute(W + "styleId") == "SeparatorPolicy").Descendants(W + "spacing").Single().SetAttributeValue(W + "before", "0"));
        await Inspect(output.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "geometry")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task EquivalentNativeColorsFlagsIdsAndInertWidthCachesDoNotInventDifferences()
    {
        using var output = Copy(fixture.Output);
        Change(output, "word/footnotes.xml", xml =>
        {
            foreach (var n in xml.Root?.Elements(W + "footnote").Where(n => n.Attribute(W + "type") is not null) ?? [])
            {
                n.SetAttributeValue(W + "id", (string?)n.Attribute(W + "type") == "separator" ? "11" : "12");
                var rect = n.Descendants(V + "rect").Single(); rect.SetAttributeValue("fillcolor", "#369"); rect.SetAttributeValue("style", "width:999pt;height:2.000pt");
                rect.Attribute(O + "hrstd")?.Remove(); rect.SetAttributeValue("filled", "true"); rect.SetAttributeValue("stroked", "false");
            }
        });
        Change(output, "word/settings.xml", xml =>
        {
            var refs = xml.Descendants(W + "footnotePr").Single().Elements(W + "footnote").ToArray(); refs[0].SetAttributeValue(W + "id", "11"); refs[1].SetAttributeValue(W + "id", "12");
        });
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")));
    }

    [Fact]
    public async Task TheNativeStandardWidthDefaultMeansFullWidthInsteadOfTheZeroCssCache()
    {
        using var output = Copy(fixture.Output);
        Change(output, "word/footnotes.xml", xml =>
        {
            foreach (var rect in xml.Descendants(V + "rect")) { rect.Attribute(O + "hrpct")?.Remove(); }
        });
        await Inspect(output.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "geometry"));
            var fullWidth = JsonSerializer.SerializeToElement(new { thickness = 40, percentage = 100, color = "336699", alignment = "right", before = 120, after = 180, lineStyle = "solid" });
            Assert.Empty(FootnoteSeparatorExpectations.Check(path, fullWidth));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task ACoherentCharacterStyleCanCarryTheBaselineInsteadOfDirectFormatting()
    {
        using var output = Copy(fixture.Output);
        Change(output, "word/footnotes.xml", xml =>
        {
            foreach (var rect in xml.Descendants(V + "rect"))
            {
                var pr = rect.Ancestors(W + "r").Single().Element(W + "rPr") ?? throw new InvalidDataException();
                pr.Element(W + "position")?.Remove(); pr.AddFirst(new XElement(W + "rStyle", new XAttribute(W + "val", "SeparatorBaseline")));
            }
        });
        Change(output, "word/styles.xml", xml => xml.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", "SeparatorBaseline"),
            new XElement(W + "rPr", new XElement(W + "position", new XAttribute(W + "val", "-5"))))));
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")));
    }

    [Fact]
    public async Task TenthPercentWidthsRemainExactLiveNativeValues()
    {
        using var input = Copy(fixture.Input); Change(input, "styles.xml", xml => xml.Descendants(S + "footnote-sep").Single().SetAttributeValue(S + "rel-width", "25.5%"));
        var expected = JsonSerializer.SerializeToElement(new { thickness = 40, percentage = 25.5m, color = "336699", alignment = "right", before = 120, after = 180, lineStyle = "solid" });
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(FootnoteSeparatorExpectations.Check(path, expected)));
    }

    [Fact]
    public async Task PageDefaultsSourceLexicalEquivalentsAndUnusedDefinitionsKeepExactNativeBytes()
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            var props = xml.Descendants(S + "page-layout-properties").Single(); var sep = props.Element(S + "footnote-sep") ?? throw new InvalidDataException();
            sep.SetAttributeValue(S + "width", "+2.000pt"); sep.SetAttributeValue(S + "rel-width", " 25.000% "); sep.SetAttributeValue(S + "color", "#336699");
            var defaults = new XElement(S + "default-page-layout", new XElement(S + "page-layout-properties", new XElement(sep))); sep.Remove();
            xml.Descendants(XName.Get("styles", "urn:oasis:names:tc:opendocument:xmlns:office:1.0")).Single().Add(defaults);
            var layout = xml.Descendants(S + "page-layout").Single(); var unused = new XElement(layout); unused.SetAttributeValue(S + "name", "Unused");
            unused.Element(S + "page-layout-properties")?.Add(new XElement(S + "footnote-sep", new XElement(defaults).Descendants(S + "footnote-sep").Single().Attributes()));
            unused.Descendants(S + "footnote-sep").Single().SetAttributeValue(S + "rel-width", "50%"); layout.AddBeforeSelf(unused);
        });
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData("none")] [InlineData("0%")]
    public async Task ExplicitEmptyPaintOrLengthRetainsTheAuthoredPolicy(string value)
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml => xml.Descendants(S + "footnote-sep").Single().SetAttributeValue(S + (value == "none" ? "line-style" : "rel-width"), value));
        var expected = JsonSerializer.SerializeToElement(new { thickness = 40, percentage = value == "none" ? 25 : 0, color = "336699", alignment = "right", before = 120, after = 180, lineStyle = value == "none" ? "none" : "solid" });
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(FootnoteSeparatorExpectations.Check(path, expected)));
    }

    [Theory]
    [InlineData("width", "0pt")]
    [InlineData("rel-width", "0%")]
    public async Task ZeroGeometryCannotConcealTheLossOfAnActivePaintPolicy(string attribute, string value)
    {
        using var input = Copy(fixture.Input); Change(input, "styles.xml", xml => xml.Descendants(S + "footnote-sep").Single().SetAttributeValue(S + attribute, value));
        using var output = Copy(await TextDocumentConversionTests.ConvertBytes(input));
        var expected = JsonSerializer.SerializeToElement(new { thickness = attribute == "width" ? 0 : 40, percentage = attribute == "rel-width" ? 0 : 25, color = "336699", alignment = "right", before = 120, after = 180, lineStyle = "solid" });
        await Inspect(output.ToArray(), path => Assert.Empty(FootnoteSeparatorExpectations.Check(path, expected)));
        Change(output, "word/footnotes.xml", xml => xml.Descendants(V + "rect").First().SetAttributeValue("filled", "f"));
        await Inspect(output.ToArray(), path =>
        {
            Assert.NotEmpty(FootnoteSeparatorExpectations.Check(path, expected)); Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task SelectedPolicyWithoutNoteBodiesWritesOnlySpecialStoriesAndAddsNoBodyReplay()
    {
        using var source = Copy(fixture.Input); Change(source, "content.xml", xml => xml.Descendants(T + "note").Remove());
        using var input = new ZipPartReadStream(source.ToArray(), "content.xml"); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        await TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(3, input.PartReads);
        await Inspect(output.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")); using var zip = ZipFile.OpenRead(path);
            Assert.Equal(2, TextDocumentConversionTests.Read(zip, "word/footnotes.xml").Root?.Elements(W + "footnote").Count());
            Assert.DoesNotContain(zip.Entries, n => n.FullName == "word/_rels/footnotes.xml.rels");
        });
    }

    [Theory]
    [InlineData("0in")] [InlineData("+000.000pt")]
    public async Task ExactZeroFootnoteAreaCapsAreEquivalentToTheNativeUnboundedDefault(string value)
    {
        using var input = Copy(fixture.Input); Change(input, "styles.xml", xml => xml.Descendants(S + "page-layout-properties").Single().SetAttributeValue(S + "footnote-max-height", value));
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData("0.0001pt")] [InlineData("0.00000000000000000000000000000000000000001pt")] [InlineData("20pt")]
    public async Task NonzeroCapsCannotHideBehindNativeOrDecimalRounding(string value)
    {
        using var input = Copy(fixture.Input); Change(input, "styles.xml", xml => xml.Descendants(S + "page-layout-properties").Single().SetAttributeValue(S + "footnote-max-height", value));
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
    }

    [Theory]
    [InlineData("rel-width", "25.01%")]
    [InlineData("rel-width", "25.000000000000000000000000000000000001%")]
    [InlineData("rel-width", "101%")]
    [InlineData("line-style", "dotted")]
    public async Task UnqualifiedPoliciesNeedExplicitLossPermission(string attribute, string value)
    {
        using var input = Copy(fixture.Input); Change(input, "styles.xml", xml => xml.Descendants(S + "footnote-sep").Single().SetAttributeValue(S + attribute, value));
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), _ => Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData("rel-width", "NaN%")]
    [InlineData("rel-width", "-1%")]
    [InlineData("rel-width", "-0.000000000000000000000000000000000001%")]
    [InlineData("rel-width", "25")]
    [InlineData("width", "oops")]
    [InlineData("color", "#369")]
    [InlineData("adjustment", "middle")]
    [InlineData("line-style", "bumpy")]
    [InlineData("footnote-max-height", "-1pt")]
    [InlineData("footnote-max-height", "NaNpt")]
    [InlineData("footnote-max-height", "oops")]
    public async Task MalformedKnownValuesFailBothPolicies(string attribute, string value)
    {
        using var input = Copy(fixture.Input); Change(input, "styles.xml", xml => xml.Descendants(S + (attribute == "footnote-max-height" ? "page-layout-properties" : "footnote-sep")).Single().SetAttributeValue(S + attribute, value));
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DifferentSelectedPagePoliciesNeedLossPermissionAndRetainTheFirst(bool firstAuthored)
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            var layout = xml.Descendants(S + "page-layout").Single(); var other = new XElement(layout); other.SetAttributeValue(S + "name", "Other");
            if (firstAuthored) { other.Descendants(S + "footnote-sep").Single().SetAttributeValue(S + "color", "#FF0000"); }
            else { layout.Descendants(S + "footnote-sep").Single().Remove(); }
            layout.AddAfterSelf(other);
            var master = xml.Descendants(S + "master-page").Single(); var next = new XElement(master); next.SetAttributeValue(S + "name", "Other"); next.SetAttributeValue(S + "page-layout-name", "Other"); master.AddAfterSelf(next);
        });
        Change(input, "content.xml", xml =>
        {
            xml.Descendants(S + "style").Single().AddAfterSelf(new XElement(S + "style", new XAttribute(S + "name", "Next"), new XAttribute(S + "family", "paragraph"), new XAttribute(S + "master-page-name", "Other")));
            xml.Descendants(T + "p").Last().SetAttributeValue(T + "style-name", "Next");
        });
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("document-wide", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await Inspect(output, path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
            if (firstAuthored) { Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")); }
            else { using var zip = ZipFile.OpenRead(path); Assert.Empty(TextDocumentConversionTests.Read(zip, "word/footnotes.xml").Descendants(V + "rect")); }
        });
    }

    [Fact]
    public async Task FootnotePolicyDoesNotChangeEndnoteStoriesOrOtherNoteContent()
    {
        var notes = await FeatureFixtureSource.CreateAsync("notes.odt.xml"); using var input = Copy(notes.Input);
        using (var source = new ZipArchive(new MemoryStream(fixture.Input, false), ZipArchiveMode.Read))
        {
            var separator = new XElement(TextDocumentConversionTests.Read(source, "styles.xml").Descendants(S + "footnote-sep").Single());
            Change(input, "styles.xml", xml => xml.Descendants(XName.Get("styles", "urn:oasis:names:tc:opendocument:xmlns:office:1.0")).Single()
                .Add(new XElement(S + "default-page-layout", new XElement(S + "page-layout-properties", separator))));
        }
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, path =>
        {
            Assert.Empty(ContentExpectations.CheckNative(path, Path.Combine(AppContext.BaseDirectory, "fixtures/expectations.json"), "notes"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry"));
            using var before = new ZipArchive(new MemoryStream(notes.Output, false), ZipArchiveMode.Read); using var after = ZipFile.OpenRead(path);
            Assert.Equal(TextDocumentConversionTests.Read(before, "word/endnotes.xml").ToString(), TextDocumentConversionTests.Read(after, "word/endnotes.xml").ToString());
        });
    }

    [Fact]
    public async Task ASeparatorCannotInheritTheBodyTextVisibilityPositionOrBackground()
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
            var defaults = xml.Descendants(S + "default-style").Single();
            defaults.Element(S + "paragraph-properties")?.SetAttributeValue(fo + "background-color", "#FF0000");
            var text = defaults.Element(S + "text-properties") ?? throw new InvalidDataException();
            text.SetAttributeValue(T + "display", "none"); text.SetAttributeValue(S + "text-position", "super");
        });
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")));
    }

    [Fact]
    public async Task DuplicateSeparatorDeclarationsAreInvalidWhileIncompleteDeclarationsNeedLossPermission()
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml => xml.Descendants(S + "footnote-sep").Single().AddAfterSelf(new XElement(xml.Descendants(S + "footnote-sep").Single())));
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        }
        using var incomplete = Copy(fixture.Input); Change(incomplete, "styles.xml", xml => xml.Descendants(S + "footnote-sep").Single().Attribute(S + "color")?.Remove());
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(incomplete))).Failure);
    }

    [Fact]
    public async Task OutstandingSeparatorWritesKeepTheirOwnersUntilCancelledIoCompletes()
    {
        using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/footnotes.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0);
            cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current);
        }
        finally
        {
            output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        input.Position = 0; using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public Task AdmissionCancellationAndBudgetReplayIncludeRetainedSeparatorPolicies()
        => ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);

    private static Task Inspect(byte[] output, Action<string> inspect) => DocumentOutputAssertions.Inspect(output, inspect);
    private static MemoryStream Copy(byte[] bytes) { var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0; return stream; }
    private static void Change(MemoryStream stream, string part, Action<XDocument> change)
    {
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, part); change(xml); zip.GetEntry(part)?.Delete(); using var target = zip.CreateEntry(part).Open(); xml.Save(target);
        }
        stream.Position = 0;
    }
}
