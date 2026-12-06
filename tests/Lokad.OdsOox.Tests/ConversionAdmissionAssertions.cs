namespace Lokad.OdsOox.Tests;

internal static class ConversionAdmissionAssertions
{
    public static Task<int> SweepAsync(byte[] source,
        Func<Stream, Stream, IMemoryBudget, IConversionDiagnosticSink, CancellationToken, Task> convert,
        bool cancel, long limit)
        => SweepAsync(source, convert, [cancel], limit, lastOnly: false);

    public static Task<int> SweepAsync(byte[] source,
        Func<Stream, Stream, IMemoryBudget, IConversionDiagnosticSink, CancellationToken, Task> convert,
        long limit)
        => SweepAsync(source, convert, [false, true], limit, lastOnly: false);

    public static Task CheckLastWriteAdmissionAsync(byte[] source,
        Func<Stream, Stream, IMemoryBudget, IConversionDiagnosticSink, CancellationToken, Task> convert,
        long limit)
        => SweepAsync(source, convert, [false, true], limit, lastOnly: true);

    private static async Task<int> SweepAsync(byte[] source,
        Func<Stream, Stream, IMemoryBudget, IConversionDiagnosticSink, CancellationToken, Task> convert,
        IReadOnlyList<bool> modes, long limit, bool lastOnly)
    {
        using var original = new MemoryStream(source, false);
        using var expected = new MemoryStream();
        using var baseline = new TrackingBudget(limit);
        var baselineSink = new SpreadsheetConversionTests.DiagnosticSink();
        await convert(original, expected, baseline, baselineSink, CancellationToken.None);
        Assert.True(expected.TryGetBuffer(out var expectedBytes));
        Assert.Equal(0, baseline.Current);
        Assert.False(baseline.Disposed);
        Assert.True(baseline.Admissions > 0, "The sweep must exercise actual admissions.");
        Assert.DoesNotContain(baselineSink.Diagnostics, diagnostic => diagnostic.Severity == ConversionDiagnosticSeverity.Error);

        var firstPoint = lastOnly ? baseline.Admissions : 1;
        for (var point = firstPoint; point <= baseline.Admissions; point++)
        {
            using var budget = new TrackingBudget(limit);
            // Both-mode callers retain the same borrowed root across refusal, recovery,
            // cancellation and a second recovery. Fault ordinals are conversion-local.
            foreach (var cancel in modes)
            {
                using var input = new MemoryStream(source, false);
                using var output = new MemoryStream();
                using var cancellation = new CancellationTokenSource();
                var sink = new SpreadsheetConversionTests.DiagnosticSink();
                var target = checked(budget.Admissions + point);
                if (cancel)
                {
                    budget.BeforeAdmission = () => { if (budget.Admissions == target) { cancellation.Cancel(); } };
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => convert(input, output, budget, sink, cancellation.Token));
                    Assert.DoesNotContain(sink.Diagnostics, diagnostic => diagnostic.Severity == ConversionDiagnosticSeverity.Error);
                }
                else
                {
                    budget.RefuseAt = target;
                    var error = await Assert.ThrowsAsync<ConversionException>(() => convert(input, output, budget, sink, CancellationToken.None));
                    Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
                    Assert.Equal(ConversionDiagnosticCode.MemoryRefused, error.Diagnostic.Code);
                    Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Severity == ConversionDiagnosticSeverity.Error));
                }
                Assert.Equal(0, budget.Current);
                Assert.False(budget.Disposed);
                Assert.True(input.CanRead && output.CanWrite);
                if (lastOnly) { Assert.InRange(output.Length, 1, expected.Length - 1); }
                budget.RefuseAt = int.MaxValue;
                budget.BeforeAdmission = null;
                input.Position = 0;
                output.SetLength(0);
                sink.Diagnostics.Clear();
                await convert(input, output, budget, sink, CancellationToken.None);
                Assert.True(output.TryGetBuffer(out var recoveredBytes));
                Assert.Equal<byte>(expectedBytes.AsSpan(), recoveredBytes.AsSpan());
                Assert.Equal(baselineSink.Diagnostics, sink.Diagnostics);
                Assert.Equal(0, budget.Current);
                Assert.False(budget.Disposed);
                Assert.True(input.CanRead && output.CanWrite);
            }
        }
        return baseline.Admissions;
    }
}
