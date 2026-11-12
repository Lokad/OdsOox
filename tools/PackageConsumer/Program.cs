using System.Runtime.InteropServices;
using Lokad.OdsOox;

if (!typeof(IMemoryScope).IsAssignableTo(typeof(IMemoryBudget))
    || !typeof(IMemoryScope).IsAssignableTo(typeof(IDisposable))
    || !typeof(IMemoryReservation).IsAssignableTo(typeof(IDisposable)))
{
    throw new InvalidOperationException("The packaged memory ownership contract is incomplete.");
}

Console.WriteLine($"{typeof(IMemoryBudget).Assembly.GetName().Name}: {RuntimeInformation.FrameworkDescription}");
