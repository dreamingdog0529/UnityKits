using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.Firebase.Core.R3.Tests
{
    public sealed class FirebaseCoreR3ExtensionsTests
    {
        private static readonly bool[] _expectedReadySequence = { false, true };

        [Test]
        public async Task ObserveState_AndObserveIsReady_EmitTransitionsWithReplay()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new DelegateBackend(
                () => new ValueTask<FirebaseDependencyStatus>(gate.Task),
                () => new ValueTask<bool>(true)
            );

            using var core = FirebaseCore.Create(backend).Build();
            var states = new List<FirebaseInitState>();
            var readyFlags = new List<bool>();
            var initializedEvents = new List<FirebaseInitResult>();

            using var s1 = core.ObserveState().Subscribe(states.Add);
            using var s2 = core.ObserveIsReady().Subscribe(readyFlags.Add);
            using var s3 = core.ObserveInitialized().Subscribe(initializedEvents.Add);

            core.StartBackgroundInitialization();
            gate.SetResult(FirebaseDependencyStatus.Available);
            await core.EnsureInitializedAsync();

            Assert.That(
                states,
                Is.EqualTo(
                    new[] { FirebaseInitState.NotStarted, FirebaseInitState.Initializing, FirebaseInitState.Ready }
                )
            );
            Assert.That(readyFlags, Is.EqualTo(_expectedReadySequence));
            Assert.That(initializedEvents.Count, Is.EqualTo(1));
            Assert.That(initializedEvents[0].IsSuccess, Is.True);
        }

        [Test]
        public async Task ObserveInitializationFailed_EmitsOnFailure_AndStatsReplays()
        {
            var backend = new DelegateBackend(
                () => new ValueTask<FirebaseDependencyStatus>(FirebaseDependencyStatus.UnavailableDisabled),
                () => new ValueTask<bool>(true)
            );

            using var core = FirebaseCore.Create(backend).Build();
            var failures = new List<FirebaseInitResult>();
            var stats = new List<FirebaseCoreStats>();

            using var s1 = core.ObserveInitializationFailed().Subscribe(failures.Add);
            using var s2 = core.ObserveStats(replayCurrent: true).Subscribe(stats.Add);

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(failures.Count, Is.EqualTo(1));
            Assert.That(failures[0].FailureReason, Is.EqualTo(FirebaseInitFailureReason.DependencyUnavailable));
            Assert.That(stats.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(stats[^1].TotalFailures, Is.EqualTo(1));
        }

        [Test]
        public async Task ObserveWithoutReplay_DoesNotEmitInitialValue_AndUnsubscribesOnDispose()
        {
            var backend = new DelegateBackend(
                () => new ValueTask<FirebaseDependencyStatus>(FirebaseDependencyStatus.Available),
                () => new ValueTask<bool>(true)
            );

            using var core = FirebaseCore.Create(backend).Build();
            var states = new List<FirebaseInitState>();

            var subscription = core.ObserveState(replayCurrent: false).Subscribe(states.Add);
            Assert.That(states, Is.Empty);

            subscription.Dispose();
            await core.EnsureInitializedAsync();
            Assert.That(states, Is.Empty);
        }

        [Test]
        public void NullCore_ThrowsArgumentNullException()
        {
            IFirebaseCore core = null!;
            Assert.Throws<ArgumentNullException>(() => core.ObserveState());
            Assert.Throws<ArgumentNullException>(() => core.ObserveIsReady());
            Assert.Throws<ArgumentNullException>(() => core.ObserveStats());
            Assert.Throws<ArgumentNullException>(() => core.ObserveInitialized());
            Assert.Throws<ArgumentNullException>(() => core.ObserveInitializationFailed());
        }

        private sealed class DelegateBackend : IFirebaseBackend
        {
            private readonly Func<ValueTask<FirebaseDependencyStatus>> _check;
            private readonly Func<ValueTask<bool>> _create;

            public DelegateBackend(Func<ValueTask<FirebaseDependencyStatus>> check, Func<ValueTask<bool>> create)
            {
                _check = check;
                _create = create;
            }

            public ValueTask<FirebaseDependencyStatus> CheckAndFixDependenciesAsync(
                CancellationToken cancellationToken = default
            ) => _check();

            public ValueTask<bool> EnsureAppCreatedAsync(CancellationToken cancellationToken = default) => _create();
        }
    }
}
