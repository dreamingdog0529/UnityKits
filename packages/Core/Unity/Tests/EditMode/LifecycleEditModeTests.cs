using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Lifecycle.Tests
{
    [TestFixture]
    public sealed class LifecycleEditModeTests
    {
        [SetUp]
        public void SetUp()
        {
            UnityAppLifecycleBridge.ResetActiveBridges();
            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
        }

        [TearDown]
        public void TearDown()
        {
            UnityAppLifecycleBridge.ResetActiveBridges();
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

        [Test]
        public void Bridge_SyncsFocusFromApplicationAtConstruction()
        {
            using var lifecycle = new AppLifecycle(initialFocused: !Application.isFocused);

            using var bridge = new UnityAppLifecycleBridge(lifecycle);

            Assert.That(lifecycle.IsFocused, Is.EqualTo(Application.isFocused));
            _ = AssertSingleBehaviour();
        }

        [Test]
        public void Bridge_CreatesHiddenGameObject()
        {
            using var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);

            var behaviour = AssertSingleBehaviour();

            Assert.That(behaviour.gameObject.name, Is.EqualTo("UnityKits_AppLifecycleBridge"));
            Assert.That(
                behaviour.gameObject.hideFlags & HideFlags.HideAndDontSave,
                Is.EqualTo(HideFlags.HideAndDontSave)
            );
        }

        [Test]
        public void Bridge_ForwardsApplicationPauseToLifecycle()
        {
            using var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);
            var behaviour = AssertSingleBehaviour();

            behaviour.RelayApplicationPause(true);
            Assert.That(lifecycle.IsPaused, Is.True);

            behaviour.RelayApplicationPause(false);
            Assert.That(lifecycle.IsPaused, Is.False);
        }

        [Test]
        public void Bridge_Dispose_DestroysGameObjectAndIsIdempotent()
        {
            using var lifecycle = new AppLifecycle();
            var bridge = new UnityAppLifecycleBridge(lifecycle);
            _ = AssertSingleBehaviour();

            bridge.Dispose();

            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
            Assert.That(() => bridge.Dispose(), Throws.Nothing);
        }

        [Test]
        public void Bridge_Dispose_DetachesBehaviour_RelayApplicationPauseDoesNotChangeIsPaused()
        {
            using var lifecycle = new AppLifecycle();
            var bridge = new UnityAppLifecycleBridge(lifecycle);
            var behaviour = AssertSingleBehaviour();

            bridge.Dispose();
            Assert.That(FindBehaviours().Length, Is.EqualTo(0));

            behaviour.RelayApplicationPause(true);
            Assert.That(lifecycle.IsPaused, Is.False);
        }

        [Test]
        public void Bridge_ExternalDestroyImmediate_DisposeDoesNotThrow()
        {
            using var lifecycle = new AppLifecycle();
            var bridge = new UnityAppLifecycleBridge(lifecycle);
            var behaviour = AssertSingleBehaviour();

            UnityEngine.Object.DestroyImmediate(behaviour.gameObject);
            Assert.That(FindBehaviours().Length, Is.EqualTo(0));

            Assert.That(() => bridge.Dispose(), Throws.Nothing);
        }

        [Test]
        public void Bridge_ResetActiveBridges_DisposesMultipleBridgesAndLeavesZeroBehaviours()
        {
            using var lifecycle1 = new AppLifecycle();
            using var lifecycle2 = new AppLifecycle();
            var bridge1 = new UnityAppLifecycleBridge(lifecycle1);
            var bridge2 = new UnityAppLifecycleBridge(lifecycle2);

            Assert.That(FindBehaviours().Length, Is.EqualTo(2));

            UnityAppLifecycleBridge.ResetActiveBridges();

            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
            Assert.That(() => bridge1.Dispose(), Throws.Nothing);
            Assert.That(() => bridge2.Dispose(), Throws.Nothing);
        }

        [Test]
        public void Behaviour_Uninitialized_RelayApplicationPause_DoesNotThrow()
        {
            var gameObject = new GameObject("Test_UninitializedAppLifecycleBehaviour")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                var behaviour = gameObject.AddComponent<AppLifecycleBehaviour>();
                Assert.That(behaviour, Is.Not.Null);
                Assert.That(() => behaviour!.RelayApplicationPause(true), Throws.Nothing);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void Bridge_NullLifecycle_ThrowsArgumentNullException()
        {
            Assert.That(() => new UnityAppLifecycleBridge(null!), Throws.ArgumentNullException);
        }

        [Test]
        public void CoreAssembly_ExposesOnlyPublicLifecycleTypes()
        {
            var exportedTypes = typeof(AppLifecycle)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace == "UnityKits.Lifecycle")
                .ToArray();

            Assert.That(
                exportedTypes,
                Is.EquivalentTo(new[] { typeof(IAppLifecycle), typeof(AppLifecycle), typeof(UnityAppLifecycleBridge) })
            );
        }
    }
}
