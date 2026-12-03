using System;
using System.IO;
using System.Reflection;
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
