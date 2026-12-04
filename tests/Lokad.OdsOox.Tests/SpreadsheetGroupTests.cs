using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetGroupFixture() : SemanticFeatureFixture("drawing-groups.ods.xml",
    "features/drawing-groups-expectations.json", ["content", "groups"]);

public sealed class SpreadsheetGroupTests(SpreadsheetGroupFixture fixture) : IClassFixture<SpreadsheetGroupFixture>
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData("child-offset")]
    [InlineData("member-order")]
    [InlineData("repeated-id")]
    public Task NativeGroupIntentDetectsDrawingChangesIndependentlyOfCells(string change)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/drawings/drawing1.xml";
                var drawing = SpreadsheetConversionTests.ReadXml(zip, part);
                var absolute = Assert.Single(drawing.Descendants(Xdr + "absoluteAnchor"));
                var nested = Assert.Single(absolute.Element(Xdr + "grpSp")!.Elements(Xdr + "grpSp"));
                if (change == "child-offset")
                {
                    nested.Descendants(A + "chOff").Single().SetAttributeValue("x", "730000");
                }
                else if (change == "member-order")
                {
                    var shape = Assert.Single(nested.Elements(Xdr + "sp"));
                    shape.Remove();
                    nested.Add(shape);
                }
                else
                {
                    var repeats = drawing.Descendants(Xdr + "oneCellAnchor").Select(e => e.Descendants(Xdr + "cNvPr").Last()).ToArray();
                    repeats[1].SetAttributeValue("id", (string?)repeats[0].Attribute("id"));
                }
                zip.GetEntry(part)!.Delete();
                using var output = zip.CreateEntry(part).Open();
                drawing.Save(output);
            }
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "groups"));
        });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task LossyConversionKeepsGroupAndDirectMemberVisibilityIndependent(bool hideGroup, bool hideMember)
    {
        const string hidden = "drawooo:display=\"none\"";
        using var input = SpreadsheetShapeConversionTests.Source($"""
            <draw:g xmlns:drawooo="http://openoffice.org/2010/draw" draw:name="Parent" {(hideGroup ? hidden : "")}>
              <draw:rect draw:name="Member" {(hideMember ? hidden : "")} draw:style-name="G" svg:width="2cm" svg:height="1cm"><text:p>Member label</text:p></draw:rect>
              <draw:rect draw:name="Sibling" draw:style-name="G" svg:x="3cm" svg:width="2cm" svg:height="1cm"><text:p>Sibling label</text:p></draw:rect>
            </draw:g>
            """, "", false);
        using var output = new MemoryStream();
        using var memory = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), memory, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("}display on element", Assert.Single(strict.Diagnostics).Message, StringComparison.Ordinal);

        input.Position = 0;
        using var lossy = new MemoryStream();
        var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), memory, warnings, CancellationToken.None);
        Assert.Equal(hideGroup && hideMember ? 2 : 1, warnings.Diagnostics.Count);
        Assert.Equal(strict.Diagnostics[0].Message, warnings.Diagnostics[0].Message);
        await SpreadsheetFormulaTests.Validate(lossy);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var anchor = Assert.Single(drawing.Descendants(Xdr + "absoluteAnchor"));
        Assert.Equal(hideGroup ? "0" : null, (string?)anchor.Element(Xdr + "clientData")!.Attribute("fPrintsWithSheet"));
        Assert.Equal(new[] { ("Parent", hideGroup), ("Member", hideMember), ("Sibling", false) },
            anchor.Descendants(Xdr + "cNvPr").Select(e => ((string)e.Attribute("name")!, (string?)e.Attribute("hidden") == "1")));
        Assert.Equal(new[] { "Member label", "Sibling label" }, anchor.Descendants(A + "t").Select(e => e.Value));
    }

    [Fact]
    public async Task MissingMemberRequiresLossPermissionAndDisablesGroupResizing()
    {
        var source = await FeatureFixtureSource.ReadInputAsync("drawing-groups.ods.xml");
        using var input = new MemoryStream();
        input.Write(source);
        input.Position = 0;
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            const string part = "content.xml";
            XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
            var content = SpreadsheetConversionTests.ReadXml(zip, part);
            var group = content.Descendants(draw + "g").Single(e => (string?)e.Attribute(draw + "name") == "Resizing pair");
            group.Element(draw + "ellipse")!.ReplaceWith(new XElement(draw + "connector"));
            zip.GetEntry(part)!.Delete();
            using var replacement = zip.CreateEntry(part).Open();
            content.Save(replacement);
        }

        input.Position = 0;
        using var output = new MemoryStream();
        using var memory = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), memory, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("drawing group member", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(0, memory.Current);

        input.Position = 0;
        output.SetLength(0);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), memory, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("fixed extent instead of resizing", StringComparison.Ordinal));
        Assert.Equal(0, memory.Current);
        output.Position = 0;
        using var result = new ZipArchive(output, ZipArchiveMode.Read);
        var drawing = SpreadsheetConversionTests.ReadXml(result, "xl/drawings/drawing1.xml");
        var groupResult = drawing.Descendants(Xdr + "grpSp")
            .Single(e => (string?)e.Element(Xdr + "nvGrpSpPr")?.Element(Xdr + "cNvPr")?.Attribute("name") == "Resizing pair");
        Assert.Equal(Xdr + "oneCellAnchor", groupResult.Parent!.Name);
        Assert.Single(groupResult.Elements(Xdr + "sp"));
    }
}
