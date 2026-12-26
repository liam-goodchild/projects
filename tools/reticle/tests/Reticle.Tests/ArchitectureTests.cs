using System.Reflection;
using Xunit;

namespace Reticle.Tests;

public class ArchitectureTests
{
    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "System.Net",
        "Microsoft.AspNetCore",
    ];

    [Fact]
    public void CoreAssembly_LoadsWithoutNetworkDependencies()
    {
        Assembly coreAssembly = Assembly.Load("Reticle.Core");

        Assert.NotNull(coreAssembly);

        AssemblyName[] referenced = coreAssembly.GetReferencedAssemblies();
        Assert.DoesNotContain(
            referenced,
            assembly => ForbiddenAssemblyPrefixes.Any(
                prefix => (assembly.Name ?? string.Empty).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));

        foreach (Type definedType in coreAssembly.GetTypes())
        {
            string ns = definedType.Namespace ?? string.Empty;
            Assert.False(ns.StartsWith("System.Net", StringComparison.OrdinalIgnoreCase));
        }
    }
}
