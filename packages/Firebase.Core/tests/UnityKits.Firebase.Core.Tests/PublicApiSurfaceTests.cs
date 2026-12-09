using System;
using NUnit.Framework;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class PublicApiSurfaceTests
    {
        private static readonly Type[] _expectedTypes =
        {
            typeof(DisabledFirebaseCore),
            typeof(FirebaseCore),
            typeof(FirebaseCoreBuilder),
            typeof(FirebaseCoreService),
            typeof(FirebaseCoreStats),
            typeof(FirebaseDependencyStatus),
            typeof(FirebaseInitFailureReason),
            typeof(FirebaseInitResult),
            typeof(FirebaseInitState),
            typeof(IFirebaseBackend),
            typeof(IFirebaseCore),
        };

        [Test]
        public void CoreAssembly_ExportsOnlyExpectedTypes()
        {
            var exported = typeof(IFirebaseCore).Assembly.GetExportedTypes();

            Assert.That(exported, Is.EquivalentTo(_expectedTypes));
        }
    }
}
