using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class VersionSyncTests
    {
        [Test]
        public void BundledAssemblyVersionMatchesThePackageJsonVersion()
        {
            var packageJson = FindPackageJson();
            var text = File.ReadAllText(packageJson);
            var marker = "\"version\"";
            var index = text.IndexOf(marker, StringComparison.Ordinal);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "package.json carries no version field.");
            var colon = text.IndexOf(':', index + marker.Length);
            var openQuote = text.IndexOf('"', colon);
            var closeQuote = text.IndexOf('"', openQuote + 1);
            var packageVersion = text.Substring(openQuote + 1, closeQuote - openQuote - 1);

            var assemblyVersion = typeof(SignalKernel).Assembly.GetName().Version;
            Assert.That(assemblyVersion, Is.Not.Null);
            var bundled = assemblyVersion.Major + "." + assemblyVersion.Minor + "." + assemblyVersion.Build;
            Assert.That(bundled, Is.EqualTo(packageVersion));
        }

        private static string FindPackageJson()
        {
            var directory = new DirectoryInfo(Application.dataPath);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "Packages", "SignalRouter.Adapter.Unity", "package.json");
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }

            Assert.Fail("Could not locate Packages/SignalRouter.Adapter.Unity/package.json above the Unity project.");
            return null;
        }
    }
}
