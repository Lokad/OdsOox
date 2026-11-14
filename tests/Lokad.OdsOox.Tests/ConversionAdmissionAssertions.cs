namespace Lokad.OdsOox.Tests;

internal static class ConversionAdmissionAssertions
{
    public static async Task SweepAsync(byte[] source,
        Func<Stream, Stream, IMemoryBudget, IConversionDiagnosticSink, CancellationToken, Task> convert,
        bool cancel, long limit)
    {
        using var original = new MemoryStream(source, false);
        using var expected = new MemoryStream();
        using var baseline = new TrackingBudget(limit);
        await convert(original, expected, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        var expectedBytes = expected.ToArray();
        Assert.Equal(0, baseline.Current);

        for (var point = 1; point <= baseline.Admissions; point++)
        {
            using var input = new MemoryStream(source, false);
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(limit);
            using var cancellation = new CancellationTokenSource();
            if (cancel)
            {
                var target = point;
                budget.BeforeAdmission = () => { if (budget.Admissions == target) { cancellation.Cancel(); } };
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => convert(input, output, budget,
                    new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token));
            }
            else
            {
                budget.RefuseAt = point;
                var error = await Assert.ThrowsAsync<ConversionException>(() => convert(input, output, budget,
                    new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
            }
            Assert.Equal(0, budget.Current);
            Assert.False(budget.Disposed);
            Assert.True(input.CanRead && output.CanWrite);
            budget.RefuseAt = int.MaxValue;
            budget.BeforeAdmission = null;
            input.Position = 0;
            output.SetLength(0);
            await convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expectedBytes, output.ToArray());
            Assert.Equal(0, budget.Current);
        }
    }
}
