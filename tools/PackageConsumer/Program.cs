using System.Runtime.InteropServices;
using Lokad.OdsOox;
using Lokad.OdsOox.Examples;
using Lokad.OdsOox.PackageVerification;

if (!typeof(IMemoryScope).IsAssignableTo(typeof(IMemoryBudget))
    || !typeof(IMemoryScope).IsAssignableTo(typeof(IDisposable))
    || !typeof(IMemoryReservation).IsAssignableTo(typeof(IDisposable)))
{
    throw new InvalidOperationException("The packaged memory ownership contract is incomplete.");
}
Console.WriteLine($"{typeof(IMemoryBudget).Assembly.GetName().Name}: {RuntimeInformation.FrameworkDescription}");

if (args is ["verify", var outputDirectory])
{
    await CatalogConsumer.RunAsync(outputDirectory);
    return 0;
}
if (args is ["convert-ods" or "convert-odt", var sourcePath, var targetPath])
{
    await using var input = File.OpenRead(sourcePath);
    await using var output = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous);
    using var memory = new ExampleMemoryScope();
    await CatalogConsumer.ConvertAsync(args[0]["convert-".Length..], input, output, memory, NonSeekableInputHandling.Reject);
    if (!input.CanRead || !output.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
    {
        throw new InvalidOperationException("The installed converter did not honor borrowed ownership or cleanup.");
    }
    Console.WriteLine($"{args[0]}: {output.Length} finalized bytes; live reservations = {memory.LiveBytes}.");
    return 0;
}
Console.Error.WriteLine("verify <new-output-directory> | convert-ods|convert-odt <input> <new-output>");
return 2;

sealed class RejectDiagnostics : IConversionDiagnosticSink
{
    public void Report(ConversionDiagnostic diagnostic) => throw new InvalidDataException(diagnostic.Message);
}
