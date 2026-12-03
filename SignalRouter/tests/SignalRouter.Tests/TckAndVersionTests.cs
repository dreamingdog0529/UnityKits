using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using NUnit.Framework;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.Tests;

[TestFixture]
public sealed class TckTests
{
    [Test]
    public void ExecutorConformanceSuitePassesForTheDelegateExecutor()
    {
        var report = SideEffectExecutorConformanceTests.Run(() => SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        foreach (var item in report.Cases)
        {
            Assert.That(item.Passed, Is.True, item.Name + ": " + item.Detail);
        }

        Assert.That(report.AllPassed, Is.True);
        Assert.That(report.TotalCount, Is.GreaterThanOrEqualTo(5));
    }

    [Test]
    public void ReplayConformanceSuitePasses()
    {
        var report = ReplayConformanceTests.Run();
        foreach (var item in report.Cases)
        {
            Assert.That(item.Passed, Is.True, item.Name + ": " + item.Detail);
        }

        Assert.That(report.AllPassed, Is.True);
    }
}

[TestFixture]
public sealed class VersionSyncTests
{
    [Test]
    public void AssemblyVersionMatchesTheVersionFile()
    {
        var versionFile = FindVersionFile();
        var expected = File.ReadAllText(versionFile).Trim();
        Assert.That(expected, Is.EqualTo("0.4.0"));
        var assemblyVersion = typeof(SignalKernel).Assembly.GetName().Version;
        Assert.That(assemblyVersion, Is.Not.Null);
        Assert.That(assemblyVersion!.Major + "." + assemblyVersion.Minor + "." + assemblyVersion.Build, Is.EqualTo(expected));
        var tckVersion = typeof(TckReport).Assembly.GetName().Version;
        Assert.That(tckVersion!.Major + "." + tckVersion.Minor + "." + tckVersion.Build, Is.EqualTo(expected));
    }

    [Test]
    public void UnityPackageJsonVersionMatchesTheVersionFile()
    {
        var expected = File.ReadAllText(FindVersionFile()).Trim();
        var packageJson = Path.Combine(FindRepositoryRoot(), "Packages", "SignalRouter.Adapter.Unity", "package.json");
        Assert.That(File.Exists(packageJson), Is.True, "Could not locate the Unity adapter package.json at " + packageJson);
        using var document = JsonDocument.Parse(File.ReadAllText(packageJson));
        var packageVersion = document.RootElement.GetProperty("version").GetString();
        Assert.That(packageVersion, Is.EqualTo(expected));
    }

    [Test]
    public void CliAssemblyVersionMatchesTheVersionFile()
    {
        var expected = File.ReadAllText(FindVersionFile()).Trim();
        var signalRouterRoot = Path.GetDirectoryName(FindVersionFile())!;
        string? cliAssembly = null;
        foreach (var configuration in new[] { "Debug", "Release" })
        {
            var candidate = Path.Combine(signalRouterRoot, "src", "SignalRouter.Cli", "bin", configuration, "net10.0", "UnityKits.SignalRouter.Cli.dll");
            if (File.Exists(candidate))
            {
                cliAssembly = candidate;
                break;
            }
        }

        if (cliAssembly == null)
        {
            Assert.Inconclusive("The CLI has not been built; build the solution before running this gate.");
        }

        var cliVersion = AssemblyName.GetAssemblyName(cliAssembly!).Version;
        Assert.That(cliVersion, Is.Not.Null);
        Assert.That(cliVersion!.Major + "." + cliVersion.Minor + "." + cliVersion.Build, Is.EqualTo(expected));
    }

    [Test]
    public void RestoredUnityDllVersionMatchesTheVersionFileWhenPresent()
    {
        var expected = File.ReadAllText(FindVersionFile()).Trim();
        var restored = Path.Combine(FindRepositoryRoot(), "UnityKits.Unity", "Assets", "Packages", "UnityKits.SignalRouter." + expected, "lib", "netstandard2.1", "UnityKits.SignalRouter.dll");
        if (!File.Exists(restored))
        {
            Assert.Pass("The Unity project has not restored the NuGet package yet; the Unity EditMode gate covers the loaded assembly.");
        }

        var bundledVersion = AssemblyName.GetAssemblyName(restored).Version;
        Assert.That(bundledVersion, Is.Not.Null);
        Assert.That(bundledVersion!.Major + "." + bundledVersion.Minor + "." + bundledVersion.Build, Is.EqualTo(expected));
    }

    private static string FindRepositoryRoot()
    {
        var signalRouterRoot = Path.GetDirectoryName(FindVersionFile());
        Assert.That(signalRouterRoot, Is.Not.Null);
        var root = Directory.GetParent(signalRouterRoot!);
        Assert.That(root, Is.Not.Null);
        return root!.FullName;
    }

    private static string FindVersionFile()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "VERSION")))
        {
            directory = directory.Parent;
        }

        Assert.That(directory, Is.Not.Null, "Could not locate the SignalRouter VERSION file.");
        return Path.Combine(directory!.FullName, "VERSION");
    }
}
