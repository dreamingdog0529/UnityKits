using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Firebase.Core.VContainer;
using VContainer;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class FirebaseCoreContainerExtensionsTests
    {
        [Test]
        public void RegisterFirebaseCore_NullBuilder_Throws()
        {
            IContainerBuilder builder = null!;

            Assert.Throws<ArgumentNullException>(() => builder.RegisterFirebaseCore());
        }

        [Test]
        public void RegisterNullFirebaseCore_NullBuilder_Throws()
        {
            IContainerBuilder builder = null!;

            Assert.Throws<ArgumentNullException>(() => builder.RegisterNullFirebaseCore());
        }

#if !UNITYKITS_FIREBASECORE_APP
        [Test]
        public async Task RegisterFirebaseCore_WithoutSdk_ResolvesNullInitializer()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCore();
            using var container = builder.Build();

            var initializer = container.Resolve<IFirebaseCoreInitializer>();

            Assert.That(initializer, Is.TypeOf<NullFirebaseCoreInitializer>());
            Assert.That(await initializer.EnsureInitializedAsync().AsTask(), Is.False);
        }
#endif

#if UNITYKITS_FIREBASECORE_APP
        [Test]
        public void RegisterFirebaseCore_WithSdk_ResolvesFirebaseCoreInitializer()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCore();
            using var container = builder.Build();

            Assert.That(container.Resolve<IFirebaseCoreInitializer>(), Is.TypeOf<FirebaseCoreInitializer>());
        }

        [Test]
        public void RegisterFirebaseCore_WithOptions_ResolvesFirebaseCoreInitializer()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCore(new global::Firebase.AppOptions());
            using var container = builder.Build();

            Assert.That(container.Resolve<IFirebaseCoreInitializer>(), Is.TypeOf<FirebaseCoreInitializer>());
        }

        [Test]
        public void RegisterFirebaseCore_WithNullOptions_Throws()
        {
            IContainerBuilder builder = new ContainerBuilder();
            global::Firebase.AppOptions options = null!;

            Assert.Throws<ArgumentNullException>(() => builder.RegisterFirebaseCore(options));
        }
#endif

        [Test]
        public async Task RegisterNullFirebaseCore_ResolvesNullInitializer()
        {
            var builder = new ContainerBuilder();
            builder.RegisterNullFirebaseCore();
            using var container = builder.Build();

            var initializer = container.Resolve<IFirebaseCoreInitializer>();

            Assert.That(initializer, Is.TypeOf<NullFirebaseCoreInitializer>());
            Assert.That(await initializer.EnsureInitializedAsync().AsTask(), Is.False);
        }
    }
}
