using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Firebase.Core.VContainer;
using VContainer;
using VContainer.Unity;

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

        [Test]
        public void RegistrationBuilder_InvalidArguments_Throw()
        {
            var builder = new ContainerBuilder();
            var reg = builder.RegisterFirebaseCore();

            Assert.Throws<ArgumentNullException>(() => reg.WithBackend((IFirebaseBackend)null!));
            Assert.Throws<ArgumentNullException>(() => reg.WithBackend((Func<IObjectResolver, IFirebaseBackend>)null!));
            Assert.Throws<ArgumentOutOfRangeException>(() => reg.WithMaxRetryAttempts(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => reg.WithRetryDelay(TimeSpan.FromMilliseconds(-1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => reg.WithTimeout(TimeSpan.Zero));
            Assert.Throws<ArgumentNullException>(() => reg.Configure(null!));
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
        public async Task RegisterFirebaseCore_WithCustomBackend_AutoStartsOnEntryPointStart()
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
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.NotStarted));

            foreach (var startable in container.Resolve<IEnumerable<IStartable>>())
            {
                startable.Start();
            }

            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Initializing));

            gate.SetResult(FirebaseDependencyStatus.Available);
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(core.IsReady, Is.True);
        }

        [Test]
        public void RegisterFirebaseCore_AutoStartFalse_RemainsNotStartedAfterStart()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new StubBackend(gate);

            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCore().WithBackend(backend).AutoStart(false);

            using var container = builder.Build();
            var core = container.Resolve<IFirebaseCore>();

            foreach (var startable in container.Resolve<IEnumerable<IStartable>>())
            {
                startable.Start();
            }

            Assert.That(core.State, Is.EqualTo(FirebaseInitState.NotStarted));
            Assert.That(core.IsReady, Is.False);
        }

        [Test]
        public async Task RegisterFirebaseCore_WithRetryOptions_RetriesAndSucceeds()
        {
            var backend = new FlakyBackend(failuresBeforeSuccess: 2);

            var builder = new ContainerBuilder();
            builder
                .RegisterFirebaseCore()
                .WithBackend(backend)
                .WithMaxRetryAttempts(3)
                .WithRetryDelay(TimeSpan.Zero)
                .AutoStart(false);

            using var container = builder.Build();
            var core = container.Resolve<IFirebaseCore>();

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Attempts, Is.EqualTo(3));
            Assert.That(backend.Attempts, Is.EqualTo(3));
            Assert.That(core.IsReady, Is.True);
        }

        [Test]
        public async Task RegisterFirebaseCore_WithTimeout_FailsWithTimedOut()
        {
            var backend = new HangingBackend();

            var builder = new ContainerBuilder();
            builder
                .RegisterFirebaseCore()
                .WithBackend(backend)
                .WithMaxRetryAttempts(1)
                .WithTimeout(TimeSpan.FromMilliseconds(50))
                .AutoStart(false);

            using var container = builder.Build();
            var core = container.Resolve<IFirebaseCore>();

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.TimedOut));
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Failed));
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

        private sealed class FlakyBackend : IFirebaseBackend
        {
            private readonly int _failuresBeforeSuccess;

            public FlakyBackend(int failuresBeforeSuccess)
            {
                _failuresBeforeSuccess = failuresBeforeSuccess;
            }

            public int Attempts { get; private set; }

            public ValueTask<FirebaseDependencyStatus> CheckAndFixDependenciesAsync(
                CancellationToken cancellationToken = default
            )
            {
                Attempts++;
                if (Attempts <= _failuresBeforeSuccess)
                {
                    throw new InvalidOperationException($"Transient failure #{Attempts}");
                }

                return new ValueTask<FirebaseDependencyStatus>(FirebaseDependencyStatus.Available);
            }

            public ValueTask<bool> EnsureAppCreatedAsync(CancellationToken cancellationToken = default) => new(true);
        }

        private sealed class HangingBackend : IFirebaseBackend
        {
            public async ValueTask<FirebaseDependencyStatus> CheckAndFixDependenciesAsync(
                CancellationToken cancellationToken = default
            )
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return FirebaseDependencyStatus.Available;
            }

            public ValueTask<bool> EnsureAppCreatedAsync(CancellationToken cancellationToken = default) => new(true);
        }
    }
}
