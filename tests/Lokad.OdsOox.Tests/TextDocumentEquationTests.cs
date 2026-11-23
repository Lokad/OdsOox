using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentEquationTests
{
    private static readonly XNamespace Math = "http://schemas.openxmlformats.org/officeDocument/2006/math";
    private const string Presentation = "http://www.w3.org/1998/Math/MathML";
    private const string Expression = """
        <mfrac>
          <msqrt><msup><mi>x</mi><mn>2</mn></msup><mo>+</mo><mi>y</mi></msqrt>
          <mroot><msubsup><mi mathvariant="bold-italic">β</mi><mi>sin</mi><mn>3</mn></msubsup><mn>5</mn></mroot>
        </mfrac>
        <mtext>  where   true  </mtext>
        """;
    private const string LinkedObject = """
        <draw:object xlink:href="./Local%20Equation" xlink:type="simple" xlink:show="embed" xlink:actuate="onLoad"/>
        """;

    [Fact]
    public async Task NativeMathKeepsOrderedArgumentsAndSurroundingTextForBothSourceRepresentations()
    {
        var formula = Formula(Expression);
        using var inline = Package(Paragraph("<draw:object>" + formula + "</draw:object>", "as-char"), "", "");
        using var linked = Linked(Paragraph(LinkedObject, "as-char"), formula, "text/xml");
        var bytes = await ConvertBytes(inline);
        Assert.Equal(bytes, await ConvertBytes(linked));
        var paragraph = ReadParagraph(bytes);
        Assert.Equal([W + "r", Math + "oMath", W + "r"], paragraph.Elements().Where(node => node.Name != W + "pPr").Select(node => node.Name));
        Assert.Equal(["Left ", " Right"], paragraph.Elements(W + "r").Select(Text));
        var equation = Assert.Single(paragraph.Elements(Math + "oMath"));
        var fraction = Assert.Single(equation.Elements(Math + "f"));
        var square = Assert.Single(fraction.Element(Math + "num")!.Elements(Math + "rad"));
        Assert.Equal("1", (string?)square.Descendants(Math + "degHide").Single().Attribute(Math + "val"));
        Assert.Empty(square.Element(Math + "deg")!.Elements());
        var radicand = square.Element(Math + "e")!;
        var power = Assert.Single(radicand.Elements(Math + "sSup"));
        Assert.Equal("x", power.Element(Math + "e")?.Value);
        Assert.Equal("2", power.Element(Math + "sup")?.Value);
        Assert.Equal(["+", "y"], radicand.Elements(Math + "r").Select(node => node.Value));
        var indexed = Assert.Single(fraction.Element(Math + "den")!.Elements(Math + "rad"));
        Assert.Equal("5", indexed.Element(Math + "deg")?.Value);
        var scripts = Assert.Single(indexed.Element(Math + "e")!.Elements(Math + "sSubSup"));
        Assert.Equal(["β", "sin", "3"], scripts.Elements().Select(node => node.Value));
        Assert.Equal(["bi", "p", "p"], scripts.Descendants(Math + "sty").Select(node => (string?)node.Attribute(Math + "val")));
        var literal = Assert.Single(equation.Elements(Math + "r"));
        Assert.Equal("where true", literal.Value);
        Assert.Single(literal.Descendants(Math + "nor"));

        var path = Path.Combine(Path.GetTempPath(), "OdsOox-equation-" + Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            Assert.Empty(TargetValidation.Validate(path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("body", "true", "word/document.xml")]
    [InlineData("linked", "false", "word/document.xml")]
    [InlineData("header", "true", "word/header1.xml")]
    [InlineData("footnote", "false", "word/footnotes.xml")]
    public async Task ExplicitMathAlignmentRequiresLossPermissionAcrossEquationRepresentationsAndStories(string story, string value, string part)
    {
        var formula = Formula("<mi>x</mi>");
        var inline = Paragraph("<draw:object>" + formula + "</draw:object>", "as-char");
        using var baseline = Source();
        using var input = Source();
        DocumentSettingsTests.AddSettings(baseline, Group(""));
        DocumentSettingsTests.AddSettings(input, Group($"""<c:config-item c:name="MathBaselineAlignment" c:type="boolean">{value}</c:config-item>"""));
        var expected = await ConvertBytes(baseline);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("MathBaselineAlignment", error.Diagnostic.Message);

        input.Position = 0;
        var sink = new DiagnosticSink();
        var lossy = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(expected, lossy);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var zip = new ZipArchive(new MemoryStream(lossy));
        var equation = Assert.Single(Read(zip, part).Descendants(Math + "oMath"));
        Assert.Equal("x", equation.Value);

        MemoryStream Source() => story switch
        {
            "linked" => Linked(Paragraph(LinkedObject, "as-char"), formula, "text/xml"),
            "header" => Package("""<text:p text:style-name="A">Body</text:p>""", TextDocumentHeaderFooterTests.BodyStyles,
                TextDocumentHeaderFooterTests.Styles("<style:header>" + inline + "</style:header>", "", "")),
            "footnote" => Package("<text:p>Note<text:note text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body>"
                + inline + "</text:note-body></text:note></text:p>", "", ""),
            _ => Package(inline, "", "")
        };
        static string Group(string items) => """<c:config-item-set c:name="app:configuration-settings">""" + items + "</c:config-item-set>";
    }

    [Theory]
    [InlineData(true, "frame placement", true)]
    [InlineData(false, "MathML structure", false)]
    public async Task LayoutAndExpressionLossHaveDistinctDiagnoses(bool placement, string message, bool keepsEquation)
    {
        var formula = Formula(placement ? "<mi>x</mi>" : "<mphantom><mi>x</mi></mphantom>");
        using var source = Linked(Paragraph(LinkedObject, placement ? "paragraph" : "as-char"), formula, "text/xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var failed = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, failed, budget, new DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(message, error.Diagnostic.Message);
        Assert.Equal(placement ? "content.xml" : "Local Equation/content.xml", error.Diagnostic.Part);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        using var output = new MemoryStream();
        var diagnostics = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var target = ReadParagraph(output.ToArray());
        Assert.Equal(keepsEquation, target.Elements(Math + "oMath").Any());
        Assert.Equal(keepsEquation ? "Left  Right" : "Left Right", Text(target));
        Assert.Contains(diagnostics.Diagnostics, diagnostic => diagnostic.Message.Contains(message, StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("application/octet-stream", "must be declared as XML")]
    [InlineData("text/xml", "wrong number of expressions")]
    public async Task MalformedFormulaFailsEvenWithLossPermission(string media, string message)
    {
        using var source = Linked(Paragraph(LinkedObject, "as-char"), Formula("<mfrac><mn>1</mn></mfrac>"), media);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.AllowLossy), budget, new DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains(message, error.Diagnostic.Message);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("sqrt { x^2 + y^2 }", true)]
    [InlineData("z + 91", false)]
    [InlineData("sqrt { x^2 + y^2 } + 1", false)]
    public async Task StarMathAnnotationMustAgreeWithPresentationBeforeRetainingEditableMath(string notation, bool agrees)
    {
        const string shape = "<msqrt><mrow><msup><mi>x</mi><mn>2</mn></msup><mo>+</mo><msup><mi>y</mi><mn>2</mn></msup></mrow></msqrt>";
        var formula = Formula($"""<semantics>{shape}<annotation encoding="StarMath 5.0">{notation}</annotation></semantics>""");
        using var source = Linked(Paragraph(LinkedObject, "as-char"), formula, "text/xml");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new DiagnosticSink();
        var policy = agrees ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
        await TextDocumentConverter.ConvertAsync(source, output, new(policy), budget, sink, CancellationToken.None);
        var target = ReadParagraph(output.ToArray());
        if (agrees)
        {
            Assert.Equal("x2+y2", Assert.Single(target.Elements(Math + "oMath")).Value);
            Assert.Empty(sink.Diagnostics);
        }
        else
        {
            Assert.Empty(target.Elements(Math + "oMath"));
            Assert.Contains("StarMath authoring expression", Assert.Single(sink.Diagnostics).Message);
            Assert.Equal("Left Right", Text(target));
        }
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task EquationAdmissionRefusalRefundsTheSharedAllowance()
    {
        using var source = Linked(Paragraph(LinkedObject, "as-char"), Formula("<mtext>" + new string('x', 16384) + "</mtext>"), "text/xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var first = new MemoryStream();
        await Convert(source, first, budget, new DiagnosticSink(), CancellationToken.None);
        var admissions = budget.Admissions;
        Assert.Equal(0, budget.Current);
        var nestedRefusals = 0;
        for (var ordinal = 1; ordinal <= admissions; ordinal++)
        {
            source.Position = 0;
            using var output = new MemoryStream();
            var diagnostics = new DiagnosticSink();
            budget.RefuseAt = budget.Admissions + ordinal;
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, output, budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
            if (error.Diagnostic.Part == "Local Equation/content.xml") { nestedRefusals++; }
            Assert.Equal(0, budget.Current);
        }
        Assert.True(nestedRefusals > 1);

        budget.RefuseAt = int.MaxValue;
        source.Position = 0;
        using var recovered = new MemoryStream();
        await Convert(source, recovered, budget, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(first.ToArray(), recovered.ToArray());
        Assert.Equal(0, budget.Current);
    }

    private static string Paragraph(string frame, string anchor)
        => $"""<text:p>Left <draw:frame text:anchor-type="{anchor}">{frame}</draw:frame> Right</text:p>""";

    private static string Formula(string expression) => $"""<math xmlns="{Presentation}">{expression}</math>""";

    private static XElement ReadParagraph(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        return Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
    }

    private static MemoryStream Linked(string body, string formula, string media)
    {
        var source = Package(body, "", "");
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var manifest = Read(zip, "META-INF/manifest.xml").Root!;
            var ns = manifest.Name.Namespace;
            manifest.Add(new XElement(ns + "file-entry", new XAttribute(ns + "full-path", "Local Equation/"),
                new XAttribute(ns + "media-type", "application/vnd.oasis.opendocument.formula")));
            manifest.Add(new XElement(ns + "file-entry", new XAttribute(ns + "full-path", "Local Equation/content.xml"),
                new XAttribute(ns + "media-type", media)));
            using (var stream = zip.GetEntry("META-INF/manifest.xml")!.Open())
            {
                stream.SetLength(0);
                manifest.Save(stream);
            }
            using var part = zip.CreateEntry("Local Equation/content.xml").Open();
            part.Write(Encoding.UTF8.GetBytes(formula));
        }
        source.Position = 0;
        return source;
    }
}
