using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Core.Tests
{
    internal sealed class FakeFirebaseBackend : IFirebaseBackend
    {
        private int _checkCallCount;
        private int _createAppCallCount;

        public Func<int, CancellationToken, ValueTask<FirebaseDependencyStatus>>? OnCheckDependencies { get; set; }

        public Func<int, CancellationToken, ValueTask<bool>>? OnEnsureAppCreated { get; set; }

        public int CheckCallCount => Volatile.Read(ref _checkCallCount);

        public int CreateAppCallCount => Volatile.Read(ref _createAppCallCount);

        public ValueTask<FirebaseDependencyStatus> CheckAndFixDependenciesAsync(
            CancellationToken cancellationToken = default
        )
        {
            var callIndex = Interlocked.Increment(ref _checkCallCount);
            if (OnCheckDependencies is not null)
            {
                return OnCheckDependencies(callIndex, cancellationToken);
            }

            return new ValueTask<FirebaseDependencyStatus>(FirebaseDependencyStatus.Available);
        }

        public ValueTask<bool> EnsureAppCreatedAsync(CancellationToken cancellationToken = default)
        {
            var callIndex = Interlocked.Increment(ref _createAppCallCount);
            if (OnEnsureAppCreated is not null)
            {
                return OnEnsureAppCreated(callIndex, cancellationToken);
            }

            return new ValueTask<bool>(true);
        }
    }
}
