using System.Diagnostics.CodeAnalysis;

namespace Lokad.OdsOox;

/// <summary>A borrowed host budget sharing one allowance across cooperating consumers.</summary>
/// <remarks>Admission is immediate and thread-safe. The library never disposes the supplied budget.</remarks>
public interface IMemoryBudget
{
    /// <summary>Creates an empty owned scope sharing this allowance without a separate cap.</summary>
    /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
    IMemoryScope CreateScope();

    /// <summary>Reserves nonnegative bytes. Refusal returns false and null without changing accounting.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The estimate is negative.</exception>
    /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
    bool TryReserve(long bytes, [NotNullWhen(true)] out IMemoryReservation? reservation);
}

/// <summary>An owned subtree of a shared budget.</summary>
/// <remarks>
/// Disposal is idempotent and non-throwing, refunds the subtree, and invalidates descendants.
/// The owner must complete storage users and serialize disposal with subtree operations.
/// Disposing a scope does not cancel work or dispose the storage itself.
/// </remarks>
public interface IMemoryScope : IMemoryBudget, IDisposable
{
}

/// <summary>An owned estimate of live storage charged against a shared allowance.</summary>
/// <remarks>Serialize resizing and disposal. Disposal is idempotent, non-throwing and refunds the charge.</remarks>
public interface IMemoryReservation : IDisposable
{
    /// <summary>Gets the estimate, or zero after this reservation or an ancestor is disposed.</summary>
    long Bytes { get; }

    /// <summary>Replaces the nonnegative estimate. Refusal leaves it unchanged; zero is valid.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The estimate is negative.</exception>
    /// <exception cref="ObjectDisposedException">This reservation or an ancestor has been disposed.</exception>
    bool TryResize(long bytes);
}
