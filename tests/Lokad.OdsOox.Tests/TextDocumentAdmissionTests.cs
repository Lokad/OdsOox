using System.Text;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryAdmissionCanRefuseOrCancelAndTheRootCanBeReused(bool cancel)
    {
        var styles = new StringBuilder();
        for (var index = 0; index < 40; index++)
        {
            styles.Append("<style:style style:name=\"S").Append(index).Append("\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>");
        }
        var nested = string.Concat(Enumerable.Repeat("<text:span text:style-name=\"S0\">", 256)) + "x"
            + string.Concat(Enumerable.Repeat("</text:span>", 256));
        using var original = Package("<text:p>" + nested + "</text:p>", styles.ToString(), "");
        var source = original.ToArray();
        await ConversionAdmissionAssertions.SweepAsync(source, Convert, cancel, 16 * 1024 * 1024);
    }

    [Fact]
    public async Task CancellationWaitsForOutstandingArchiveWriteBeforeRefunding()
    {
        using var input = Package("<text:p>Hello</text:p>", "", "");
        using var backing = new MemoryStream();
        using var output = new FinalizationGateStream(backing);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        cancellation.Cancel();
        Assert.False(conversion.IsCompleted);
        Assert.True(budget.Current > 0);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current);
        Assert.False(output.Disposed);
        Assert.True(input.CanRead);
    }
}
