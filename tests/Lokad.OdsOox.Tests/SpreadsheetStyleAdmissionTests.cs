using System.IO.Compression;
using System.Text;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetStyleAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StyleAndRichStorageRefusalAndCancellationRefundEveryAdmission(bool cancel)
    {
        var definitions = new StringBuilder("<office:styles>");
        for (var index = 0; index < 40; index++)
        {
            definitions.Append("<style:style style:name=\"S").Append(index).Append("\" style:family=\"table-cell\"");
            if (index > 0) { definitions.Append(" style:parent-style-name=\"S").Append(index - 1).Append('"'); }
            definitions.Append("><style:text-properties fo:font-size=\"10pt\"/></style:style>");
        }
        definitions.Append("</office:styles>");
        const string automatic = "<office:automatic-styles><style:style style:name=\"B\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style></office:automatic-styles>";
        var rich = string.Concat(Enumerable.Repeat("a<text:span text:style-name=\"B\">b</text:span>", 500));
        var nested = string.Concat(Enumerable.Repeat("<text:span text:style-name=\"B\">", 256)) + "x"
            + string.Concat(Enumerable.Repeat("</text:span>", 256));
        var table = "<table:table table:name=\"Admission\"><table:table-row><table:table-cell table:style-name=\"S39\" office:value-type=\"string\"><text:p>"
            + rich + nested + "</text:p></table:table-cell></table:table-row></table:table>";
        using var input = SpreadsheetStyleTests.Package(definitions.ToString(), automatic, table);
        using var expected = new MemoryStream();
        using var baseline = new TrackingBudget(64 * 1024 * 1024);
        await SpreadsheetConversionTests.Convert(input, expected, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.True(baseline.Admissions > 25);
        Assert.Equal(0, baseline.Current);
        for (var request = 1; request <= baseline.Admissions; request++)
        {
            input.Position = 0;
            using var cancellation = new CancellationTokenSource();
            using var budget = new TrackingBudget(64 * 1024 * 1024);
            if (cancel) { budget.BeforeAdmission = () => { if (budget.Admissions == request) { cancellation.Cancel(); } }; }
            else { budget.RefuseAt = request; }
            using var partial = new MemoryStream();
            var conversion = SpreadsheetConversionTests.Convert(input, partial, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
            if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); }
            else
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => conversion);
                Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
            }
            Assert.Equal(0, budget.Current);
            Assert.False(budget.Disposed);
            budget.BeforeAdmission = null;
            budget.RefuseAt = int.MaxValue;
            input.Position = 0;
            using var actual = new MemoryStream();
            await SpreadsheetConversionTests.Convert(input, actual, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task StyledConversionsAreDeterministicOnAsyncOnlyStreamsAndConcurrentBudgets()
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "input", "whitespace.ods"));
        using var budget = new TrackingBudget(64 * 1024 * 1024);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var input = new AsyncOnlyStream(new MemoryStream(bytes), true);
            using var output = new MemoryStream();
            using var forward = new AsyncOnlyStream(output, false);
            await SpreadsheetConversionTests.Convert(input, forward, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            return output.ToArray();
        }));
        Assert.All(results, result => Assert.Equal(results[0], result));
        using var unbounded = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        using var example = new MemoryStream();
        await SpreadsheetConversionTests.Convert(new MemoryStream(bytes), example, unbounded, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(results[0], example.ToArray());
        Assert.Equal(0, unbounded.LiveBytes);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("", "<table:table-cell table:style-name=\"Missing\"/>")]
    [InlineData("", "<table:table-cell office:value-type=\"string\"><text:p><text:span text:style-name=\"Missing\">x</text:span></text:p></table:table-cell>")]
    [InlineData("<office:automatic-styles><style:style style:name=\"S\" style:family=\"table-cell\"><style:text-properties style:font-name=\"Missing\"/></style:style></office:automatic-styles>", "<table:table-cell table:style-name=\"S\"/>")]
    public async Task MissingStyleAndFontReferencesFailInBothPolicies(string definitions, string cell)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetStyleTests.Package("", definitions, "<table:table table:name=\"Invalid\"><table:table-row>" + cell + "</table:table-row></table:table>");
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, new MemoryStream(), new(policy), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }
}
