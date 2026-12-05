using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Lifecycle.R3;
using UnityKits.Lifecycle.Unity;
using UnityKits.Lifecycle.VContainer;
using VContainer;

namespace UnityKits.Lifecycle.Tests
{
    [TestFixture]
    public sealed class LifecycleEditModeTests
    {
        private static readonly bool[] _expectedPauseReplay = [false, true];

        [Test]
        public void Bridge_SyncsFocusFromApplicationAtConstruction()
        {
            var lifecycle = new AppLifecycle(initialFocused: !Application.isFocused);

            using var bridge = new UnityAppLifecycleBridge(lifecycle);

            Assert.That(lifecycle.IsFocused, Is.EqualTo(Application.isFocused));
        }

        [Test]
        public void Bridge_CreatesHiddenGameObject()
        {
            var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);

            var behaviour = Object.FindAnyObjectByType<AppLifecycleBehaviour>(FindObjectsInactive.Include);

            Assert.That(behaviour, Is.Not.Null);
            Assert.That(behaviour.gameObject.name, Is.EqualTo("UnityKits_AppLifecycleBridge"));
            Assert.That(behaviour.gameObject.hideFlags & HideFlags.HideAndDontSave, Is.EqualTo(HideFlags.HideAndDontSave));
        }

        [Test]
        public void Bridge_ForwardsApplicationPauseToLifecycle()
        {
            var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);
            var behaviour = Object.FindAnyObjectByType<AppLifecycleBehaviour>(FindObjectsInactive.Include);

            behaviour.gameObject.SendMessage("OnApplicationPause", true);
            Assert.That(lifecycle.IsPaused, Is.True);

            behaviour.gameObject.SendMessage("OnApplicationPause", false);
            Assert.That(lifecycle.IsPaused, Is.False);
        }

        [Test]
        public void Bridge_Dispose_DestroysGameObjectAndIsIdempotent()
        {
            var lifecycle = new AppLifecycle();
            var bridge = new UnityAppLifecycleBridge(lifecycle);

            bridge.Dispose();

            Assert.That(Object.FindAnyObjectByType<AppLifecycleBehaviour>(FindObjectsInactive.Include), Is.Null);
            Assert.That(() => bridge.Dispose(), Throws.Nothing);
        }

        [Test]
        public void Bridge_NullLifecycle_ThrowsArgumentNullException()
        {
            Assert.That(() => new UnityAppLifecycleBridge(null!), Throws.ArgumentNullException);
        }

        [Test]
        public void ObserveIsPaused_WorksOnBridgeLifecycle()
        {
            var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);
            var received = new List<bool>();
            using var subscription = lifecycle.ObserveIsPaused().Subscribe(received.Add);

            lifecycle.SetPaused(true);

            Assert.That(received, Is.EqualTo(_expectedPauseReplay));
        }

        [Test]
        public void RegisterLifecycle_ResolvesSingletonAndStartsBridge()
        {
            var builder = new ContainerBuilder();
            builder.RegisterLifecycle();
            var resolver = builder.Build();

            try
            {
                var first = resolver.Resolve<IAppLifecycle>();
                var second = resolver.Resolve<IAppLifecycle>();

                Assert.That(first, Is.TypeOf<AppLifecycle>());
                Assert.That(second, Is.SameAs(first));
                Assert.That(Object.FindAnyObjectByType<AppLifecycleBehaviour>(FindObjectsInactive.Include), Is.Not.Null);
            }
            finally
            {
                resolver.Dispose();
            }

            Assert.That(Object.FindAnyObjectByType<AppLifecycleBehaviour>(FindObjectsInactive.Include), Is.Null);
        }
    }
}
