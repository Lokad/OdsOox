using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TrailingBlankSettingsTests
{
    private static readonly UnsupportedContentHandling[] Policies = [UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy];

    [Theory]
    [InlineData("true")] [InlineData("1")] [InlineData(" \ttrue\r\n ")]
    public async Task WordCompatibleModeMatchesNativeDefaultsWithoutAddingSettings(string value)
    {
        using var neutral = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        var expected = await TextDocumentConversionTests.ConvertBytes(neutral);
        foreach (var policy in Policies)
        {
            using var source = Source(value, "boolean", "configuration-settings", ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var bytes = await DocumentSettingsTests.Convert(source, policy, sink); Assert.Empty(sink.Diagnostics); Assert.Equal(expected, bytes);
            using var stream = new MemoryStream(bytes); using var zip = new ZipArchive(stream, ZipArchiveMode.Read); Assert.Null(zip.GetEntry("word/settings.xml"));
        }
    }

    [Theory]
    [InlineData("false")] [InlineData(" \r0\t ")]
    public async Task WriterSpecificAlignmentAndUnderliningStillRequireLossPermission(string value)
    {
        using var neutral = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        var expected = await TextDocumentConversionTests.ConvertBytes(neutral);
        foreach (var policy in Policies)
        {
            using var source = Source(value, "boolean", "configuration-settings", ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, policy, sink))).Failure); }
            else { Assert.Equal(expected, await DocumentSettingsTests.Convert(source, policy, sink)); }
            Assert.Contains("MsWordCompTrailingBlanks=false", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("", "boolean", "")]
    [InlineData("2", "boolean", "")]
    [InlineData("true", "string", "")]
    [InlineData("true", "boolean", "<c:config-item c:name=\"MsWordCompTrailingBlanks\" c:type=\"boolean\">1</c:config-item>")]
    public async Task NativeDefaultsStillUseTheSharedScalarAndDuplicateValidation(string value, string type, string extra)
    {
        foreach (var policy in Policies)
        {
            using var source = Source(value, type, "configuration-settings", extra);
            Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, policy, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        }
    }

    [Fact]
    public async Task ViewSettingsDoNotActivateTheConfigurationPolicy()
    {
        foreach (var policy in Policies)
        {
            using var source = Source("true", "boolean", "view-settings", ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, policy, sink))).Failure); }
            else { await DocumentSettingsTests.Convert(source, policy, sink); }
            Assert.Single(sink.Diagnostics);
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ExplicitUnderliningRemainsAnIndependentPolicy(bool underline)
    {
        var item = "<c:config-item c:name=\"MsWordUlTrailSpace\" c:type=\"boolean\">" + (underline ? "true" : "false") + "</c:config-item>";
        using var neutral = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        DocumentSettingsTests.AddSettings(neutral, "<c:config-item-set c:name=\"app:configuration-settings\">" + item + "</c:config-item-set>");
        var expected = await DocumentSettingsTests.Convert(neutral, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        using var source = Source("true", "boolean", "configuration-settings", item);
        Assert.Equal(expected, await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
    }

    private static MemoryStream Source(string value, string type, string group, string extra)
    {
        var source = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        DocumentSettingsTests.AddSettings(source, "<c:config-item-set c:name=\"app:" + group + "\"><c:config-item c:name=\"MsWordCompTrailingBlanks\" c:type=\"" + type + "\">" + value + "</c:config-item>" + extra + "</c:config-item-set>");
        return source;
    }
}

public sealed class TrailingBlankFixture() : SemanticFeatureFixture("trailing-blanks.odt.xml", "features/trailing-blanks-expectations.json", ["content", "spaces"]);

public sealed class TrailingBlankIntentTests(TrailingBlankFixture fixture) : IClassFixture<TrailingBlankFixture>
{
    [Theory]
    [InlineData("wrapping")] [InlineData("underlining")] [InlineData("live-settings")]
    public Task WrongNativePoliciesFailWhileOriginalWhitespaceRemainsIntact(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/settings.xml"; var w = TextDocumentConversionTests.W; var xml = TextDocumentConversionTests.Read(zip, part);
            var compat = xml.Root?.Element(w + "compat") ?? throw new InvalidDataException();
            compat.Add(new XElement(w + (mutation == "underlining" ? "ulTrailSpace" : "wrapTrailSpaces"), new XAttribute(w + "val", "1")));
            if (mutation == "live-settings")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "word/document.xml", part, "word/active-settings.xml", "settings", xml); }
            else { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "spaces"));
    });

    [Fact]
    public Task LostTrailingWhitespaceFailsContentWithoutChangingPolicies() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var w = TextDocumentConversionTests.W; var xml = TextDocumentConversionTests.Read(zip, part);
            var text = xml.Descendants(w + "t").Single(n => n.Value.StartsWith("CENTER", StringComparison.Ordinal));
            text.Value = text.Value.TrimEnd(); zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "spaces"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task ExplicitFalseAndAbsentNativeWrappingHaveTheSamePolicy() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/settings.xml"; var w = TextDocumentConversionTests.W; var xml = TextDocumentConversionTests.Read(zip, part);
            xml.Root?.Element(w + "compat")?.Add(new XElement(w + "wrapTrailSpaces", new XAttribute(w + "val", "false")));
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "spaces"));
    });
}
