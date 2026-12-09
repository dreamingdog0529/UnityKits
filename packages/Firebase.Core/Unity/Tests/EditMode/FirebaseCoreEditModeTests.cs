using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
#if UNITYKITS_FIREBASECORE_R3
using R3;
#endif
#if UNITYKITS_FIREBASECORE_DEBUG
using System.Text.Json;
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
            var task = FirebaseCore.Disabled.EnsureInitializedAsync();

            Assert.That(task.IsCompletedSuccessfully, Is.True);

            var result = await task;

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

        [Test]
        public void DebugAdapter_NotStarted_CapturesInitialSnapshot()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            using var core = FirebaseCore.Create(new TestBackend(gate)).Build();

            var hub = new DebugHub();
            using var binding = core.BindDebug(hub);

            var snapshot = hub.CaptureSection("firebaseCore");
            Assert.That(snapshot, Is.Not.Null);
            Assert.That(snapshot!.Data.HasValue, Is.True);

            var data = snapshot.Data!.Value;
            Assert.That(data.GetProperty("instanceName").GetString(), Is.EqualTo("default"));
            Assert.That(data.GetProperty("state").GetString(), Is.EqualTo("NotStarted"));
            Assert.That(data.GetProperty("isReady").GetBoolean(), Is.False);
            Assert.That(data.GetProperty("totalRuns").GetInt32(), Is.EqualTo(0));
            Assert.That(data.GetProperty("totalFailures").GetInt32(), Is.EqualTo(0));
            Assert.That(data.GetProperty("lastResult").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }

        [Test]
        public async Task DebugAdapter_Failed_CapturesFailureDetails()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            gate.SetResult(FirebaseDependencyStatus.UnavailableDisabled);
            using var core = FirebaseCore.Create(new TestBackend(gate)).Build();
            await core.EnsureInitializedAsync();

            var hub = new DebugHub();
            using var binding = core.BindDebug(hub, "auth");

            var snapshot = hub.CaptureSection("firebaseCore.auth");
            Assert.That(snapshot, Is.Not.Null);
            Assert.That(snapshot!.Data.HasValue, Is.True);

            var data = snapshot.Data!.Value;
            Assert.That(data.GetProperty("instanceName").GetString(), Is.EqualTo("auth"));
            Assert.That(data.GetProperty("state").GetString(), Is.EqualTo("Failed"));
            Assert.That(data.GetProperty("isReady").GetBoolean(), Is.False);
            Assert.That(data.GetProperty("totalFailures").GetInt32(), Is.EqualTo(1));

            var lastResult = data.GetProperty("lastResult");
            Assert.That(lastResult.ValueKind, Is.EqualTo(JsonValueKind.Object));
            Assert.That(lastResult.GetProperty("isSuccess").GetBoolean(), Is.False);
            Assert.That(lastResult.GetProperty("dependencyStatus").GetString(), Is.EqualTo("UnavailableDisabled"));
            Assert.That(lastResult.GetProperty("failureReason").GetString(), Is.EqualTo("DependencyUnavailable"));
            Assert.That(lastResult.GetProperty("errorMessage").GetString(), Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void DebugAdapter_Dispose_UnregistersSection()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            using var core = FirebaseCore.Create(new TestBackend(gate)).Build();

            var hub = new DebugHub();
            var binding = core.BindDebug(hub);
            Assert.That(hub.CaptureSection("firebaseCore"), Is.Not.Null);

            binding.Dispose();
            Assert.That(hub.CaptureSection("firebaseCore"), Is.Null);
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
