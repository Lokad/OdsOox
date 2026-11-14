using System.Reflection;

namespace Lokad.OdsOox.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void RuntimeReferencesAreFrameworkOnly()
    {
        var assembly = typeof(IMemoryBudget).Assembly;
        Assert.All(assembly.GetReferencedAssemblies(), reference =>
            Assert.True(reference.Name is "System" or "mscorlib" or "netstandard"
                || reference.Name?.StartsWith("System.", StringComparison.Ordinal) == true,
                $"Unexpected runtime dependency: {reference.Name}"));
    }

    [Fact]
    public void RuntimeBuildDisallowsUnsafeBlocks()
    {
        var setting = Assert.Single(typeof(IMemoryBudget).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>(), attribute => attribute.Key == "AllowUnsafeBlocks");
        Assert.Equal("false", setting.Value);
    }

    [Fact]
    public void RuntimeDeclarationsHaveNoProhibitedCapabilities()
        => Assert.Empty(RuntimeDeclarationGuard.Check(typeof(IMemoryBudget).Assembly.GetTypes()));

    [Fact]
    public void PublicParametersRequireExplicitArguments()
    {
        var methods = typeof(IMemoryBudget).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance
                    | BindingFlags.Static | BindingFlags.DeclaredOnly).Cast<MethodBase>()
                .Concat(type.GetConstructors()));
        Assert.All(methods.SelectMany(method => method.GetParameters()),
            parameter => Assert.False(parameter.IsOptional,
                $"Optional parameter: {parameter.Member.DeclaringType}.{parameter.Member.Name}/{parameter.Name}"));
    }
}
