using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class UnityConnectionFilePathTests
    {
        private string _previousOverride;

        [SetUp]
        public void SetUp()
        {
            _previousOverride = Environment.GetEnvironmentVariable(UnityConnectionFilePath.EnvironmentVariableName);
        }

        [TearDown]
        public void TearDown()
        {
            Environment.SetEnvironmentVariable(UnityConnectionFilePath.EnvironmentVariableName, _previousOverride);
        }

        [Test]
        public void EditorDefaultIsTheProjectRootSignalRouterDirectory()
        {
            Environment.SetEnvironmentVariable(UnityConnectionFilePath.EnvironmentVariableName, null);
            Assert.That(Application.isEditor, Is.True, "These EditMode tests run inside the editor.");

            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var expected = Path.Combine(projectRoot, ".signalrouter", "connection.json");
            Assert.That(UnityConnectionFilePath.ResolveDefault(), Is.EqualTo(expected));
        }

        [Test]
        public void EnvironmentVariableOverridesTheDefault()
        {
            var custom = Path.Combine(Path.GetTempPath(), "custom-connection.json");
            Environment.SetEnvironmentVariable(UnityConnectionFilePath.EnvironmentVariableName, custom);

            Assert.That(UnityConnectionFilePath.ResolveDefault(), Is.EqualTo(Path.GetFullPath(custom)));
            Assert.That(UnityConnectionFilePath.CreateOptions().ConnectionFilePath, Is.EqualTo(Path.GetFullPath(custom)));
        }
    }
}
