using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Firebase.Core.VContainer;
using VContainer;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class FirebaseCoreVContainerTests
    {
        [Test]
        public void RegisterFirebaseCore_NullBuilder_Throws()
        {
            IContainerBuilder builder = null!;

            Assert.Throws<ArgumentNullException>(() => builder.RegisterFirebaseCore());
        }

        [Test]
        public void RegisterDisabledFirebaseCore_NullBuilder_Throws()
        {
            IContainerBuilder builder = null!;

            Assert.Throws<ArgumentNullException>(() => builder.RegisterDisabledFirebaseCore());
        }

#if !UNITYKITS_FIREBASECORE_APP
        [Test]
        public async Task RegisterFirebaseCore_WithoutSdk_FallsBackToDisabledCore()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCore();
            using var container = builder.Build();

            var core = container.Resolve<IFirebaseCore>();

            Assert.That(core, Is.SameAs(FirebaseCore.Disabled));
            Assert.That(await core.WaitUntilReadyAsync(), Is.False);
        }
#endif

        [Test]
        public async Task RegisterFirebaseCore_WithCustomBackend_AutoStartsInBackground()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new StubBackend(gate);

            var builder = new ContainerBuilder();
            builder
                .RegisterFirebaseCore()
                .WithBackend(backend)
                .WithMaxRetryAttempts(3)
                .WithRetryDelay(TimeSpan.FromMilliseconds(10))
                .WithTimeout(TimeSpan.FromSeconds(5))
                .AutoStart(true);

            using var container = builder.Build();
            var core = container.Resolve<IFirebaseCore>();

            Assert.That(core, Is.TypeOf<FirebaseCoreService>());
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Initializing));

            gate.SetResult(FirebaseDependencyStatus.Available);
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(core.IsReady, Is.True);
        }

        [Test]
        public async Task RegisterFirebaseCore_WithDisabled_ResolvesDisabledCore()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCore().WithDisabled();
            using var container = builder.Build();

            var core = container.Resolve<IFirebaseCore>();

            Assert.That(core, Is.SameAs(FirebaseCore.Disabled));
            Assert.That(await core.WaitUntilReadyAsync(), Is.False);
        }

        [Test]
        public async Task RegisterDisabledFirebaseCore_ResolvesDisabledCore()
        {
            var builder = new ContainerBuilder();
            builder.RegisterDisabledFirebaseCore();
            using var container = builder.Build();

            var core = container.Resolve<IFirebaseCore>();

            Assert.That(core, Is.SameAs(FirebaseCore.Disabled));
            Assert.That(await core.WaitUntilReadyAsync(), Is.False);
        }

        private sealed class StubBackend : IFirebaseBackend
        {
            private readonly TaskCompletionSource<FirebaseDependencyStatus> _gate;

            public StubBackend(TaskCompletionSource<FirebaseDependencyStatus> gate)
            {
                _gate = gate;
            }

            public ValueTask<FirebaseDependencyStatus> CheckAndFixDependenciesAsync(
                CancellationToken cancellationToken = default
            ) => new(_gate.Task);

            public ValueTask<bool> EnsureAppCreatedAsync(CancellationToken cancellationToken = default) => new(true);
        }
    }
}
