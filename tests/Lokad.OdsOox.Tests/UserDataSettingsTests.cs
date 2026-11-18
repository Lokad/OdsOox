using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class UserDataSettingsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnabledUserDataUsesTheNativeDefaultAndPreservesExistingAuthorRoles(bool writer)
    {
        using var omitted = Source(writer, "");
        using var enabled = Source(writer, Item("boolean", " 1 "));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await Convert(omitted, writer, UnsupportedContentHandling.Strict, sink);
        var actual = await Convert(enabled, writer, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(expected, actual);
        Assert.Empty(sink.Diagnostics);

        using var zip = new ZipArchive(new MemoryStream(actual));
        var core = SpreadsheetConversionTests.ReadXml(zip, "docProps/core.xml");
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        Assert.Equal("Original author", core.Root?.Element(dc + "creator")?.Value);
        Assert.Equal("Previous editor", core.Root?.Element(TextDocumentMetadataTests.Core + "lastModifiedBy")?.Value);
        if (writer) { Assert.Null(zip.GetEntry("word/settings.xml")); }
        else
        {
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.DoesNotContain(workbook.Descendants().Attributes(), attribute => attribute.Name == "filterPrivacy");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisabledUserDataRequiresLossPermissionAndKeepsTheAuthoredMetadata(bool writer)
    {
        using var input = Source(writer, Item("boolean", "0"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, writer, UnsupportedContentHandling.Strict, new()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("ApplyUserData=false", error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        using var baseline = Source(writer, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await Convert(baseline, writer, UnsupportedContentHandling.Strict, new());
        Assert.Equal(expected, await Convert(input, writer, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData(false, "string", "true", false)]
    [InlineData(true, "string", "true", false)]
    [InlineData(false, "boolean", "yes", false)]
    [InlineData(true, "boolean", "yes", false)]
    [InlineData(false, "boolean", "<c:config-item/>", false)]
    [InlineData(true, "boolean", "<c:config-item/>", false)]
    [InlineData(false, "boolean", "true", true)]
    [InlineData(true, "boolean", "true", true)]
    public async Task UserDataRequiresOneTypedBooleanUnderEitherPolicy(bool writer, string type, string value, bool duplicate)
    {
        var item = Item(type, value);
        using var input = Source(writer, duplicate ? item + item : item);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, writer, policy, new()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("settings.xml", error.Diagnostic.Part);
        }
    }

    private static string Item(string type, string value) =>
        "<c:config-item c:name=\"ApplyUserData\" c:type=\"" + type + "\">" + value + "</c:config-item>";

    private static MemoryStream Source(bool writer, string properties)
    {
        const string authors = "<meta:initial-creator>Original author</meta:initial-creator><dc:creator>Previous editor</dc:creator>";
        var input = writer
            ? MetadataTestPackages.WithMetadata(TextDocumentConversionTests.Package("<text:p>Keep</text:p>", "", ""), authors)
            : SpreadsheetMetadataTests.Source(authors);
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\">" + properties + "</c:config-item-set>");
        return input;
    }

    private static async Task<byte[]> Convert(MemoryStream input, bool writer, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        if (writer) { return await DocumentSettingsTests.Convert(input, policy, sink); }
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        try
        {
            await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            return output.ToArray();
        }
        finally
        {
            Assert.Equal(0, budget.Current);
            Assert.True(input.CanRead && output.CanWrite);
        }
    }
}
