using Xunit.Sdk;

namespace Lokad.OdsOox.Tests;

public sealed class OwnershipTestControls
{
    [Theory]
    [InlineData("cancellation")]
    [InlineData("refusal")]
    [InlineData("diagnostic")]
    [InlineData("ownership")]
    [InlineData("replacement-budget")]
    public async Task SharedSweepRejectsBrokenConversionContracts(string fault)
    {
        using var input = Source();
        await Assert.ThrowsAnyAsync<XunitException>(() => ConversionAdmissionAssertions.SweepAsync(input.ToArray(), Broken, 16 * 1024 * 1024));

        async Task Broken(Stream source, Stream target, IMemoryBudget budget, IConversionDiagnosticSink sink, CancellationToken token)
        {
            if (fault == "replacement-budget")
            {
                using var replacement = new TrackingBudget(16 * 1024 * 1024);
                await SpreadsheetConversionTests.Convert(source, target, replacement, sink, token);
                return;
            }
            try
            {
                await SpreadsheetConversionTests.Convert(source, target, budget,
                    fault == "diagnostic" ? new ChangedDiagnostic(sink) : sink, fault == "cancellation" ? CancellationToken.None : token);
            }
            catch (ConversionException error) when (fault == "refusal" && error.Failure == ConversionFailure.ResourceLimit)
            { return; }
            if (fault == "ownership") { ((IMemoryScope)budget).Dispose(); }
        }
    }

    [Fact]
    public async Task BothFaultModesReachEveryConversionLocalOrdinalOnTheSameBorrowedRoot()
    {
        using var input = Source();
        var faults = new List<(IMemoryBudget Root, bool Cancel, int Ordinal)>();
        var completed = new Dictionary<IMemoryBudget, int>();
        var admissions = await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), Observed, 16 * 1024 * 1024);
        Assert.Equal(admissions * 2, faults.Count);
        for (var ordinal = 1; ordinal <= admissions; ordinal++)
        {
            var refusal = Assert.Single(faults, fault => fault.Ordinal == ordinal && !fault.Cancel);
            var canceled = Assert.Single(faults, fault => fault.Ordinal == ordinal && fault.Cancel);
            Assert.Same(refusal.Root, canceled.Root);
            Assert.Equal(2, completed[refusal.Root]);
        }

        async Task Observed(Stream source, Stream target, IMemoryBudget budget, IConversionDiagnosticSink sink, CancellationToken token)
        {
            var tracked = Assert.IsType<TrackingBudget>(budget);
            var before = tracked.Admissions;
            try
            {
                await SpreadsheetConversionTests.Convert(source, target, budget, sink, token);
                completed[budget] = completed.TryGetValue(budget, out var count) ? count + 1 : 1;
            }
            catch (Exception error) when (error is ConversionException or OperationCanceledException)
            {
                faults.Add((budget, error is OperationCanceledException, tracked.Admissions - before));
                throw;
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HeaderAndFollowingWriteGatesHoldTheOriginalBufferUntilReleaseDespiteCancellation(bool afterHeader)
    {
        using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/document.xml", afterHeader ? PartWritePoint.AfterHeader : PartWritePoint.Header);
        using var cancellation = new CancellationTokenSource();
        ReadOnlyMemory<byte> header = "header:word/document.xml"u8.ToArray();
        ReadOnlyMemory<byte> payload = "payload"u8.ToArray();
        if (afterHeader) { await output.WriteAsync(header, CancellationToken.None); }
        var pending = output.WriteAsync(afterHeader ? payload : header, cancellation.Token).AsTask();
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            cancellation.Cancel();
            Assert.False(pending.IsCompleted);
            Assert.Equal(afterHeader ? header.Length : 0, backing.Length);
            Assert.False(output.Disposed);
        }
        finally
        {
            output.Release.TrySetResult();
            await pending;
        }
        await output.WriteAsync(payload, cancellation.Token); // The gate suspends once and finishes borrowed I/O.
        var expected = afterHeader ? header.ToArray().Concat(payload.ToArray()).Concat(payload.ToArray()) : header.ToArray().Concat(payload.ToArray());
        Assert.Equal(expected, backing.ToArray());
    }

    private static MemoryStream Source() => SpreadsheetConversionTests.Package(
        "<table:table table:name=\"Control\"><table:table-row><table:table-cell office:value-type=\"string\"><text:p>value</text:p></table:table-cell></table:table-row></table:table>");

    private sealed class ChangedDiagnostic(IConversionDiagnosticSink inner) : IConversionDiagnosticSink
    {
        public void Report(ConversionDiagnostic diagnostic)
            => inner.Report(diagnostic.Code == ConversionDiagnosticCode.MemoryRefused ? diagnostic with { Code = ConversionDiagnosticCode.InvalidContent } : diagnostic);
    }
}
