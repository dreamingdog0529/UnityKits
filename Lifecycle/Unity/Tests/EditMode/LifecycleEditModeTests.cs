using System.Collections.Generic;
using NUnit.Framework;
using R3;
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
        private static readonly bool[] _expectedPauseReplay = { false, true };

        private static AppLifecycleBehaviour? FindBehaviour()
        {
            var behaviours = Resources.FindObjectsOfTypeAll<AppLifecycleBehaviour>();
            return behaviours.Length > 0 ? behaviours[0] : null;
        }

        [Test]
        public void Bridge_SyncsFocusFromApplicationAtConstruction()
        {
            using var lifecycle = new AppLifecycle(initialFocused: !Application.isFocused);

            using var bridge = new UnityAppLifecycleBridge(lifecycle);

            Assert.That(lifecycle.IsFocused, Is.EqualTo(Application.isFocused));
        }

        [Test]
        public void Bridge_CreatesHiddenGameObject()
        {
            using var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);

            var behaviour = FindBehaviour();

            Assert.That(behaviour, Is.Not.Null);
            Assert.That(behaviour!.gameObject.name, Is.EqualTo("UnityKits_AppLifecycleBridge"));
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
            var behaviour = FindBehaviour();
            Assert.That(behaviour, Is.Not.Null);

            behaviour!.RelayApplicationPause(true);
            Assert.That(lifecycle.IsPaused, Is.True);

            behaviour.RelayApplicationPause(false);
            Assert.That(lifecycle.IsPaused, Is.False);
        }

        [Test]
        public void Bridge_Dispose_DestroysGameObjectAndIsIdempotent()
        {
            using var lifecycle = new AppLifecycle();
            var bridge = new UnityAppLifecycleBridge(lifecycle);

            bridge.Dispose();

            Assert.That(FindBehaviour(), Is.Null);
            Assert.That(() => bridge.Dispose(), Throws.Nothing);
        }

        [Test]
        public void Bridge_NullLifecycle_ThrowsArgumentNullException()
        {
            Assert.That(() => new UnityAppLifecycleBridge(null!), Throws.ArgumentNullException);
        }

        [Test]
        public void ObserveIsPausedAndLowMemory_WorkOnBridgeLifecycle()
        {
            using var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);
            var received = new List<bool>();
            var lowMemoryCount = 0;
            using var pauseSub = lifecycle.ObserveIsPaused().Subscribe(received.Add);
            using var lowMemSub = lifecycle.ObserveLowMemory().Subscribe(_ => lowMemoryCount++);

            lifecycle.SetPaused(true).NotifyLowMemory();

            Assert.That(received, Is.EqualTo(_expectedPauseReplay));
            Assert.That(lowMemoryCount, Is.EqualTo(1));
        }

        [Test]
        public void RegisterLifecycle_ResolvesSingletonAndStartsBridge()
        {
            var configured = false;
            var builder = new ContainerBuilder();
            builder.RegisterLifecycle().Configure(_ => configured = true);
            var resolver = builder.Build();

            try
            {
                var first = resolver.Resolve<IAppLifecycle>();
                var second = resolver.Resolve<IAppLifecycle>();

                Assert.That(configured, Is.True);
                Assert.That(first, Is.TypeOf<AppLifecycle>());
                Assert.That(second, Is.SameAs(first));
                Assert.That(FindBehaviour(), Is.Not.Null);
            }
            finally
            {
                resolver.Dispose();
            }

            Assert.That(FindBehaviour(), Is.Null);
        }

        [Test]
        public void RegisterLifecycle_ConfigureNull_ThrowsArgumentNullException()
        {
            var builder = new ContainerBuilder();
            var registration = builder.RegisterLifecycle();

            Assert.That(() => registration.Configure(null!), Throws.ArgumentNullException);
        }
    }
}
