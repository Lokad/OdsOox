using System.Diagnostics.CodeAnalysis;

namespace Lokad.OdsOox;

internal sealed class ConversionContext(UnsupportedContentHandling unsupportedContent,
    IConversionDiagnosticSink diagnostics, CancellationToken cancellationToken)
{
    public CancellationToken CancellationToken { get; } = cancellationToken;
    public bool AllowsLossy => unsupportedContent == UnsupportedContentHandling.AllowLossy;
    internal long WarningsReported { get; private set; }
    public string Part { get; set; } = "";
    public string? Sheet { get; set; }
    public string? Cell { get; set; }

    [DoesNotReturn]
    public void Fail(ConversionFailure failure, ConversionDiagnosticCode code, string message)
    {
        var diagnostic = new ConversionDiagnostic(code, ConversionDiagnosticSeverity.Error,
            message, Part.Length <= 128 ? Part : Part[..128], Sheet, Cell);
        diagnostics.Report(diagnostic);
        throw new ConversionException(failure, diagnostic);
    }

    public void Unsupported(string message)
    {
        if (unsupportedContent == UnsupportedContentHandling.Strict)
        {
            Fail(ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent, message);
        }
        diagnostics.Report(new(ConversionDiagnosticCode.UnsupportedContent,
            ConversionDiagnosticSeverity.Warning, message, Part.Length <= 128 ? Part : Part[..128], Sheet, Cell));
        WarningsReported++;
    }

    public IMemoryReservation Reserve(IMemoryBudget budget, long bytes)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (!budget.TryReserve(bytes, out var reservation))
        {
            Fail(ConversionFailure.ResourceLimit, ConversionDiagnosticCode.MemoryRefused,
                "The host refused a live-memory reservation.");
        }
        return reservation;
    }

    public void Grow(IMemoryReservation reservation, long bytes)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (bytes > reservation.Bytes && !reservation.TryResize(bytes))
        {
            Fail(ConversionFailure.ResourceLimit, ConversionDiagnosticCode.MemoryRefused,
                "The host refused live-memory growth.");
        }
    }

    [DoesNotReturn]
    public void Invalid(string message) => Fail(ConversionFailure.InvalidInput,
        ConversionDiagnosticCode.InvalidContent, message);
}
