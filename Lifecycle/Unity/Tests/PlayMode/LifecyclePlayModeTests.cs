using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Lifecycle.Unity;

namespace UnityKits.Lifecycle.Tests
{
    [TestFixture]
    public sealed class LifecyclePlayModeTests
    {
        private static AppLifecycleBehaviour? FindBehaviour()
        {
            var behaviours = Resources.FindObjectsOfTypeAll<AppLifecycleBehaviour>();
            return behaviours.Length > 0 ? behaviours[0] : null;
        }

        [UnityTest]
        public IEnumerator Bridge_SyncsFocusFromApplication()
        {
            using var lifecycle = new AppLifecycle(initialFocused: !Application.isFocused);
            using var bridge = new UnityAppLifecycleBridge(lifecycle);

            yield return null;

            Assert.That(lifecycle.IsFocused, Is.EqualTo(Application.isFocused));
        }

        [UnityTest]
        public IEnumerator Bridge_ForwardsApplicationPauseAcrossFrames()
        {
            using var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);
            var behaviour = FindBehaviour();
            Assert.That(behaviour, Is.Not.Null);

            yield return null;

            behaviour!.gameObject.SendMessage("OnApplicationPause", true);
            Assert.That(lifecycle.IsPaused, Is.True);

            behaviour.gameObject.SendMessage("OnApplicationPause", false);
            Assert.That(lifecycle.IsPaused, Is.False);
        }

        [UnityTest]
        public IEnumerator Bridge_Dispose_DestroysGameObject()
        {
            using var lifecycle = new AppLifecycle();
            var bridge = new UnityAppLifecycleBridge(lifecycle);

            yield return null;

            bridge.Dispose();

            yield return null;

            Assert.That(FindBehaviour(), Is.Null);
        }
    }
}
