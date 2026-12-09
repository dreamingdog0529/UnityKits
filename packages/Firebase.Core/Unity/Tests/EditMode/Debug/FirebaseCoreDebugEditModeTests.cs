#if UNITYKITS_FIREBASECORE_DEBUG
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;
using UnityKits.Firebase.Core.Debug;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class FirebaseCoreDebugEditModeTests
    {
        [Test]
        public async Task DebugAdapter_CapturesSnapshot()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            gate.SetResult(FirebaseDependencyStatus.Available);
            using var core = FirebaseCore.Create(new TestBackend(gate)).Build();
            await core.EnsureInitializedAsync();

            using var hub = SignalHost.Create().Build();
            using var binding = core.BindDebug(hub);

            hub.TryGetSection("firebaseCore", out var snapshot);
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

            using var hub = SignalHost.Create().Build();
            using var binding = core.BindDebug(hub);

            hub.TryGetSection("firebaseCore", out var snapshot);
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

            using var hub = SignalHost.Create().Build();
            using var binding = core.BindDebug(hub, "auth");

            hub.TryGetSection("firebaseCore.auth", out var snapshot);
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

            using var hub = SignalHost.Create().Build();
            var binding = core.BindDebug(hub);
            Assert.That(hub.TryGetSection("firebaseCore", out _), Is.True);

            binding.Dispose();
            Assert.That(hub.TryGetSection("firebaseCore", out _), Is.False);
        }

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
#endif
