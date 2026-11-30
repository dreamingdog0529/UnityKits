using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;

namespace SignalRouter.ApiSurface.Tests;

[TestFixture]
public sealed class ApiSurfaceSnapshotTests
{
    private static readonly string[] _assemblyNames =
    {
        "SignalRouter.AdapterSdk",
        "SignalRouter.Codec.CanonicalState",
        "SignalRouter.Codec.Recording",
        "SignalRouter.Comparison",
        "SignalRouter.Recording",
        "SignalRouter.Replay",
        "SignalRouter.Contracts",
        "SignalRouter.Kernel",
        "SignalRouter.ReferenceAdapter",
        "SignalRouter.Tck",
    };

    [TestCaseSource(nameof(_assemblyNames))]
    public void TheExportedSurfaceMatchesTheBaseline(string assemblyName)
    {
        var assembly = Assembly.Load(assemblyName);
        var rendered = ApiSurfaceRenderer.Render(assembly);
        var baselinePath = Path.Combine(BaselineDirectory(), assemblyName + ".txt");

        if (Environment.GetEnvironmentVariable("SIGNALROUTER_API_BASELINE_REGENERATE") == "1")
        {
            File.WriteAllText(baselinePath, rendered);
            Assert.Pass($"Baseline regenerated at {baselinePath}; review and commit the diff.");
        }

        Assert.That(
            File.Exists(baselinePath),
            Is.True,
            $"Missing baseline {baselinePath}. Regenerate with SIGNALROUTER_API_BASELINE_REGENERATE=1."
        );
        var baseline = File.ReadAllText(baselinePath).Replace("\r\n", "\n");
        Assert.That(
            rendered,
            Is.EqualTo(baseline),
            $"The exported surface of {assemblyName} changed. If the change is an approved break, "
                + "regenerate the baseline with SIGNALROUTER_API_BASELINE_REGENERATE=1 and commit the diff "
                + "alongside the approving review; otherwise revert the surface change."
        );
    }

    private static string BaselineDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (
            directory != null && !File.Exists(Path.Combine(directory.FullName, "SignalRouter.slnx"))
        )
        {
            directory = directory.Parent;
        }

        Assert.That(
            directory,
            Is.Not.Null,
            "Could not locate the repository root from the test base directory."
        );
        var baselines = Path.Combine(
            directory!.FullName,
            "tests",
            "SignalRouter.ApiSurface.Tests",
            "Baselines"
        );
        Directory.CreateDirectory(baselines);
        return baselines;
    }
}
