using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class RevisionProtectionSettingsTests
{
    [Theory]
    [InlineData("", null)]
    [InlineData(" \t\n<![CDATA[ ]]>", "true")]
    [InlineData("", "false")]
    public async Task EmptyKeysKeepExistingRecordingAndHistory(string key, string? recording)
    {
        using var baseline = Source("", recording);
        using var input = Source(Key("base64Binary", key), recording);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expected = await DocumentSettingsTests.Convert(baseline, UnsupportedContentHandling.Strict, sink);
        var actual = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(expected, actual);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(actual));
        if (recording is null) { Assert.Null(zip.GetEntry("word/settings.xml")); }
    }

    [Theory]
    [InlineData("AQ==")]
    [InlineData("QU<![CDATA[JD]]>RA==")]
    public async Task NonemptyKeysRequireLossPermissionWithoutDisclosingKeyData(string key)
    {
        const string form = "<c:config-item c:name=\"ProtectForm\" c:type=\"boolean\">true</c:config-item>";
        using var baseline = Source(form, "true");
        using var input = Source(Key("base64Binary", key) + form, "true");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("RedlineProtectionKey", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(key, error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        sink.Diagnostics.Clear();
        var expected = await DocumentSettingsTests.Convert(baseline, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(expected, await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
    }

    [Theory]
    [InlineData(null, "Keep", "Keep")]
    [InlineData("false", "beforeinsertedafter", "beforeafter")]
    public async Task LossyConversionKeepsKeyEnabledRecordingWithOrWithoutHistory(string? recording, string accepted, string rejected)
    {
        using var input = Source(Key("base64Binary", "AQ=="), recording);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var target = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Contains("retains recording and omits the protection", warning.Message, StringComparison.Ordinal);
        await DocumentOutputAssertions.Inspect(target, path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.True(history.Tracking);
            Assert.Equal([accepted], history.AcceptedParagraphs);
            Assert.Equal([rejected], history.RejectedParagraphs);
            using var zip = ZipFile.OpenRead(path);
            var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
            Assert.Null(settings.Root?.Element(TextDocumentConversionTests.W + "documentProtection"));
        });
    }

    [Fact]
    public async Task ActiveProtectionDoesNotBypassValidationOfTheAuthoredTrackingFlag()
    {
        using var input = Source(Key("base64Binary", "AQ=="), "invalid");
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, new()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
    }

    [Theory]
    [InlineData("string", "", false)]
    [InlineData("base64Binary", "AA=", false)]
    [InlineData("base64Binary", "AA==<![CDATA[A]]>", false)]
    [InlineData("base64Binary", "A!A=", false)]
    [InlineData("base64Binary", "<c:config-item/>", false)]
    [InlineData("base64Binary", "", true)]
    public async Task MalformedKeysFailUnderBothPolicies(string type, string key, bool duplicate)
    {
        var item = Key(type, key);
        using var input = Source(duplicate ? item + item : item, "false");
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, policy, new()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("settings.xml", error.Diagnostic.Part);
        }
    }

    private static MemoryStream Source(string settings, string? recording)
    {
        var input = recording is null
            ? TextDocumentConversionTests.Package("<text:p>Keep</text:p>", "", "")
            : DocumentInsertionTests.Source("<text:p>before" + DocumentInsertionTests.Start("i") + "inserted" + DocumentInsertionTests.End("i") + "after</text:p>",
                DocumentInsertionTests.Definition("i", "Ada", "2026-11-16T12:00:00Z"), recording);
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\">" + settings + "</c:config-item-set>");
        return input;
    }

    private static string Key(string type, string key) => "<c:config-item c:name=\"RedlineProtectionKey\" c:type=\"" + type + "\">" + key + "</c:config-item>";
}
