using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetTextBoxTests
{
    [Theory]
    [InlineData("")]
    [InlineData("TRUE")]
    [InlineData("yes")]
    [InlineData("2")]
    [InlineData("-1")]
    [InlineData("false extra")]
    public async Task MalformedGrowthFlagsFailEvenInUnusedStyles(string value)
    {
        foreach (var attribute in new[] { "auto-grow-height", "auto-grow-width" })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = SpreadsheetShapeConversionTests.Source(SpreadsheetShapeConversionTests.Rectangle("keep"),
                    Style("Unused", attribute + "=\"" + value + "\""), false);
                using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                    new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GrowthFlagsAreInactiveForPrimitiveShapes(bool height, bool width)
    {
        var shape = SpreadsheetShapeConversionTests.Rectangle("keep").Replace("style-name=\"G\"", "style-name=\"Policy\"", StringComparison.Ordinal);
        using var source = SpreadsheetShapeConversionTests.Source(shape, Style("Policy", "auto-grow-height=\"" + Flag(height) + "\" draw:auto-grow-width=\"" + Flag(width) + "\""), false);
        using var neutral = SpreadsheetShapeConversionTests.Source(shape, Style("Policy", "auto-grow-height=\"false\" draw:auto-grow-width=\"false\""), false);
        using var result = await SpreadsheetFormulaTests.Convert(source); using var baseline = await SpreadsheetFormulaTests.Convert(neutral);
        Assert.Equal(baseline.ToArray(), result.ToArray());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ActiveGrowthRequiresLossPermissionWhileKeepingEveryParagraph(bool height, bool width)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("<text:p>First</text:p><text:p>Second</text:p>", "", Style("Policy", "auto-grow-height=\"" + Flag(height) + "\" draw:auto-grow-width=\"" + Flag(width) + "\""));
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var operation = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
            else
            {
                await operation; Assert.Single(sink.Diagnostics); Assert.Contains("growth", sink.Diagnostics[0].Message, StringComparison.Ordinal);
                await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
                {
                    using var zip = ZipFile.OpenRead(path); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
                    Assert.Equal(new[] { "First", "Second" }, drawing.Descendants(SpreadsheetImageTests.A + "t").Select(t => t.Value));
                    Assert.Single(drawing.Descendants(SpreadsheetImageTests.A + "noAutofit"));
                });
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("wrap", "", "", true)]
    [InlineData("wrap", " fo:min-height=\"0in\"", "", true)]
    [InlineData("wrap", " fo:min-height=\"1cm\"", "", false)]
    [InlineData("wrap", " fo:max-height=\"2cm\"", "", false)]
    [InlineData("wrap", " draw:fit-to-size=\"true\"", "", false)]
    [InlineData("wrap", "", " fo:min-height=\"1cm\"", false)]
    [InlineData("no-wrap", "", "", false)]
    public async Task FixedWidthWrappingGrowthRequiresLossPermission(string wrap, string bounds, string boxAttributes, bool native)
    {
        const string Growth = "Automatic text-box height is retained at the fixed width, but the native box can shrink below the source's saved minimum height after editing.";
        const string Fixed = "Automatic text-box growth axes have no qualified native mapping; fixed frame geometry and all text are retained.";
        var style = Style("Policy", "auto-grow-height=\"true\" draw:auto-grow-width=\"false\" fo:wrap-option=\"" + wrap + "\"" + bounds);
        var frame = "<draw:frame draw:style-name=\"Policy\" svg:width=\"2cm\" svg:height=\"1cm\"><draw:text-box xmlns:probe=\"urn:odsoox:test\"" + boxAttributes
            + "><text:p>Editable text</text:p></draw:text-box></draw:frame>";
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetShapeConversionTests.Source(frame, style, false);
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var operation = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            {
                var exception = await Assert.ThrowsAsync<ConversionException>(() => operation);
                Assert.Equal(ConversionFailure.UnsupportedContent, exception.Failure);
                if (bounds.Length == 0 && boxAttributes.Length == 0) { Assert.Equal(native ? Growth : Fixed, Assert.Single(sink.Diagnostics).Message); }
            }
            else
            {
                await operation;
                Assert.Equal(native ? Growth : Fixed, Assert.Single(sink.Diagnostics, d => d.Message.StartsWith("Automatic text-box", StringComparison.Ordinal)).Message);
                Assert.Equal(bounds.Length == 0 && boxAttributes.Length == 0 ? 1 : 2, sink.Diagnostics.Count);
                await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
                {
                    using var zip = ZipFile.OpenRead(path); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
                    var a = SpreadsheetImageTests.A; var body = Assert.Single(drawing.Descendants(a + "bodyPr"));
                    Assert.Equal(wrap == "wrap" ? "square" : "none", (string?)body.Attribute("wrap"));
                    Assert.Equal(a + (native ? "spAutoFit" : "noAutofit"), Assert.Single(body.Elements()).Name);
                    Assert.Equal("Editable text", Assert.Single(drawing.Descendants(a + "t")).Value);
                });
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("0.0472in", "340")]
    [InlineData("-0.0236in", "-170")]
    [InlineData("normal", "0")]
    public async Task DirectShapeSpansKeepEditableLetterSpacing(string value, string native)
    {
        using var source = TrackingSource(value, "", "");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var a = SpreadsheetImageTests.A;
            var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            var runs = drawing.Descendants(a + "r").ToArray();
            Assert.Equal(new[] { "Before ", "tracked", " after" }, runs.Select(r => r.Element(a + "t")?.Value));
            Assert.Equal(new[] { null, native, null }, runs.Select(r => (string?)r.Element(a + "rPr")?.Attribute("spc")));
        });
    }

    [Theory]
    [InlineData("0.0472in", "", "<text:span text:style-name=\"Tracking\">cell</text:span>")]
    [InlineData("0.0472in", " style:parent-style-name=\"Untracked\"", "")]
    [InlineData("2px", "", "")]
    [InlineData("5000pt", "", "")]
    public async Task SharedInheritedAndUnrepresentableTrackingKeepTheirDiagnostic(string value, string parent, string cell)
    {
        using var source = TrackingSource(value, parent, cell);
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("}letter-spacing on element", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var a = SpreadsheetImageTests.A;
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Equal("Before tracked after", string.Concat(drawing.Descendants(a + "t").Select(t => t.Value)));
        Assert.Empty(drawing.Descendants(a + "rPr").Attributes("spc"));
    }

    private static MemoryStream TrackingSource(string value, string parent, string cell)
    {
        const string styles = "<office:styles><style:style style:name=\"G\" style:family=\"graphic\"><style:graphic-properties draw:fill=\"none\" draw:stroke=\"none\"/></style:style><style:style style:name=\"Untracked\" style:family=\"text\"/></office:styles>";
        const string ns = " xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        var automatic = $"<office:automatic-styles><style:style style:name=\"Tracking\" style:family=\"text\"{parent}><style:text-properties fo:letter-spacing=\"{value}\"/></style:style></office:automatic-styles>";
        var table = "<table:table" + ns + " table:name=\"Frames\"><table:shapes><draw:frame draw:style-name=\"G\" svg:width=\"2cm\" svg:height=\"1cm\"><draw:text-box><text:p>Before <text:span text:style-name=\"Tracking\">tracked</text:span> after</text:p></draw:text-box></draw:frame></table:shapes><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>Body " + cell + "</text:p></table:table-cell></table:table-row></table:table>";
        return SpreadsheetStyleTests.Package(styles.Replace("<office:styles>", "<office:styles" + ns + ">", StringComparison.Ordinal), automatic, table);
    }

    [Theory]
    [InlineData("0.0472in", "340")]
    [InlineData("-0.0236in", "-170")]
    [InlineData("normal", "0")]
    public async Task PlainShapeParagraphKeepsTrackingOnItsTextAndEditPosition(string value, string native)
    {
        using var source = ParagraphTrackingSource(value, "", "", "whole label", "");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var a = SpreadsheetImageTests.A;
            var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            var paragraph = drawing.Descendants(a + "p").First();
            Assert.Equal("whole label", paragraph.Element(a + "r")?.Element(a + "t")?.Value);
            Assert.Equal(native, (string?)paragraph.Element(a + "r")?.Element(a + "rPr")?.Attribute("spc"));
            Assert.Equal(native, (string?)paragraph.Element(a + "pPr")?.Element(a + "defRPr")?.Attribute("spc"));
            Assert.Equal(native, (string?)paragraph.Element(a + "endParaRPr")?.Attribute("spc"));
            Assert.Null(drawing.Descendants(a + "lstStyle").Single().Descendants(a + "defRPr").Single().Attribute("spc"));
            Assert.Empty(drawing.Descendants(a + "p").Last().Descendants().Attributes("spc"));
        });
    }

    [Theory]
    [InlineData("0.0472in", "", "", "whole label", "<text:p text:style-name=\"Tracking\">shared cell</text:p>")]
    [InlineData("0.0472in", "", " draw:text-style-name=\"Tracking\"", "whole label", "")]
    [InlineData("0.0472in", "", "", "whole label", "<office:annotation><text:p text:style-name=\"Tracking\">shared note</text:p></office:annotation>")]
    [InlineData("0.0472in", "", "", "whole <text:span>label</text:span>", "")]
    [InlineData("0.0472in", "", "", "", "")]
    [InlineData("0.0472in", " style:parent-style-name=\"Untracked\"", "", "whole label", "")]
    [InlineData("2px", "", "", "whole label", "")]
    public async Task UnqualifiedParagraphTrackingRemainsDiagnosed(string value, string parent, string frame, string label, string cell)
    {
        using var source = ParagraphTrackingSource(value, parent, frame, label, cell);
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("}letter-spacing on element", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream ParagraphTrackingSource(string value, string parent, string frame, string label, string cell)
    {
        const string ns = " xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        var styles = $"<office:styles{ns}><style:style style:name=\"G\" style:family=\"graphic\"><style:graphic-properties draw:fill=\"none\" draw:stroke=\"none\"/></style:style><style:style style:name=\"Untracked\" style:family=\"paragraph\"/></office:styles>";
        var automatic = $"<office:automatic-styles><style:style style:name=\"Tracking\" style:family=\"paragraph\"{parent}><style:text-properties fo:letter-spacing=\"{value}\"/></style:style></office:automatic-styles>";
        var table = $"<table:table{ns} table:name=\"Frames\"><table:shapes><draw:frame draw:style-name=\"G\"{frame} svg:width=\"2cm\" svg:height=\"1cm\"><draw:text-box><text:p text:style-name=\"Tracking\">{label}</text:p><text:p>Second paragraph</text:p></draw:text-box></draw:frame></table:shapes><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\">{cell}<text:p>Body</text:p></table:table-cell></table:table-row></table:table>";
        return SpreadsheetStyleTests.Package(styles, automatic, table);
    }

    [Theory]
    [InlineData("-0.4cm", "-144000")]
    [InlineData("0.3cm", "108000")]
    [InlineData("0in", null)]
    public async Task DirectHorizontalParagraphRetainsMarginAndFirstLineIndent(string indent, string? nativeIndent)
    {
        var properties = $"""fo:margin-left="0.8cm" fo:margin-right="0in" fo:text-indent="{indent}" """;
        using var source = ParagraphMarginSource(properties, "", "", "");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var a = SpreadsheetImageTests.A;
            var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            var body = drawing.Descendants(a + "bodyPr").Single();
            Assert.Equal("72000", (string?)body.Attribute("lIns"));
            var layouts = drawing.Descendants(a + "p").Select(x => x.Element(a + "pPr")).ToArray();
            Assert.Equal(new[] { "288000", null }, layouts.Select(x => (string?)x?.Attribute("marL")));
            Assert.Equal(new[] { nativeIndent, null }, layouts.Select(x => (string?)x?.Attribute("indent")));
            Assert.Empty(drawing.Descendants(a + "pPr").Attributes("marR"));
            Assert.Empty(drawing.Descendants(a + "defPPr").Attributes("marL"));
            Assert.Equal(new[] { "Styled label", "Unindented" }, drawing.Descendants(a + "t").Select(x => x.Value));
        });
    }

    [Theory]
    [InlineData("""fo:margin-left="0in" fo:text-indent="0.2cm" """, "", "", "", "}text-indent on element")]
    [InlineData("""fo:margin-left="0.8cm" fo:text-indent="-1cm" """, "", "", "", "}text-indent on element")]
    [InlineData("""fo:margin-right="0.4cm" """, "", "", "", "}margin-right on element")]
    [InlineData("""fo:margin-left="50%" """, "", "", "", "}margin-left on element")]
    [InlineData("""fo:margin-left="300cm" """, "", "", "", "}margin-left on element")]
    [InlineData("""fo:margin-left="0.8cm" """, """ style:parent-style-name="Parent" """, "", "", "}margin-left on element")]
    [InlineData("""fo:margin-left="0.8cm" """, "", """ draw:text-style-name="Label" """, "", "}margin-left on element")]
    [InlineData("""fo:margin-left="0.8cm" """, "", "", """<text:p text:style-name="Label">Shared cell</text:p>""", "}margin-left on element")]
    [InlineData("""fo:margin-left="0.8cm" """, "", "", """<office:annotation><text:p text:style-name="Label">Shared note</text:p></office:annotation>""", "}margin-left on element")]
    [InlineData("""fo:margin-left="0.8cm" style:writing-mode="rl-tb" """, "", "", "", "}margin-left on element")]
    public async Task UnqualifiedLabelMarginsKeepStrictRefusal(string properties, string parent, string frame, string cell, string diagnostic)
    {
        using var source = ParagraphMarginSource(properties, parent, frame, cell);
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream ParagraphMarginSource(string properties, string parent, string frameAttributes, string cell)
    {
        const string ns = """ xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" """;
        var styles = $"""<office:styles{ns}><style:style style:name="Box" style:family="graphic"><style:graphic-properties draw:fill="none" draw:stroke="none" fo:padding-left="0.2cm"/></style:style><style:style style:name="Parent" style:family="paragraph"/></office:styles>""";
        var automatic = $"""<office:automatic-styles><style:style style:name="Label" style:family="paragraph"{parent}><style:paragraph-properties {properties}/></style:style></office:automatic-styles>""";
        var table = $"<table:table{ns}" + $"""table:name="Frames"><table:shapes><draw:frame draw:style-name="Box"{frameAttributes} svg:width="7cm" svg:height="2cm"><draw:text-box><text:p text:style-name="Label"><text:span>Styled label</text:span></text:p><text:p>Unindented</text:p></draw:text-box></draw:frame></table:shapes><table:table-column/><table:table-row><table:table-cell office:value-type="string">{cell}<text:p>Body</text:p></table:table-cell></table:table-row></table:table>""";
        return SpreadsheetStyleTests.Package(styles, automatic, table);
    }

    [Theory]
    [InlineData("150%", "spcPct", "150000")]
    [InlineData("82%", "spcPct", "82000")]
    [InlineData("1%", "spcPct", "1000")]
    [InlineData("13200%", "spcPct", "13200000")]
    [InlineData("normal", "spcPct", "100000")]
    [InlineData("0.3335in", "spcPts", "2401")]
    [InlineData("0.0004in", "spcPts", "3")]
    [InlineData("12.9004in", "spcPts", "92883")]
    public async Task DirectHorizontalParagraphKeepsEditableLineSpacing(string value, string native, string number)
    {
        using var source = ParagraphMarginSource($"""fo:line-height="{value}" """, "", "", "");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var a = SpreadsheetImageTests.A;
            var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            var paragraphs = drawing.Descendants(a + "p").ToArray();
            Assert.Equal(2, paragraphs.Length);
            var spacing = Assert.Single(paragraphs[0].Descendants(a + "lnSpc").Elements());
            Assert.Equal(a + native, spacing.Name);
            Assert.Equal(number, (string?)spacing.Attribute("val"));
            Assert.Empty(paragraphs[1].Descendants(a + "lnSpc"));
            Assert.Empty(drawing.Descendants(a + "defPPr").Elements(a + "lnSpc"));
            Assert.Equal(new[] { "Styled label", "Unindented" }, drawing.Descendants(a + "t").Select(x => x.Value));
        });
    }

    [Theory]
    [InlineData("""fo:line-height="150.5%" """, "", "", "", "}line-height on element")]
    [InlineData("""fo:line-height="0%" """, "", "", "", "}line-height on element")]
    [InlineData("""fo:line-height="13201%" """, "", "", "", "}line-height on element")]
    [InlineData("""fo:line-height="1500pt" """, "", "", "", "}line-height on element")]
    [InlineData("""style:line-height-at-least="24pt" """, "", "", "", "}line-height-at-least on element")]
    [InlineData("""style:line-spacing="6pt" """, "", "", "", "}line-spacing on element")]
    [InlineData("""fo:line-height="150%" style:font-independent-line-spacing="true" """, "", "", "", "}line-height on element")]
    [InlineData("""fo:line-height="150%" style:writing-mode="tb-rl" """, "", "", "", "}line-height on element")]
    [InlineData("""fo:line-height="150%" """, """ style:parent-style-name="Parent" """, "", "", "}line-height on element")]
    [InlineData("""fo:line-height="150%" """, "", """ draw:text-style-name="Label" """, "", "}line-height on element")]
    [InlineData("""fo:line-height="150%" """, "", "", """<text:p text:style-name="Label">Shared cell</text:p>""", "}line-height on element")]
    [InlineData("""fo:line-height="150%" """, "", "", """<office:annotation><text:p text:style-name="Label">Shared note</text:p></office:annotation>""", "}line-height on element")]
    public async Task UnqualifiedLabelLineSpacingKeepsStrictRefusal(string properties, string parent, string frame, string cell, string diagnostic)
    {
        using var source = ParagraphMarginSource(properties, parent, frame, cell);
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("0.58cm", "0.42cm", "1644", "1191")]
    [InlineData("0.0004in", "1584pt", "3", "158400")]
    [InlineData("0in", "0mm", null, null)]
    public async Task DirectHorizontalParagraphKeepsIndependentVerticalSpacing(string top, string bottom, string? before, string? after)
    {
        using var source = ParagraphMarginSource(
            $"""fo:margin-top="{top}" fo:margin-bottom="{bottom}" fo:line-height="150%" """, "", "", "");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var a = SpreadsheetImageTests.A;
            var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            var paragraphs = drawing.Descendants(a + "p").ToArray();
            Assert.Equal(2, paragraphs.Length);
            var layout = paragraphs[0].Element(a + "pPr");
            Assert.Equal("150000", (string?)layout?.Element(a + "lnSpc")?.Element(a + "spcPct")?.Attribute("val"));
            Assert.Equal(before, (string?)layout?.Element(a + "spcBef")?.Element(a + "spcPts")?.Attribute("val"));
            Assert.Equal(after, (string?)layout?.Element(a + "spcAft")?.Element(a + "spcPts")?.Attribute("val"));
            Assert.Empty(paragraphs[1].Descendants(a + "spcBef"));
            Assert.Empty(paragraphs[1].Descendants(a + "spcAft"));
            Assert.Empty(drawing.Descendants(a + "defPPr").Elements(a + "spcBef"));
            Assert.Empty(drawing.Descendants(a + "defPPr").Elements(a + "spcAft"));
        });
    }

    [Theory]
    [InlineData("""fo:margin-top="20%" """, "", "", "", "}margin-top on element")]
    [InlineData("""fo:margin-bottom="-0.5cm" """, "", "", "", "}margin-bottom on element")]
    [InlineData("""fo:margin-bottom="1585pt" """, "", "", "", "}margin-bottom on element")]
    [InlineData("""fo:margin-top="0.5cm" fo:margin="1cm" """, "", "", "", "}margin-top on element")]
    [InlineData("""fo:margin-top="0.5cm" style:contextual-spacing="true" """, "", "", "", "}margin-top on element")]
    [InlineData("""fo:margin-bottom="0.5cm" style:writing-mode="tb-rl" """, "", "", "", "}margin-bottom on element")]
    [InlineData("""fo:margin-top="0.5cm" """, """ style:parent-style-name="Parent" """, "", "", "}margin-top on element")]
    [InlineData("""fo:margin-bottom="0.5cm" """, "", """ draw:text-style-name="Label" """, "", "}margin-bottom on element")]
    [InlineData("""fo:margin-top="0.5cm" """, "", "", """<text:p text:style-name="Label">Shared cell</text:p>""", "}margin-top on element")]
    [InlineData("""fo:margin-bottom="0.5cm" """, "", "", """<office:annotation><text:p text:style-name="Label">Shared note</text:p></office:annotation>""", "}margin-bottom on element")]
    public async Task UnqualifiedLabelParagraphGapsKeepStrictRefusal(string properties, string parent, string frame, string cell, string diagnostic)
    {
        using var source = ParagraphMarginSource(properties, parent, frame, cell);
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task BooleanAliasesAndXmlWhitespaceKeepFixedTextBoxBytes()
    {
        using var plain = Source("<text:p>keep</text:p>", "", Style("Policy", "auto-grow-height=\"false\" draw:auto-grow-width=\"false\""));
        using var aliases = Source("<text:p>keep</text:p>", "", Style("Policy", "auto-grow-height=\" &#x9;0&#xA; \" draw:auto-grow-width=\"0\""));
        using var a = await SpreadsheetFormulaTests.Convert(plain); using var b = await SpreadsheetFormulaTests.Convert(aliases); Assert.Equal(a.ToArray(), b.ToArray());
    }

    [Fact]
    public async Task EmptyTextBoxesRetainTheSelectedParagraphAlignmentForInsertion()
    {
        const string style = "<style:style style:name=\"Centered\" style:family=\"paragraph\"><style:paragraph-properties fo:text-align=\"center\"/></style:style>";
        using var input = SpreadsheetShapeConversionTests.Source("<draw:frame draw:style-name=\"G\" draw:text-style-name=\"Centered\" svg:width=\"2cm\" svg:height=\"1cm\"><draw:text-box/></draw:frame>", style, false);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var a = SpreadsheetImageTests.A; var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            Assert.Equal("ctr", (string?)drawing.Descendants(a + "defPPr").Single().Attribute("algn"));
            Assert.Empty(drawing.Descendants(a + "t"));
        });
    }

    [Theory]
    [InlineData("box-box")]
    [InlineData("box-image")]
    [InlineData("image-box")]
    public async Task FramesCannotSilentlySelectBetweenPrimaryPayloads(string order)
    {
        const string box = "<draw:text-box><text:p>Must survive</text:p></draw:text-box>";
        const string image = "<draw:image xlink:href=\"Pictures/image.png\"/>";
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var payload = order switch { "box-box" => box + box, "box-image" => box + image, _ => image + box };
            var table = "<table:table xmlns:draw=\"" + SpreadsheetImageTests.Draw + "\" table:name=\"Frames\"><table:shapes><draw:frame draw:style-name=\"G\" svg:width=\"2cm\" svg:height=\"1cm\">"
                + payload + "</draw:frame></table:shapes><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>";
            const string paint = "<style:style xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" style:name=\"G\" style:family=\"graphic\"><style:graphic-properties draw:fill=\"none\" draw:stroke=\"none\"/></style:style>";
            using var input = SpreadsheetImageTests.Source(table, paint, TextDocumentImageTests.Png, "image/png"); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("title")]
    [InlineData("desc")]
    public async Task DuplicateLateMetadataFailsUnderBothPolicies(string element)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("<text:p>keep</text:p>", "<svg:" + element + ">one</svg:" + element + "><svg:" + element + ">two</svg:" + element + ">", "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TextRemainsAdmittedThroughLateMetadataAndEveryCleanup(bool cancel)
    {
        using var input = Source("<text:p>" + new string('x', 40000) + "</text:p>", "<svg:desc>" + new string('d', 16000) + "</svg:desc>", "");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    private static string Flag(bool value) => value ? "true" : "false";
    private static string Style(string name, string attributes) => "<style:style style:name=\"" + name + "\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties draw:" + attributes + "/></style:style>";
    private static MemoryStream Source(string paragraphs, string metadata, string automatic) => SpreadsheetShapeConversionTests.Source(
        "<draw:frame draw:style-name=\"" + (automatic.Length == 0 ? "G" : "Policy") + "\" svg:width=\"2cm\" svg:height=\"1cm\"><draw:text-box>" + paragraphs + "</draw:text-box>" + metadata + "</draw:frame>", automatic, false);
}

public sealed class TextBoxFixture() : SemanticFeatureFixture("text-boxes.ods.xml", "features/text-boxes-expectations.json", ["content", "geometry"]);

public sealed class TextBoxIntentTests(TextBoxFixture fixture) : IClassFixture<TextBoxFixture>
{
    [Theory]
    [InlineData("kind")]
    [InlineData("fitting")]
    [InlineData("empty")]
    [InlineData("empty-font")]
    [InlineData("metadata")]
    [InlineData("paint")]
    [InlineData("shadow")]
    [InlineData("label")]
    [InlineData("anchor")]
    [InlineData("repeated")]
    [InlineData("orientation")]
    [InlineData("paragraph")]
    [InlineData("live-drawing")]
    public Task TextBoxMutationsFailIndependentlyOfCells(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var x = SpreadsheetImageTests.D; var a = SpreadsheetImageTests.A;
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            var name = mutation switch { "empty" or "empty-font" => "Empty", "metadata" => "After", "anchor" => "Cell endpoints", "repeated" => "Repeated box", "orientation" => "Vertical", _ => "Painted" };
            var shape = document.Descendants(x + "sp").Last(s => (string?)s.Descendants(x + "cNvPr").Single().Attribute("name") == name);
            switch (mutation)
            {
                case "kind": case "live-drawing": shape.Descendants(x + "cNvSpPr").Single().SetAttributeValue("txBox", "0"); break;
                case "fitting": shape.Descendants(a + "noAutofit").Single().Name = a + "spAutoFit"; break;
                case "empty": shape.Element(x + "txBody")?.Remove(); break;
                case "empty-font": foreach (var font in shape.Descendants(a + "latin")) { font.SetAttributeValue("typeface", "Arial"); } break;
                case "metadata": shape.Descendants(x + "cNvPr").Single().SetAttributeValue("title", "wrong"); break;
                case "paint": shape.Element(x + "spPr")?.Element(a + "solidFill")?.Element(a + "srgbClr")?.SetAttributeValue("val", "FFFFFF"); break;
                case "shadow": shape.Descendants(a + "outerShdw").Single().SetAttributeValue("dist", "0"); break;
                case "label": case "repeated": shape.Descendants(a + "t").First().Value = "wrong"; break;
                case "anchor": shape.Parent?.Element(x + "to")?.Element(x + "row")?.SetValue("99"); break;
                case "orientation": shape.Descendants(a + "bodyPr").Single().SetAttributeValue("vert", "horz"); break;
                case "paragraph": shape.Descendants(a + "pPr").First().SetAttributeValue("algn", "r"); break;
            }
            if (mutation == "live-drawing") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/live.xml", "drawing", document); }
            else { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "geometry"));
    });

    [Fact]
    public Task CellEditsLeaveTheEntireTextBoxIntentValid() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var document = SpreadsheetConversionTests.ReadXml(zip, part); var s = SpreadsheetPrintTests.S;
            document.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "A1").Descendants(s + "t").Single().Value = "changed";
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentLiveDrawingBindingsPreserveBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml";
            var document = SpreadsheetConversionTests.ReadXml(zip, part); var x = SpreadsheetImageTests.D; var a = SpreadsheetImageTests.A;
            var empty = document.Descendants(x + "sp").Single(s => (string?)s.Descendants(x + "cNvPr").Single().Attribute("name") == "Empty");
            var paragraph = empty.Descendants(a + "p").Single();
            var font = new XElement(paragraph.Element(a + "endParaRPr") ?? throw new InvalidDataException()) { Name = a + "defRPr" };
            paragraph.Element(a + "endParaRPr")?.Remove(); paragraph.AddFirst(new XElement(a + "pPr", font));
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/equivalent.xml", "drawing", document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
    });
}
