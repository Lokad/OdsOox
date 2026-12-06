using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetNoteOutlineTests
{
    private const string Draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
    private const string Solid = "draw:stroke=\"solid\"";
    private const string Blue = "svg:stroke-color=\"#3465a4\"";
    private const string Black = "svg:stroke-color=\"#000000\"";
    private const string OutlineDiagnostic = "A nonblack solid annotation outline has no qualified Excel mapping; the native outline uses its default color.";

    [Theory]
    [InlineData(Solid, true, false)]
    [InlineData(Solid, false, true)]
    [InlineData("", true, true)]
    [InlineData("", false, false)]
    public async Task RetainedSolidNonblackOutlineRequiresLossPermissionWithoutChangingTheNote(string stroke, bool inherited, bool visible)
    {
        using var source = Source(stroke + " " + Blue + " svg:stroke-width=\"1pt\"", "", inherited, Note("Keep note", visible));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(OutlineDiagnostic, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);

        using var lossy = new MemoryStream();
        source.Position = 0;
        var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget, warnings, CancellationToken.None);
        var warning = Assert.Single(warnings.Diagnostics);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, warning.Code);
        Assert.Equal(OutlineDiagnostic, warning.Message);
        Assert.Equal("content.xml", warning.Part);
        Assert.Equal("Notes", warning.Sheet);
        Assert.Equal("A1", warning.Cell);
        Assert.Equal(0, budget.Current);
        using var neutral = Source(stroke + " " + Black, "", inherited, Note("Keep note", visible));
        using var blackOutput = await SpreadsheetFormulaTests.Convert(neutral);
        Assert.Equal(blackOutput.ToArray(), lossy.ToArray());
    }

    [Theory]
    [InlineData(Solid + " " + Black, "", true)]
    [InlineData(Solid, "", true)]
    [InlineData(Solid + " " + Blue, "draw:stroke=\"none\"", true)]
    [InlineData(Solid + " " + Blue, "", false)]
    public async Task BlackOmittedDisabledAndUnusedOutlinesKeepTheirExistingPolicy(string properties, string child, bool used)
    {
        using var input = Source(properties, child, true, used ? Note("Keep note", false) : "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(used, zip.GetEntry("xl/comments1.xml") is not null);
    }

    [Fact]
    public async Task InheritedDisabledOutlineAndExplicitSolidRestorePreserveNoteBindings()
    {
        using var source = SpreadsheetStyleTests.Package($"""
            <office:styles>
              <style:style {Draw} style:name="Parent" style:family="graphic">
                <style:graphic-properties draw:stroke="none" {SpreadsheetNoteShadowTests.Properties}/>
              </style:style>
              <style:style style:name="Disabled" style:family="graphic" style:parent-style-name="Parent"/>
              <style:style {Draw} style:name="Restored" style:family="graphic" style:parent-style-name="Parent">
                <style:graphic-properties {Solid} {Black}/>
              </style:style>
            </office:styles>
            """, "", $"""
            <table:table table:name="Notes"><table:table-column table:number-columns-repeated="2"/><table:table-row>
              <table:table-cell>{StyledNote("Disabled", "Inherited", true)}</table:table-cell>
              <table:table-cell>{StyledNote("Restored", "Restored", false)}</table:table-cell>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var (s, v, x) = (SpreadsheetCommentTests.S, SpreadsheetCommentTests.V, SpreadsheetCommentTests.X);
        Assert.Collection(SpreadsheetCommentTests.Notes(zip).Descendants(s + "comment"),
            comment => CheckBody(comment, "A1", "Inherited"),
            comment => CheckBody(comment, "B1", "Restored"));
        Assert.Collection(SpreadsheetCommentTests.Shapes(zip).Descendants(v + "shape"),
            shape => CheckShape(shape, "0", true, "f"),
            shape => CheckShape(shape, "1", false, null));

        static string StyledNote(string style, string body, bool visible)
            => SpreadsheetCommentTests.Note("<text:p>" + body + "</text:p>",
                $"{Draw} draw:style-name=\"{style}\" office:display=\"{(visible ? "true" : "false")}\"");

        void CheckBody(System.Xml.Linq.XElement comment, string address, string body)
        {
            Assert.Equal(address, (string?)comment.Attribute("ref"));
            Assert.Equal(body, Assert.Single(comment.Descendants(s + "t")).Value);
        }

        void CheckShape(System.Xml.Linq.XElement shape, string column, bool visible, string? stroked)
        {
            Assert.Equal(stroked, (string?)shape.Attribute("stroked"));
            var client = Assert.Single(shape.Elements(x + "ClientData"));
            Assert.Equal("Note", (string?)client.Attribute("ObjectType"));
            Assert.Equal("0", (string?)client.Element(x + "Row"));
            Assert.Equal(column, (string?)client.Element(x + "Column"));
            Assert.Equal(visible, client.Element(x + "Visible") is not null);
            var shadow = Assert.Single(shape.Elements(v + "shadow"));
            Assert.Equal("#204060", (string?)shadow.Attribute("color"));
            Assert.Equal("0.75", (string?)shadow.Attribute("opacity"));
            Assert.Equal("3pt,4pt", (string?)shadow.Attribute("offset"));
        }
    }

    [Theory]
    [InlineData("0%", null, false)]
    [InlineData("0", null, false)]
    [InlineData("55%", "0e0", false)]
    [InlineData("55%", null, true)]
    [InlineData("0%", "55%", true)]
    [InlineData("55%", "-00.0000000%", false)]
    [InlineData("0%", "0.00000000001%", true)]
    [InlineData("0%", "1e-500", true)]
    [InlineData("0%", "0.0.0%", true)]
    public async Task OnlyDefinitelyZeroEffectiveStrokeOpacitySuppressesTheOutlineDiagnostic(string parentOpacity, string? childOpacity, bool warnOutline)
    {
        using var input = Source(Solid + " " + Blue + " " + Opacity(parentOpacity),
            childOpacity is null ? "" : Opacity(childOpacity), true, Note("Keep note", true));
        using var strictOutput = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, strictOutput, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var first = Assert.Single(strict.Diagnostics);
        Assert.Contains("stroke-opacity", first.Message, StringComparison.Ordinal);
        Assert.Equal("styles.xml", first.Part);

        input.Position = 0;
        using var lossyOutput = new MemoryStream();
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, lossyOutput, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        var opacityCount = childOpacity is null ? 1 : 2;
        Assert.Equal(opacityCount + (warnOutline ? 1 : 0), lossy.Diagnostics.Count);
        Assert.Equal(first, lossy.Diagnostics[0] with { Severity = first.Severity });
        Assert.All(lossy.Diagnostics.Take(opacityCount), warning => Assert.Contains("stroke-opacity", warning.Message, StringComparison.Ordinal));
        if (warnOutline) { Assert.Equal(OutlineDiagnostic, lossy.Diagnostics[^1].Message); }
        Assert.Equal(0, budget.Current);

        static string Opacity(string value) => "svg:stroke-opacity=\"" + value + "\"";
    }

    [Theory]
    [InlineData("0.035cm", true, "", "12600")]
    [InlineData("0.14cm", false, "", "50400")]
    [InlineData("0.14cm", true, "draw:stroke=\"none\"", null)]
    [InlineData("0pt", true, "", null)]
    public async Task NoteOutlineWeightPreservesAnExplicitVisibleSolidWidth(string width, bool inherited, string child, string? weight)
    {
        using var input = Source(Solid + " " + Black + $" svg:stroke-width=\"{width}\"", child, inherited, Note("Keep note", true));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var (s, v, x) = (SpreadsheetCommentTests.S, SpreadsheetCommentTests.V, SpreadsheetCommentTests.X);
            var note = Assert.Single(SpreadsheetCommentTests.Notes(zip).Descendants(s + "comment"));
            Assert.Equal("A1", (string?)note.Attribute("ref"));
            Assert.Equal("Keep note", Assert.Single(note.Descendants(s + "t")).Value);
            var shape = Assert.Single(SpreadsheetCommentTests.Shapes(zip).Descendants(v + "shape"));
            Assert.Equal(child.Length == 0 ? null : "f", (string?)shape.Attribute("stroked"));
            Assert.Single(shape.Descendants(x + "Visible"));
            if (weight is null) { Assert.Empty(shape.Elements(v + "stroke")); }
            else { Assert.Equal(weight, (string?)Assert.Single(shape.Elements(v + "stroke")).Attribute("weight")); }
        });
    }

    [Theory]
    [InlineData("800%", "", "", true)]
    [InlineData("300%", "", "", false)]
    [InlineData("800%", "draw:stroke=\"solid\"", "", false)]
    [InlineData("800%", "draw:stroke=\"none\"", "", false)]
    [InlineData("800%", "svg:stroke-opacity=\"0%\"", "", false)]
    [InlineData("800%", "draw:stroke-dash=\"Outline\"", "", false)]
    [InlineData("800%", "", "draw:marker-end=\"Other\"", false)]
    public async Task ExistingNoteLongDashRequiresTheExactInheritedProfile(string length, string child, string parent, bool retained)
    {
        using var source = SpreadsheetStyleTests.Package($"""
            <office:styles {Draw}>
              <style:style style:name="Default" style:family="graphic"><style:graphic-properties {parent}/></style:style>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:graphic-properties draw:stroke="dash" draw:stroke-dash="Outline" {Black} svg:stroke-width="0.0236in"/>
              </style:style>
              <draw:stroke-dash draw:name="Outline" draw:style="rect" draw:dots1="1" draw:dots1-length="{length}" draw:distance="300%"/>
            </office:styles>
            """, $"""
            <office:automatic-styles {Draw}>
              <style:style style:name="Caption" style:family="graphic" style:parent-style-name="Note">
                <style:graphic-properties draw:marker-start="" draw:marker-start-width="0in" {child}/>
              </style:style>
            </office:automatic-styles>
            """, $"""
            <table:table table:name="Notes"><table:table-column/><table:table-row>
              <table:table-cell>{SpreadsheetCommentTests.Note("<text:p>Caption</text:p>", Draw + " draw:style-name=\"Caption\"")}</table:table-cell>
            </table:table-row></table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var partial = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, partial, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", Assert.Single(strict.Diagnostics).Part);

        source.Position = 0;
        using var output = new MemoryStream();
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(retained, lossy.Diagnostics.Any(item => item.Message.Contains("Edits to the named graphic style", StringComparison.Ordinal)));
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var v = SpreadsheetCommentTests.V;
        var shape = Assert.Single(SpreadsheetCommentTests.Shapes(zip).Descendants(v + "shape"));
        var stroke = shape.Element(v + "stroke");
        Assert.Equal(retained ? "longdash" : null, (string?)stroke?.Attribute("dashstyle"));
        if (retained) { Assert.Equal("21580", (string?)stroke?.Attribute("weight")); }
        Assert.Equal(child == "draw:stroke=\"none\"" ? "f" : null, (string?)shape.Attribute("stroked"));
    }

    [Fact]
    public async Task OutlineWarningFollowsExistingRetainedNoteWarningsAndSkipsDiscardedNotes()
    {
        var first = SpreadsheetCommentTests.Note("<dc:date>2026-01-01</dc:date><text:p>Keep note</text:p>", Draw + " draw:style-name=\"Note\"");
        using var input = Source(Solid + " " + Blue, "", true, first + Note("Discarded", false));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Collection(sink.Diagnostics,
            warning => Assert.Contains("Annotation dates", warning.Message, StringComparison.Ordinal),
            warning => Assert.Equal(OutlineDiagnostic, warning.Message),
            warning => Assert.Contains("Multiple annotations", warning.Message, StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("Keep note", Assert.Single(SpreadsheetCommentTests.Notes(zip).Descendants(SpreadsheetCommentTests.S + "t")).Value);
    }

    private static string Note(string text, bool visible)
        => SpreadsheetCommentTests.Note("<text:p>" + text + "</text:p>",
            Draw + " draw:style-name=\"Note\" office:display=\"" + (visible ? "true" : "false") + "\"");

    private static MemoryStream Source(string properties, string child, bool inherited, string body)
    {
        var style = inherited
            ? $"""
               <style:style {Draw} style:name="Parent" style:family="graphic"><style:graphic-properties {properties}/></style:style>
               <style:style {Draw} style:name="Note" style:family="graphic" style:parent-style-name="Parent"><style:graphic-properties {child}/></style:style>
               """
            : $"""<style:style {Draw} style:name="Note" style:family="graphic"><style:graphic-properties {properties}/></style:style>""";
        return SpreadsheetStyleTests.Package("<office:styles>" + style + "</office:styles>", "",
            "<table:table table:name=\"Notes\"><table:table-column/><table:table-row><table:table-cell>" + body + "</table:table-cell></table:table-row></table:table>");
    }
}
