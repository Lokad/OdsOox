using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;

namespace Lokad.OdsOox.Tests;

public sealed class RuntimeDeclarationGuardTests
{
    public static IEnumerable<object[]> ForbiddenDeclarations =>
    [
        [typeof(SocketField), "System.Net.Sockets.Socket"],
        [typeof(SocketParameter), "System.Net.Sockets.Socket"],
        [typeof(GenericField), "System.Net.Http.HttpClient"],
        [typeof(QuicReturn), "System.Net.Quic.QuicConnection"],
        [typeof(ProcessConstraint<>), "System.Diagnostics.Process"],
        [typeof(NativeImport), "native import"],
        [typeof(INativeCom), "COM import"]
    ];

    [Theory]
    [MemberData(nameof(ForbiddenDeclarations))]
    public void InactiveDeclarationsAreCheckedIndependentlyOfSourceOperations(Type type, string expected)
        => Assert.Contains(RuntimeDeclarationGuard.Check([type]), error => error.Contains(expected, StringComparison.Ordinal));

    [Fact]
    public void ManagedStreamsUrisSpansAndPlainTextRemainAllowed()
        => Assert.Empty(RuntimeDeclarationGuard.Check([typeof(ManagedTypes)]));

    [Fact]
    public void PointerDeclarationsAreRejectedWithoutExecutingThem()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new("PointerControl" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.RunAndCollect);
        var type = assembly.DefineDynamicModule("Example").DefineType("PointerExample", TypeAttributes.Public);
        type.DefineField("Value", typeof(int).MakePointerType().MakeArrayType(), FieldAttributes.Public);
        var created = type.CreateType() ?? throw new InvalidDataException("Missing controlled type.");
        Assert.Contains(RuntimeDeclarationGuard.Check([created]), error => error.Contains("unsafe pointer signature", StringComparison.Ordinal));
    }

    // These declarations are inspected; capability-bearing members are never invoked.
    private sealed class SocketField { public System.Net.Sockets.Socket? Value { get; set; } }
    private static class SocketParameter { public static void Accept(System.Net.Sockets.Socket value) => ArgumentNullException.ThrowIfNull(value); }
    private sealed class GenericField { public Dictionary<string, List<System.Net.Http.HttpClient[]>>? Value { get; set; } }
    private sealed class QuicReturn { public System.Net.Quic.QuicConnection? Value => null; }
    private sealed class ProcessConstraint<T> where T : System.Diagnostics.Process { public T? Value { get; set; } }
    private static class NativeImport { [DllImport("controlled-example-not-invoked")] public static extern int Run(); }
    [ComImport, Guid("93B31B35-34E8-40A8-919B-2E106BEF724A")]
    private interface INativeCom { void Run(); }
    private static class ManagedTypes
    {
        public static ReadOnlySpan<byte> Signature => [1, 2, 3];
        public static Uri? Identity(Stream input, CancellationToken token) => input.CanRead && !token.IsCancellationRequested ? new("https://example.invalid/") : null;
    }
}
