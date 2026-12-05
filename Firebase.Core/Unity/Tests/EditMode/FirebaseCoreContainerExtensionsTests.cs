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
