using System.IO.Compression;
using System.Text.Json;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SemanticFixtureIsolationTests(SpreadsheetViewIntentFixture spreadsheet, TextDocumentIndexIntentFixture document)
    : IClassFixture<SpreadsheetViewIntentFixture>, IClassFixture<TextDocumentIndexIntentFixture>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetachedBuffersAndFailingCallbacksLeaveTheBaselineAndLaterCopiesIntact(bool textDocument)
    {
        var fixture = Fixture(textDocument);
        var baseline = fixture.CopyOutput();
        var changed = fixture.CopyOutput();
        changed[0] ^= 0xff;
        Assert.Equal(baseline, fixture.CopyOutput());
        var paths = new List<string>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.WithCopyAsync((path, _) =>
        {
            paths.Add(path);
            File.WriteAllBytes(path, changed);
            throw new InvalidOperationException("Controlled inspection failure.");
        }));
        Assert.All(paths, path => Assert.False(File.Exists(path)));
        await CheckFreshCopy(fixture, baseline, Key(textDocument));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OverlappingEditablePackagesHaveDistinctPathsAndIndependentReaders(bool textDocument)
    {
        var fixture = Fixture(textDocument);
        var baseline = fixture.CopyOutput();
        var entered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var paths = new List<string>();
        var pending = fixture.WithCopyAsync(async (path, _) =>
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            using (var stream = zip.CreateEntry("private-mutation.txt").Open()) { stream.Write("private"u8); }
            entered.SetResult(path);
            await release.Task;
        });
        try
        {
            var first = await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            paths.Add(first);
            Assert.False(pending.IsCompleted);
            await fixture.WithCopyAsync((path, expected) =>
            {
                paths.Add(path);
                Assert.NotEqual(first, path);
                Assert.Equal(baseline, File.ReadAllBytes(path));
                Assert.Empty(TargetValidation.Validate(path));
                Assert.Empty(ContentExpectations.Check(path, expected, Key(textDocument)));
            });
        }
        finally
        {
            release.TrySetResult();
            await pending;
        }
        Assert.All(paths, path => Assert.False(File.Exists(path)));
        Assert.Equal(baseline, fixture.CopyOutput());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OppositeMutationOrdersStartFromTheSameQualifiedBytes(bool textDocument)
    {
        var fixture = Fixture(textDocument);
        var baseline = fixture.CopyOutput();
        foreach (var order in new[] { new[] { "add", "remove" }, new[] { "remove", "add" } })
        {
            foreach (var operation in order)
            {
                await fixture.WithCopyAsync((path, _) =>
                {
                    Assert.Equal(baseline, File.ReadAllBytes(path));
                    using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
                    if (operation == "remove") { (zip.GetEntry("[Content_Types].xml") ?? throw new InvalidDataException()).Delete(); }
                    else { using var stream = zip.CreateEntry("private-mutation.txt").Open(); stream.Write("private"u8); }
                });
            }
            await CheckFreshCopy(fixture, baseline, Key(textDocument));
        }
    }

    [Fact]
    public async Task InitializedCopiesDoNotReadOrConvertTheSourceAgain()
    {
        await WithAuthoredSource(async (source, expected) =>
        {
            var fixture = new IsolatedFixture(source, expected, ["control"]);
            await fixture.InitializeAsync();
            var baseline = fixture.CopyOutput();
            File.Delete(source);
            await CheckFreshCopy(fixture, baseline, "control");
            await CheckFreshCopy(fixture, baseline, "control");
            await fixture.DisposeAsync();
        });
    }

    [Fact]
    public async Task FailedQualificationDoesNotPublishCachedBytes()
    {
        await WithAuthoredSource(async (source, expected) =>
        {
            var fixture = new IsolatedFixture(source, expected, ["missing-intent"]);
            Assert.Throws<InvalidOperationException>(() => fixture.CopyOutput());
            await Assert.ThrowsAsync<KeyNotFoundException>(fixture.InitializeAsync);
            Assert.Throws<InvalidOperationException>(() => fixture.CopyOutput());
            await fixture.DisposeAsync();
        });
    }

    private SemanticFeatureFixture Fixture(bool textDocument) => textDocument ? document : spreadsheet;
    private static string Key(bool textDocument) => textDocument ? "indexes" : "views";

    private static Task CheckFreshCopy(SemanticFeatureFixture fixture, byte[] baseline, string key)
        => fixture.WithCopyAsync((path, expected) =>
        {
            Assert.Equal(baseline, File.ReadAllBytes(path));
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, key));
        });

    private static async Task WithAuthoredSource(Func<string, string, Task> inspect)
    {
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ods.xml");
        var expected = Path.ChangeExtension(source, ".json");
        try
        {
            await File.WriteAllTextAsync(source, """
                <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" office:version="1.3">
                <office:body><office:spreadsheet><table:table table:name="Grid"><table:table-row><table:table-cell office:value-type="string"><text:p>original</text:p></table:table-cell></table:table-row></table:table></office:spreadsheet></office:body></office:document-content>
                """);
            await File.WriteAllBytesAsync(expected, JsonSerializer.SerializeToUtf8Bytes(new
            {
                spreadsheets = new { control = new { sheet = "Grid", cells = new { A1 = new { type = "string", value = "original" } } } }
            }));
            await inspect(source, expected);
        }
        finally { File.Delete(source); File.Delete(expected); }
    }

    private sealed class IsolatedFixture(string source, string expected, IReadOnlyList<string> intents) : SemanticFeatureFixture(source, expected, intents);
}
