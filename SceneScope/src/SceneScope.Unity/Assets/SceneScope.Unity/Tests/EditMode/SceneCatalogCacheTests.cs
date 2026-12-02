using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneCatalogCacheTests
    {
        [TearDown]
        public void TearDown()
        {
            SetStaticField("_builtinScenesByGuid", null);
            SetStaticField("_builtinScenesByPath", null);
            SetStaticField("_addressableAddressesByGuid", null);
            SetStaticField("_addressableAddressesByPath", null);
        }

        static void SetStaticField(string name, object value) => typeof(SceneCatalogCache).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, value);

        [Test]
        public void TryGetBuildSettingsRegistration_GuidTakesPriorityOverPath()
        {
            SetStaticField("_builtinScenesByGuid", new Dictionary<string, SceneCatalogCache.BuildSettingsRegistration> { ["guid-a"] = new SceneCatalogCache.BuildSettingsRegistration(false) });
            SetStaticField("_builtinScenesByPath", new Dictionary<string, SceneCatalogCache.BuildSettingsRegistration> { ["Assets/Scenes/B.unity"] = new SceneCatalogCache.BuildSettingsRegistration(true) });

            Assert.IsTrue(SceneCatalogCache.TryGetBuildSettingsRegistration("guid-a", "Assets/Scenes/B.unity", out var registration));
            Assert.IsFalse(registration.Enabled, "The GUID registration wins over the path registration.");

            Assert.IsTrue(SceneCatalogCache.TryGetBuildSettingsRegistration("missing-guid", "Assets/Scenes/B.unity", out var byPath));
            Assert.IsTrue(byPath.Enabled);

            Assert.IsFalse(SceneCatalogCache.TryGetBuildSettingsRegistration("missing-guid", "Assets/Scenes/Missing.unity", out _));
        }

        [Test]
        public void TryGetAddressableAddress_GuidTakesPriorityOverPath()
        {
            SetStaticField("_addressableAddressesByGuid", new Dictionary<string, string> { ["guid-a"] = "AddressFromGuid" });
            SetStaticField("_addressableAddressesByPath", new Dictionary<string, string> { ["Assets/Scenes/B.unity"] = "AddressFromPath" });

            Assert.IsTrue(SceneCatalogCache.TryGetAddressableAddress("guid-a", "Assets/Scenes/B.unity", out var address));
            Assert.AreEqual("AddressFromGuid", address);

            Assert.IsTrue(SceneCatalogCache.TryGetAddressableAddress("missing-guid", "Assets/Scenes/B.unity", out var byPath));
            Assert.AreEqual("AddressFromPath", byPath);

            Assert.IsFalse(SceneCatalogCache.TryGetAddressableAddress("missing-guid", "Assets/Scenes/Missing.unity", out var missing));
            Assert.IsNull(missing);
        }
    }
}
