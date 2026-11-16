using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class XmlDiagnosticTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static readonly XNamespace First = "urn:test:first";
    private static readonly XNamespace Second = "urn:test:second";

    [Theory]
    [InlineData(true, "style")] [InlineData(false, "style")]
    [InlineData(true, "text-properties")] [InlineData(false, "text-properties")]
    [InlineData(true, "paragraph-properties")] [InlineData(false, "paragraph-properties")]
    public async Task AttributesIdentifyTheirExpandedNamesAndOwnerWithoutChangingMappedProperties(bool document, string owner)
    {
        var plain = Definition(document);
        var definition = new XElement(plain);
        definition.Add(new XAttribute(XNamespace.Xmlns + "first", First), new XAttribute(XNamespace.Xmlns + "second", Second));
        var node = owner == "style" ? definition : definition.Element(Style + owner) ?? throw new InvalidDataException();
        var known = node.Attributes().ToArray();
        node.ReplaceAttributes(new XAttribute(First + "lost", "private-value-one"), known, new XAttribute(Second + "lost", "private-value-two"));
        using var source = Source(document, definition); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(2, sink.Diagnostics.Count);
        foreach (var (diagnostic, ns) in sink.Diagnostics.Zip(new[] { First, Second }))
        {
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code);
            Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal("content.xml", diagnostic.Part);
            Assert.Contains("Source attribute {" + ns + "}lost on element {" + Style + "}" + owner + ".", diagnostic.Message);
            Assert.DoesNotContain("private-value", diagnostic.Message);
        }
        source.Position = 0; var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, source, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Same(error.Diagnostic, Assert.Single(strictSink.Diagnostics));
        Assert.Equal(sink.Diagnostics[0].Message, error.Diagnostic.Message);
        using var baseline = Source(document, plain);
        Assert.Equal(await Convert(document, baseline, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), output);

        definition.SetAttributeValue(XNamespace.Xmlns + "first", null); definition.SetAttributeValue(XNamespace.Xmlns + "second", null);
        definition.Add(new XAttribute(XNamespace.Xmlns + "aliasA", First), new XAttribute(XNamespace.Xmlns + "aliasB", Second));
        using var alias = Source(document, definition); var aliasSink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(output, await Convert(document, alias, UnsupportedContentHandling.AllowLossy, aliasSink));
        Assert.Equal(sink.Diagnostics.Select(d => d.Message), aliasSink.Diagnostics.Select(d => d.Message));
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task OmittedGroupsIdentifyTheLiveElementAndContinueWithTheFollowingStyleContent(bool document)
    {
        var definition = Definition(document); var plain = new XElement(definition);
        definition.AddFirst(new XElement(First + "ignored", new XElement(Second + "nested", "private-subtree")));
        definition.Add(new XElement(Second + "ignored"));
        using var source = Source(document, definition); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.Contains("Source element {urn:test:first}ignored.", sink.Diagnostics[0].Message);
        Assert.Contains("Source element {urn:test:second}ignored.", sink.Diagnostics[1].Message);
        Assert.All(sink.Diagnostics, d => Assert.DoesNotContain("private-subtree", d.Message));
        using var baseline = Source(document, plain);
        Assert.Equal(await Convert(document, baseline, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), output);
    }

    [Theory]
    [InlineData(true, false)] [InlineData(false, false)]
    [InlineData(true, true)] [InlineData(false, true)]
    public async Task SourceNamesAreBoundedSingleLineUnicodeAndNeverIncludeAttributeValues(bool document, bool whitespace)
    {
        var ns = whitespace ? "urn:test:\\r\r\n\towner" : "urn:" + new string('a', 123) + "🧮" + new string('b', 1000);
        var name = new string('x', 1000); var definition = Definition(document);
        definition.Add(new XAttribute(XName.Get(name, ns), new string('v', 65536)));
        using var source = Source(document, definition); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink);
        var message = Assert.Single(sink.Diagnostics).Message;
        Assert.InRange(message.Length, 1, 512);
        Assert.DoesNotContain('\r', message); Assert.DoesNotContain('\n', message); Assert.DoesNotContain('\t', message);
        Assert.DoesNotContain(new string('v', 32), message); Assert.Contains("…", message);
        if (whitespace) { Assert.Contains("{urn:test:\\\\r\\r\\n\\towner}", message); }
        else { Assert.Contains("{urn:" + new string('a', 123) + "…}", message); }
        new UTF8Encoding(false, true).GetBytes(message);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task DiagnosticSinkFailuresRetainBorrowedOwnershipAndRefundMemory(bool document)
    {
        var definition = Definition(document); definition.Add(new XAttribute(First + "lost", "value"));
        using var source = Source(document, definition);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Convert(document, source, UnsupportedContentHandling.AllowLossy, new ThrowingSink()));
        Assert.Equal("sink failure", error.Message);
    }

    private static XElement Definition(bool document) => new(Style + "style", new XAttribute(Style + "name", "P"),
        new XAttribute(Style + "family", document ? "paragraph" : "table-cell"),
        new XElement(Style + "text-properties", new XAttribute(Fo + "font-weight", "bold")),
        new XElement(Style + "paragraph-properties", new XAttribute(Fo + "text-align", "center")));

    private static MemoryStream Source(bool document, XElement definition)
    {
        using var original = document ? TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep 世界</text:p>", "", "")
            : SpreadsheetConversionTests.Package("<table:table table:name=\"S\"><table:table-row><table:table-cell table:style-name=\"P\" office:value-type=\"string\"><text:p>keep 世界</text:p></table:table-cell></table:table-row></table:table>");
        var source = new MemoryStream(); original.CopyTo(source); source.Position = 0;
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "content.xml"); var root = xml.Root ?? throw new InvalidDataException();
            var styles = root.Element(Office + "automatic-styles");
            if (styles is null) { styles = new XElement(Office + "automatic-styles"); root.AddFirst(styles); }
            styles.Add(new XElement(definition)); zip.GetEntry("content.xml")?.Delete();
            using var output = zip.CreateEntry("content.xml").Open(); xml.Save(output);
        }
        source.Position = 0; return source;
    }

    private static async Task<byte[]> Convert(bool document, MemoryStream source, UnsupportedContentHandling policy, IConversionDiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            if (document) { await TextDocumentConverter.ConvertAsync(source, output, new(policy), budget, sink, CancellationToken.None); }
            else { await SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, sink, CancellationToken.None); }
            return output.ToArray();
        }
        finally { Assert.Equal(0, budget.Current); Assert.True(source.CanRead && output.CanWrite); }
    }

    private sealed class ThrowingSink : IConversionDiagnosticSink
    {
        public void Report(ConversionDiagnostic diagnostic) => throw new InvalidOperationException("sink failure");
    }
}
