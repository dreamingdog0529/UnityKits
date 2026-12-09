using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Http.Tests
{
    [TestFixture]
    public sealed class VersionSyncTests
    {
        [Test]
        public void AllShippedAssembliesAndUnityPackageMatchSingleVersionSource()
        {
            var repoRoot = FindRepoRoot();
            var versionFile = Path.Combine(repoRoot, "packages", "SignalRouter", "VERSION");
            Assert.That(File.Exists(versionFile), Is.True, "packages/SignalRouter/VERSION must exist.");
            var expectedVersion = File.ReadAllText(versionFile).Trim();
            Assert.That(expectedVersion, Is.Not.Empty);

            var assemblies = new[]
            {
                typeof(SignalHost).Assembly,
                typeof(SignalHttpServer).Assembly,
                typeof(SignalRouterR3Extensions).Assembly,
                typeof(SignalRouterCli).Assembly,
            };

            foreach (var assembly in assemblies)
            {
                var infoVersion = assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                    ?.InformationalVersion
                    ?? string.Empty;
                var plusIndex = infoVersion.IndexOf('+', StringComparison.Ordinal);
                var semVer = plusIndex >= 0 ? infoVersion.Substring(0, plusIndex) : infoVersion;
                Assert.That(
                    semVer,
                    Is.EqualTo(expectedVersion),
                    "Assembly " + assembly.GetName().Name + " version diverged from VERSION."
                );
            }

            var unityPackageJson = Path.Combine(repoRoot, "packages", "SignalRouter", "Unity", "package.json");
            Assert.That(File.Exists(unityPackageJson), Is.True, "Unity UPM package.json must exist.");
            using var document = JsonDocument.Parse(File.ReadAllText(unityPackageJson));
            var unityVersion = document.RootElement.GetProperty("version").GetString();
            Assert.That(
                unityVersion,
                Is.EqualTo(expectedVersion),
                "Unity UPM package.json version diverged from VERSION."
            );
        }

        private static string FindRepoRoot()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current is not null)
            {
                if (File.Exists(Path.Combine(current.FullName, "packages", "SignalRouter", "VERSION")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }

            throw new InvalidOperationException(
                "Could not locate repository root containing packages/SignalRouter/VERSION."
            );
        }
    }
}
