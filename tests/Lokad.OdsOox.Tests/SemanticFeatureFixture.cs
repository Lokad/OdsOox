using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

// Each xUnit class fixture owns one qualified byte snapshot. Mutable packages, streams,
// budgets, sinks and readers are local to preparation or an individual inspection.
public abstract class SemanticFeatureFixture(string source, string expectations, IReadOnlyList<string> intents) : IAsyncLifetime
{
    private byte[]? output;
    private readonly string extension = source.EndsWith(".ods.xml", StringComparison.Ordinal) ? ".xlsx" : ".docx";
    private readonly string expected = Path.Combine(AppContext.BaseDirectory, "fixtures", expectations);
    private byte[] Baseline => output ?? throw new InvalidOperationException("Initialize the semantic fixture before inspecting it.");

    public async Task InitializeAsync()
    {
        if (output is not null) { throw new InvalidOperationException("The semantic fixture is already initialized."); }
        var prepared = await PrepareAsync(source);
        await WithFileAsync(prepared.Output, (path, expected) =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in intents) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
            return Task.CompletedTask;
        });
        output = prepared.Output;
    }

    protected virtual Task<(byte[] Input, byte[] Output)> PrepareAsync(string name) => FeatureFixtureSource.CreateAsync(name);

    public byte[] CopyOutput() => Baseline.ToArray();

    public Task WithCopyAsync(Action<string, string> inspect)
        => WithCopyAsync((path, expected) => { inspect(path, expected); return Task.CompletedTask; });

    public Task WithCopyAsync(Func<string, string, Task> inspect) => WithFileAsync(Baseline, inspect);

    private async Task WithFileAsync(byte[] bytes, Func<string, string, Task> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            await inspect(path, expected);
        }
        finally { File.Delete(path); }
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class SpreadsheetListValidationIntentFixture() : SemanticFeatureFixture("list-validation.ods.xml", "features/expectations.json", ["list-validation"]) { }
public sealed class SpreadsheetConditionalIntentFixture() : SemanticFeatureFixture("conditional.ods.xml", "features/expectations.json", ["conditional"]) { }
public sealed class SpreadsheetRelativeNameIntentFixture() : SemanticFeatureFixture("relative-names.ods.xml", "features/expectations.json", ["relative-names"]) { }
public sealed class SpreadsheetFilterIntentFixture() : SemanticFeatureFixture("filters.ods.xml", "features/expectations.json", ["filters"]) { }
public sealed class SpreadsheetImageIntentFixture() : SemanticFeatureFixture("pictures.ods.xml", "features/expectations.json", ["pictures", "pictures-mirror"]) { }
public sealed class SpreadsheetPrintIntentFixture() : SemanticFeatureFixture("print.ods.xml", "features/expectations.json", ["print-layout", "print-layout-narrow"]) { }
public sealed class SpreadsheetValidationDefaultBaseIntentFixture() : SemanticFeatureFixture("validation-default-base.ods.xml", "features/expectations.json", ["validation-default-base"]) { }
public sealed class SpreadsheetValidationSourceIntentFixture() : SemanticFeatureFixture("validation-sources.ods.xml", "features/expectations.json", ["validation-sources"]) { }
public sealed class SpreadsheetHeaderIntentFixture() : SemanticFeatureFixture("print-headers.ods.xml", "features/expectations.json", ["print-headers", "print-headers-shared"]) { }
public sealed class SpreadsheetViewIntentFixture() : SemanticFeatureFixture("views.ods.xml", "features/expectations.json", ["views", "views-1", "views-2", "views-3"]) { }
public sealed class SpreadsheetValidationIntentFixture() : SemanticFeatureFixture("validation.ods.xml", "features/expectations.json", ["validation"]) { }
public sealed class TextDocumentIndexIntentFixture() : SemanticFeatureFixture("indexes.odt.xml", "expectations.json", ["indexes"]) { }
public sealed class SpreadsheetCommentIntentFixture() : SemanticFeatureFixture("comments.ods.xml", "features/expectations.json", ["comments", "comments-other"]) { }
