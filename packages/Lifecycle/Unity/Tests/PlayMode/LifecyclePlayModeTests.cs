using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Lifecycle.Tests
{
    [TestFixture]
    public sealed class LifecyclePlayModeTests
    {
        [SetUp]
        public void SetUp()
        {
            UnityAppLifecycleBridge.ResetActiveBridges();
            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            UnityAppLifecycleBridge.ResetActiveBridges();
            yield return null;
            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
        }

        private static AppLifecycleBehaviour[] FindBehaviours() =>
            Resources.FindObjectsOfTypeAll<AppLifecycleBehaviour>();

        private static AppLifecycleBehaviour AssertSingleBehaviour()
        {
            var behaviours = FindBehaviours();
            Assert.That(behaviours.Length, Is.EqualTo(1));
            var behaviour = behaviours[0];
            Assert.That(behaviour, Is.Not.Null);
            return behaviour!;
        }

        [UnityTest]
        public IEnumerator Bridge_SyncsFocusFromApplication()
        {
            using var lifecycle = new AppLifecycle(initialFocused: !Application.isFocused);
            using var bridge = new UnityAppLifecycleBridge(lifecycle);

            yield return null;

            _ = AssertSingleBehaviour();
            Assert.That(lifecycle.IsFocused, Is.EqualTo(Application.isFocused));
        }

        [UnityTest]
        public IEnumerator Bridge_ForwardsApplicationPauseAcrossFrames()
        {
            using var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);
            var behaviour = AssertSingleBehaviour();

            yield return null;

            behaviour.gameObject.SendMessage("OnApplicationPause", true);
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

            _ = AssertSingleBehaviour();

            bridge.Dispose();

            yield return null;

            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator Bridge_Dispose_SameFrameSendMessage_DoesNotChangeIsPaused()
        {
            using var lifecycle = new AppLifecycle();
            var bridge = new UnityAppLifecycleBridge(lifecycle);

            yield return null;

            var behaviour = AssertSingleBehaviour();

            bridge.Dispose();

            // PlayMode では Destroy がフレーム末尾まで遅延されるため、同一フレーム内に届いた OnApplicationPause を遮断できることを検証
            behaviour.gameObject.SendMessage("OnApplicationPause", true);
            Assert.That(lifecycle.IsPaused, Is.False);

            yield return null;

            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
        }
    }
}
