using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
#if UNITYKITS_FIREBASECORE_R3
using R3;
#endif
#if UNITYKITS_FIREBASECORE_DEBUG
using UnityKits.Debug;
using UnityKits.Firebase.Core.Debug;
#endif

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class FirebaseCoreEditModeTests
    {
        [Test]
        public async Task DisabledCore_ReturnsDisabledSynchronously()
        {
            var result = await FirebaseCore.Disabled.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.Disabled));
            Assert.That(FirebaseCore.Disabled.IsReady, Is.False);
        }

        [Test]
        public async Task BackgroundInitialization_CompletesWithoutBlockingCaller()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new TestBackend(gate);
            using var core = FirebaseCore.Create(backend).Build();

            core.StartBackgroundInitialization();
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Initializing));

            gate.SetResult(FirebaseDependencyStatus.Available);
            var ready = await core.WaitUntilReadyAsync();

            Assert.That(ready, Is.True);
            Assert.That(core.IsReady, Is.True);
        }

#if UNITYKITS_FIREBASECORE_R3
        [Test]
        public async Task R3Adapter_ObservesStateTransitions()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            using var core = FirebaseCore.Create(new TestBackend(gate)).Build();
            var states = new List<FirebaseInitState>();

            using var subscription = core.ObserveState().Subscribe(states.Add);
            core.StartBackgroundInitialization();
            gate.SetResult(FirebaseDependencyStatus.Available);
            await core.WaitUntilReadyAsync();

            Assert.That(
                states,
                Is.EqualTo(
                    new[] { FirebaseInitState.NotStarted, FirebaseInitState.Initializing, FirebaseInitState.Ready }
                )
            );
        }
#endif

#if UNITYKITS_FIREBASECORE_DEBUG
        [Test]
        public async Task DebugAdapter_CapturesSnapshot()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            gate.SetResult(FirebaseDependencyStatus.Available);
            using var core = FirebaseCore.Create(new TestBackend(gate)).Build();
            await core.EnsureInitializedAsync();

            var hub = new DebugHub();
            using var binding = core.BindDebug(hub);

            var snapshot = hub.CaptureSection("firebaseCore");
            Assert.That(snapshot, Is.Not.Null);
            Assert.That(snapshot!.Data.HasValue, Is.True);
            Assert.That(snapshot.Data!.Value.GetProperty("isReady").GetBoolean(), Is.True);
            Assert.That(snapshot.Data.Value.GetProperty("state").GetString(), Is.EqualTo("Ready"));
        }
#endif

        private sealed class TestBackend : IFirebaseBackend
        {
            private readonly TaskCompletionSource<FirebaseDependencyStatus> _gate;

            public TestBackend(TaskCompletionSource<FirebaseDependencyStatus> gate)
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
