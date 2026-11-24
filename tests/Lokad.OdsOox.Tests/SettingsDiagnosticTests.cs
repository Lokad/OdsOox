using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SettingsDiagnosticTests
{
    private static readonly XNamespace C = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EverySkippedIdentityIsReportedInSourceOrderWithoutChangingMappedContent(bool document)
    {
        var known = document ? Item("LoadReadonly", "boolean", "true") : Item("AutoCalculate", "boolean", "false");
        var items = Item("UnknownA", "string", "private-value-one") + known + Item("UnknownB", "string", "private-value-two") + Item("UnknownA", "int", "7");
        using var source = Source(document, Group(items)); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, CancellationToken.None);
        Assert.Equal(3, sink.Diagnostics.Count);
        foreach (var (diagnostic, name) in sink.Diagnostics.Zip(new[] { "UnknownA", "UnknownB", "UnknownA" }))
        {
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code);
            Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal("settings.xml", diagnostic.Part); Assert.Null(diagnostic.Sheet); Assert.Null(diagnostic.Cell);
            Assert.Contains("Source element {" + C + "}config-item with config:name \"" + name + "\".", diagnostic.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("private-value", diagnostic.Message, StringComparison.Ordinal);
        }
        using var baseline = Source(document, Group(known));
        Assert.Equal(output, await Convert(document, baseline, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        source.Position = 0; var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, source, UnsupportedContentHandling.Strict, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Same(error.Diagnostic, Assert.Single(strictSink.Diagnostics));
        Assert.Equal(sink.Diagnostics[0].Message, error.Diagnostic.Message);
        var aliased = Group(items).Replace("<c:", "<alias:", StringComparison.Ordinal).Replace("</c:", "</alias:", StringComparison.Ordinal)
            .Replace(" c:", " alias:", StringComparison.Ordinal).Replace(" p1:", " alias:", StringComparison.Ordinal).Replace("xmlns:p1", "xmlns:alias", StringComparison.Ordinal);
        using var alias = Source(document, aliased);
        var aliasSink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(output, await Convert(document, alias, UnsupportedContentHandling.AllowLossy, aliasSink, CancellationToken.None));
        Assert.Equal(sink.Diagnostics, aliasSink.Diagnostics);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NamesEscapeControlsAndQuotesAndTruncateWithoutSplittingUnicode(bool document, bool truncate)
    {
        var name = truncate ? new string('x', 127) + char.ConvertFromUtf32(0x1F600) + "tail" : "quote\"\\\n\tend";
        using var source = Source(document, Group(Item(name, "string", "private-value")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        _ = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, CancellationToken.None);
        var message = Assert.Single(sink.Diagnostics).Message;
        Assert.True(message.Length < 1024); Assert.DoesNotContain("private-value", message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', message); Assert.DoesNotContain('\t', message);
        Assert.DoesNotContain(message, char.IsSurrogate);
        Assert.Contains(truncate ? new string('x', 127) + "…" : "quote\\\"\\\\\\n\\tend", message, StringComparison.Ordinal);
        Assert.DoesNotContain("tail", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "config-item-map-named")]
    [InlineData(false, "config-item-map-indexed")]
    [InlineData(true, "config-item-map-named")]
    [InlineData(true, "config-item-map-indexed")]
    public async Task AWholeSkippedRegistryIdentifiesItsOuterScope(bool document, string element)
    {
        var registry = "<c:" + element + " c:name=\"UnknownRegistry\"><c:config-item-map-entry>" + Item("NestedPrivateName", "string", "private-value") + "</c:config-item-map-entry></c:" + element + ">";
        using var source = Source(document, Group(registry)); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        _ = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, CancellationToken.None);
        var message = Assert.Single(sink.Diagnostics).Message;
        Assert.Contains("}" + element + " with config:name \"UnknownRegistry\"", message, StringComparison.Ordinal);
        Assert.DoesNotContain("NestedPrivateName", message, StringComparison.Ordinal); Assert.DoesNotContain("private-value", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownViewPropertiesIdentifyTheirOwnKeys(bool document)
    {
        var items = Item("UnknownViewFlag", "boolean", "true");
        var groups = document ? Group(items).Replace("configuration-settings", "view-settings", StringComparison.Ordinal)
            : "<c:config-item-set xmlns:v=\"http://openoffice.org/2004/office\" c:name=\"v:view-settings\"><c:config-item-map-indexed c:name=\"Views\"><c:config-item-map-entry>" + items + "</c:config-item-map-entry></c:config-item-map-indexed></c:config-item-set>";
        using var source = Source(document, groups); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        _ = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, CancellationToken.None);
        Assert.Contains("config:name \"UnknownViewFlag\"", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task MissingAndEmptyIdentitiesKeepTheirDistinctSourceMeaning(bool document, bool empty)
    {
        using var source = Source(document, Group("<c:config-item" + (empty ? " c:name=\"\"" : "") + " c:type=\"string\">private-value</c:config-item>"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        _ = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, CancellationToken.None);
        var message = Assert.Single(sink.Diagnostics).Message;
        Assert.Contains("Source element {" + C + "}config-item", message, StringComparison.Ordinal);
        Assert.Equal(empty, message.Contains("with config:name \"\"", StringComparison.Ordinal));
        Assert.DoesNotContain("private-value", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForeignElementCannotAcquireMeaningFromAConfigAttribute(bool document)
    {
        var name = document ? "LoadReadonly" : "AutoCalculate";
        using var source = Source(document, Group("<x:config-item xmlns:x=\"urn:foreign\" c:name=\"" + name + "\" c:type=\"boolean\">true</x:config-item>"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, CancellationToken.None);
        Assert.Contains("Source element {urn:foreign}config-item.", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var baseline = Source(document, Group(""));
        Assert.Equal(bytes, await Convert(document, baseline, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnknownAttributeIdentifiesTheMappedSettingThatOwnsIt(bool document)
    {
        var name = document ? "LoadReadonly" : "AutoCalculate";
        var item = XElement.Parse(Item(name, "boolean", "true")); item.Add(new XAttribute(XName.Get("lost", "urn:foreign"), "private-attribute-value"));
        using var source = Source(document, Group(item.ToString())); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, CancellationToken.None);
        var message = Assert.Single(sink.Diagnostics).Message;
        Assert.Contains("Source attribute {urn:foreign}lost on element {" + C + "}config-item with config:name \"" + name + "\".", message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-attribute-value", message, StringComparison.Ordinal);
        using var baseline = Source(document, Group(Item(name, "boolean", "true")));
        Assert.Equal(bytes, await Convert(document, baseline, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DiagnosticFailureAndCancellationStopFurtherReportingAndRefundStorage(bool document, bool cancel)
    {
        using var source = Source(document, Group(Item("First", "string", "private-one") + Item("Second", "string", "private-two")));
        using var cancellation = new CancellationTokenSource(); var sink = new StoppingSink(cancellation, cancel);
        if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, cancellation.Token)); }
        else { await Assert.ThrowsAsync<InvalidOperationException>(() => Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, cancellation.Token)); }
        Assert.Equal(1, sink.Count);
    }

    [Theory]
    [InlineData(false, "false", false)]
    [InlineData(true, " 0 ", false)]
    [InlineData(false, " 1 ", true)]
    [InlineData(true, "true", true)]
    public async Task SaveVersionOnCloseRetainsTheNativeDefaultAndDiagnosesTheActivePolicy(bool document, string value, bool active)
    {
        using var baseline = Source(document, Group(""));
        var expected = await Convert(document, baseline, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        using var source = Source(document, Group(Item("SaveVersionOnClose", "boolean", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!active)
        {
            Assert.Equal(expected, await Convert(document, source, UnsupportedContentHandling.Strict, sink, CancellationToken.None));
            Assert.Empty(sink.Diagnostics);
            return;
        }

        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, source, UnsupportedContentHandling.Strict, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
        Assert.Contains("SaveVersionOnClose=true", failure.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(expected, await Convert(document, source, UnsupportedContentHandling.AllowLossy, lossy, CancellationToken.None));
        Assert.Equal(failure.Diagnostic.Message, Assert.Single(lossy.Diagnostics).Message);
    }

    [Theory]
    [InlineData(false, "string", "false", false)]
    [InlineData(true, "string", "false", false)]
    [InlineData(false, "boolean", "disabled", false)]
    [InlineData(true, "boolean", "disabled", false)]
    [InlineData(false, "boolean", "false", true)]
    [InlineData(true, "boolean", "false", true)]
    public async Task SaveVersionOnCloseRequiresOneTypedBooleanUnderEitherPolicy(bool document, string type, string value, bool duplicate)
    {
        var item = Item("SaveVersionOnClose", type, value);
        using var source = Source(document, Group(duplicate ? item + item : item));
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            source.Position = 0;
            var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, source, policy, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
            Assert.Equal("settings.xml", failure.Diagnostic.Part);
        }
    }

    [Theory]
    [InlineData(" 0 ", false)]
    [InlineData("-1", false)]
    [InlineData("144", true)]
    public async Task CalcPreferredImageDpiAdmitsDisabledValuesAndDiagnosesAnEnabledPreference(string value, bool enabled)
    {
        using var baseline = Source(false, Group(""));
        using var source = Source(false, Group(Item("ImagePreferredDPI", "int", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await Convert(false, baseline, UnsupportedContentHandling.Strict, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        if (!enabled)
        {
            Assert.Equal(expected, await Convert(false, source, UnsupportedContentHandling.Strict, sink, CancellationToken.None));
            Assert.Empty(sink.Diagnostics);
            return;
        }

        var error = await Assert.ThrowsAsync<ConversionException>(
            () => Convert(false, source, UnsupportedContentHandling.Strict, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("ImagePreferredDPI", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        source.Position = 0;
        sink.Diagnostics.Clear();
        Assert.Equal(expected, await Convert(false, source, UnsupportedContentHandling.AllowLossy, sink, CancellationToken.None));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData("string", "0", false)]
    [InlineData("int", "2147483648", false)]
    [InlineData("int", "0", true)]
    public async Task CalcPreferredImageDpiRequiresOneSignedInteger(string type, string value, bool duplicate)
    {
        var item = Item("ImagePreferredDPI", type, value);
        using var source = Source(false, Group(duplicate ? item + item : item));
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            source.Position = 0;
            var failure = await Assert.ThrowsAsync<ConversionException>(
                () => Convert(false, source, policy, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
            Assert.Equal("settings.xml", failure.Diagnostic.Part);
        }
    }

    [Theory]
    [InlineData(false, "false")]
    [InlineData(false, "true")]
    [InlineData(true, " 0 ")]
    [InlineData(true, " 1 ")]
    public async Task TemplateUpdateFlagLeavesAnUnboundDocumentUnchanged(bool document, string value)
    {
        using var baseline = Source(document, Group(""));
        using var source = Source(document, Group(Item("UpdateFromTemplate", "boolean", value)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var actual = await Convert(document, source, UnsupportedContentHandling.Strict, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(await Convert(document, baseline, UnsupportedContentHandling.Strict, sink, CancellationToken.None), actual);
    }

    [Theory]
    [InlineData(false, "true")]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    [InlineData(true, "false")]
    public async Task TemplateAssociationRequiresLossPermissionRegardlessOfUpdateFlag(bool document, string value)
    {
        const string association = """<meta:template xmlns:xlink="http://www.w3.org/1999/xlink" xlink:type="simple" xlink:actuate="onRequest" xlink:href="source-template"/>""";
        var group = Group(Item("UpdateFromTemplate", "boolean", value));
        using var baseline = Source(document, group);
        using var source = MetadataTestPackages.WithMetadata(Source(document, group), association);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, source, UnsupportedContentHandling.Strict, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("meta.xml", failure.Diagnostic.Part);
        Assert.Contains("template association and its update policy", failure.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Same(failure.Diagnostic, Assert.Single(sink.Diagnostics));

        source.Position = 0;
        sink.Diagnostics.Clear();
        var actual = await Convert(document, source, UnsupportedContentHandling.AllowLossy, sink, CancellationToken.None);
        Assert.Equal(failure.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(await Convert(document, baseline, UnsupportedContentHandling.Strict, sink, CancellationToken.None), actual);
    }

    [Theory]
    [InlineData(false, "string", "true", false)]
    [InlineData(true, "string", "true", false)]
    [InlineData(false, "boolean", "yes", false)]
    [InlineData(true, "boolean", "yes", false)]
    [InlineData(false, "boolean", "true", true)]
    [InlineData(true, "boolean", "true", true)]
    public async Task TemplateUpdateRequiresOneTypedBooleanUnderEitherPolicy(bool document, string type, string value, bool duplicate)
    {
        var item = Item("UpdateFromTemplate", type, value);
        using var source = Source(document, Group(duplicate ? item + item : item));
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            source.Position = 0;
            var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, source, policy, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
            Assert.Equal("settings.xml", failure.Diagnostic.Part);
        }
    }

    private static string Item(string name, string type, string value) => new XElement(C + "config-item", new XAttribute(C + "name", name), new XAttribute(C + "type", type), value).ToString();
    private static string Group(string items) => "<c:config-item-set xmlns:alias=\"" + C + "\" xmlns:v=\"http://openoffice.org/2004/office\" c:name=\"v:configuration-settings\">" + items + "</c:config-item-set>";
    private static MemoryStream Source(bool document, string groups)
    {
        if (!document) { return SpreadsheetConfigurationTests.Source(groups, true); }
        var source = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", ""); DocumentSettingsTests.AddSettings(source, groups); return source;
    }
    private static async Task<byte[]> Convert(bool document, MemoryStream source, UnsupportedContentHandling policy, IConversionDiagnosticSink sink, CancellationToken cancellation)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            if (document) { await TextDocumentConverter.ConvertAsync(source, output, new(policy), budget, sink, cancellation); }
            else { await SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, sink, cancellation); }
            return output.ToArray();
        }
        finally { Assert.Equal(0, budget.Current); Assert.True(source.CanRead && output.CanWrite); }
    }
    private sealed class StoppingSink(CancellationTokenSource cancellation, bool cancel) : IConversionDiagnosticSink
    {
        public int Count { get; private set; }
        public void Report(ConversionDiagnostic diagnostic)
        {
            Count++;
            if (cancel) { cancellation.Cancel(); }
            else { throw new InvalidOperationException("diagnostic failure"); }
        }
    }
}
