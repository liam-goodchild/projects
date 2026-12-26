using System.Reflection;
using System.Xml.Linq;
using Reticle.App;
using Xunit;

namespace Reticle.Tests;

public class ManifestVerificationTests
{
    [Fact]
    public void AppManifest_DeclaresAsInvokerAndPerMonitorV2WithoutElevation()
    {
        string repoRoot = LocateRepositoryRoot();
        string manifestPath = Path.Combine(repoRoot, "src", "Reticle.App", "app.manifest");
        Assert.True(File.Exists(manifestPath));

        XDocument doc = XDocument.Load(manifestPath);
        XNamespace asmV3 = "urn:schemas-microsoft-com:asm.v3";
        XNamespace winSettings2016 = "http://schemas.microsoft.com/SMI/2016/WindowsSettings";

        XElement? executionLevel = doc.Descendants(asmV3 + "requestedExecutionLevel").SingleOrDefault();
        Assert.NotNull(executionLevel);
        Assert.Equal("asInvoker", executionLevel.Attribute("level")?.Value);
        Assert.Equal("false", executionLevel.Attribute("uiAccess")?.Value);

        XElement? dpiAwareness = doc.Descendants(winSettings2016 + "dpiAwareness").SingleOrDefault();
        Assert.NotNull(dpiAwareness);
        Assert.Contains("PerMonitorV2", dpiAwareness.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void AppProject_ProducesReticleWinExeAndZeroNetworkDependencies()
    {
        Assembly appAssembly = typeof(Program).Assembly;
        Assert.Equal("Reticle", appAssembly.GetName().Name);

        AssemblyName[] referenced = appAssembly.GetReferencedAssemblies();
        Assert.DoesNotContain(
            referenced,
            assembly => (assembly.Name ?? string.Empty).StartsWith("System.Net", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SingleInstanceGuard_AcquiresUserSessionMutexAndBlocksConcurrentInstance()
    {
        Assert.StartsWith(@"Local\", Program.DefaultMutexName, StringComparison.Ordinal);

        string mutexName = $@"Local\Reticle.Tests.{Guid.NewGuid():N}";

        using (SingleInstanceGuard first = SingleInstanceGuard.Acquire(mutexName))
        {
            Assert.True(first.IsAcquired);

            bool secondAcquired = true;
            bool callbackRan = false;
            int secondExitCode = -1;

            Thread contender = new(() =>
            {
                using SingleInstanceGuard second = SingleInstanceGuard.Acquire(mutexName);
                secondAcquired = second.IsAcquired;
                secondExitCode = Program.RunSingleInstance(mutexName, () =>
                {
                    callbackRan = true;
                    return 42;
                });
            });
            contender.Start();
            contender.Join();

            Assert.False(secondAcquired);
            Assert.False(callbackRan);
            Assert.Equal(0, secondExitCode);
        }

        bool thirdCallbackRan = false;
        int thirdExitCode = Program.RunSingleInstance(mutexName, () =>
        {
            thirdCallbackRan = true;
            return 7;
        });

        Assert.True(thirdCallbackRan);
        Assert.Equal(7, thirdExitCode);
    }

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Reticle.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Repository root containing Reticle.sln was not found.");
    }
}
