using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.AssetLoading.Tests
{
    public sealed class TestAsset
    {
        public TestAsset(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public bool IsDestroyed { get; set; }
    }

    public sealed class OtherTestAsset
    {
        public OtherTestAsset(string name)
        {
            Name = name;
        }

        public string Name { get; }
    }

    public sealed class FakeAssetBackend : IAssetBackend
    {
        private readonly object _gate = new();
        private readonly Dictionary<(string Address, Type Type), int> _loadCounts = new();
        private readonly HashSet<string> _failOnLoad = new(StringComparer.Ordinal);
        private readonly HashSet<string> _throwOnRelease = new(StringComparer.Ordinal);
        private readonly List<object> _releasedAssets = new();
        private TaskCompletionSource<bool>? _nextLoadFinishedSignal;
        private TaskCompletionSource<bool>? _nextReleaseSignal;

        public IReadOnlyList<object> ReleasedAssets => _releasedAssets;

        public int ReleaseInvocationCount { get; private set; }

        public TaskCompletionSource<bool>? NextLoadGate { get; set; }

        public bool IgnoreCancellation { get; set; }

        public bool ReturnDefaultLoadedAsset { get; set; }

        public bool ReturnDestroyedAsset { get; set; }

        public CancellationToken LastCancellationToken { get; private set; }

        public Task PrepareLoadFinishedSignal()
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _nextLoadFinishedSignal = tcs;
            return tcs.Task;
        }

        public Task PrepareReleaseSignal()
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _nextReleaseSignal = tcs;
            return tcs.Task;
        }

        public int LoadCount<T>(string address)
        {
            lock (_gate)
            {
                return _loadCounts.TryGetValue((address, typeof(T)), out var count) ? count : 0;
            }
        }

        public void FailOnLoad(string address) => _failOnLoad.Add(address);

        public void ClearFailOnLoad(string address) => _failOnLoad.Remove(address);

        public void ThrowOnRelease(string address) => _throwOnRelease.Add(address);

        public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : class
        {
            LastCancellationToken = cancellationToken;
            var key = (address, typeof(T));
            lock (_gate)
            {
                _loadCounts[key] = _loadCounts.TryGetValue(key, out var count) ? count + 1 : 1;
            }

            var gate = NextLoadGate;
            NextLoadGate = null;
            var finishedSignal = _nextLoadFinishedSignal;
            _nextLoadFinishedSignal = null;

            if (gate is not null)
            {
                return LoadWithGateAsync<T>(address, gate, finishedSignal, cancellationToken);
            }

            try
            {
                return new ValueTask<LoadedAsset<T>>(CreateResult<T>(address, cancellationToken));
            }
            finally
            {
                finishedSignal?.TrySetResult(true);
            }
        }

        private async ValueTask<LoadedAsset<T>> LoadWithGateAsync<T>(
            string address,
            TaskCompletionSource<bool> gate,
            TaskCompletionSource<bool>? finishedSignal,
            CancellationToken cancellationToken
        )
            where T : class
        {
            try
            {
                await gate.Task.ConfigureAwait(false);
                return CreateResult<T>(address, cancellationToken);
            }
            finally
            {
                finishedSignal?.TrySetResult(true);
            }
        }

        private LoadedAsset<T> CreateResult<T>(string address, CancellationToken cancellationToken)
            where T : class
        {
            if (!IgnoreCancellation)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (_failOnLoad.Contains(address))
            {
                throw new InvalidOperationException($"Injected failure for '{address}'.");
            }

            if (ReturnDefaultLoadedAsset)
            {
                return default;
            }

            object instance;
            if (typeof(T) == typeof(TestAsset))
            {
                var asset = new TestAsset(address);
                if (ReturnDestroyedAsset)
                {
                    asset.IsDestroyed = true;
                }

                instance = asset;
            }
            else if (typeof(T) == typeof(OtherTestAsset))
            {
                instance = new OtherTestAsset(address);
            }
            else
            {
                instance = Activator.CreateInstance<T>();
            }

            var typed = (T)instance;
            return new LoadedAsset<T>(typed, () =>
            {
                lock (_gate)
                {
                    ReleaseInvocationCount++;
                    _releasedAssets.Add(typed);
                }

                var signal = Interlocked.Exchange(ref _nextReleaseSignal, null);
                signal?.TrySetResult(true);

                if (_throwOnRelease.Contains(address))
                {
                    throw new InvalidOperationException($"Injected release failure for '{address}'.");
                }
            });
        }
    }
}
