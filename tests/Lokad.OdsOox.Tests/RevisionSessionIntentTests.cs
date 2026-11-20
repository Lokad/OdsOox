using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class RevisionSessionFixture() : SemanticFeatureFixture("revision-session-ids.odt.xml",
    "features/revision-session-ids-expectations.json", ["content", "revision-sessions"]);

public sealed class RevisionSessionIntentTests(RevisionSessionFixture fixture) : IClassFixture<RevisionSessionFixture>
{
    [Theory]
    [InlineData("rsidRoot", "00081909", "The original revision session differs.")]
    [InlineData("rsid", "00081953", "The revision session table differs.")]
    [InlineData("rsid", "00081908", "The revision session table differs.")]
    [InlineData("rsidRoot", null, "The original revision session differs.")]
    [InlineData("rsid", "00081952", null)]
    public Task IntentChecksTheActiveRevisionTableIndependentlyOfBodyText(string element, string? value, string? error)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "word/settings.xml";
                var w = TextDocumentConversionTests.W;
                var settings = TextDocumentConversionTests.Read(zip, part);
                var session = settings.Descendants(w + element).Last();
                if (value is null) { session.Remove(); }
                else
                {
                    session.SetAttributeValue(w + "val", value.ToLowerInvariant());
                }
                NativeDocumentMutation.RedirectRelatedPart(zip, "word/document.xml", part, "word/selected-settings.xml", "settings", settings);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            var reasons = ContentExpectations.Check(path, expected, "revision-sessions");
            if (error is null) { Assert.Empty(reasons); }
            else { Assert.Equal(error, Assert.Single(reasons)); }
        });
}
