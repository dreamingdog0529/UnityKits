using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class NullFirebaseCoreInitializerTests
    {
        [Test]
        public async Task EnsureInitializedAsync_ReturnsFalse()
        {
            IFirebaseCoreInitializer initializer = NullFirebaseCoreInitializer.Instance;

            bool initialized = await initializer.EnsureInitializedAsync().AsTask();

            Assert.That(initialized, Is.False);
        }

        [Test]
        public async Task EnsureInitializedAsync_CalledRepeatedly_ReturnsFalseEveryTime()
        {
            IFirebaseCoreInitializer initializer = NullFirebaseCoreInitializer.Instance;

            Assert.That(await initializer.EnsureInitializedAsync().AsTask(), Is.False);
            Assert.That(await initializer.EnsureInitializedAsync().AsTask(), Is.False);
        }

        [Test]
        public void Instance_IsSingleton()
        {
            Assert.That(NullFirebaseCoreInitializer.Instance, Is.SameAs(NullFirebaseCoreInitializer.Instance));
        }
    }
}
