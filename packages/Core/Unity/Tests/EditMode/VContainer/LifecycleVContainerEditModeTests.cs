using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using VContainer;

namespace UnityKits.Lifecycle.VContainer.Tests.EditMode
{
    [TestFixture]
    public sealed class LifecycleVContainerEditModeTests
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

        [Test]
        public void RegisterLifecycle_ResolvesSingletonAndStartsBridge()
        {
            var configured = false;
            var builder = new ContainerBuilder();
            builder.RegisterLifecycle(_ => configured = true);
            var resolver = builder.Build();

            try
            {
                var first = resolver.Resolve<IAppLifecycle>();
                var second = resolver.Resolve<IAppLifecycle>();

                Assert.That(configured, Is.True);
                Assert.That(first, Is.TypeOf<AppLifecycle>());
                Assert.That(second, Is.SameAs(first));
                Assert.That(FindBehaviours().Length, Is.EqualTo(1));
            }
            finally
            {
                resolver.Dispose();
            }

            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
        }

        [Test]
        public void RegisterLifecycle_WithoutConfigure_ResolvesSameInstanceForConcreteAndInterface()
        {
            var builder = new ContainerBuilder();
            builder.RegisterLifecycle();
            var resolver = builder.Build();

            try
            {
                var asInterface = resolver.Resolve<IAppLifecycle>();
                var asConcrete = resolver.Resolve<AppLifecycle>();

                Assert.That(asConcrete, Is.SameAs(asInterface));
                Assert.That(FindBehaviours().Length, Is.EqualTo(1));
            }
            finally
            {
                resolver.Dispose();
            }

            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
        }

        [Test]
        public void RegisterLifecycle_DisposeResolver_DisposesAppLifecycleAndQuittingTokenThrowsObjectDisposedException()
        {
            var builder = new ContainerBuilder();
            builder.RegisterLifecycle();
            var resolver = builder.Build();

            var lifecycle = resolver.Resolve<AppLifecycle>();
            Assert.That(FindBehaviours().Length, Is.EqualTo(1));

            resolver.Dispose();

            Assert.That(FindBehaviours().Length, Is.EqualTo(0));
            Assert.That(() => lifecycle.QuittingToken, Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public void RegisterLifecycle_NullBuilder_ThrowsArgumentNullException()
        {
            IContainerBuilder builder = null!;

            Assert.That(() => builder.RegisterLifecycle(), Throws.ArgumentNullException);
        }

        [Test]
        public void VContainerAssembly_ExposesOnlyLifecycleVContainerExtensions()
        {
            var exportedTypes = typeof(LifecycleVContainerExtensions)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace == "UnityKits.Lifecycle.VContainer")
                .ToArray();

            Assert.That(exportedTypes, Is.EquivalentTo(new[] { typeof(LifecycleVContainerExtensions) }));
        }
    }
}
