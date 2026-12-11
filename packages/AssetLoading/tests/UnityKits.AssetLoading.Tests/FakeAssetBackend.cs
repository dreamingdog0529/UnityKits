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
        private readonly Dictionary<string, TaskCompletionSource<bool>> _loadGatesByAddress = new(
            StringComparer.Ordinal
        );
        private readonly HashSet<string> _failOnLoad = new(StringComparer.Ordinal);
        private readonly HashSet<string> _throwOnRelease = new(StringComparer.Ordinal);
        private readonly List<object> _releasedAssets = new();
        private int _releaseInvocationCount;
        private TaskCompletionSource<bool>? _nextLoadGate;
        private bool _ignoreCancellation;
        private bool _returnDefaultLoadedAsset;
        private bool _returnDestroyedAsset;
        private CancellationToken _lastCancellationToken;
        private Action<CancellationToken>? _onLoadToken;
        private TaskCompletionSource<bool>? _nextLoadFinishedSignal;
        private TaskCompletionSource<bool>? _nextReleaseSignal;

        public IReadOnlyList<object> ReleasedAssets
        {
            get
            {
                lock (_gate)
                {
                    return _releasedAssets.ToArray();
                }
            }
        }

        public int ReleaseInvocationCount
        {
            get
            {
                lock (_gate)
                {
                    return _releaseInvocationCount;
                }
            }
        }

        public TaskCompletionSource<bool>? NextLoadGate
        {
            get
            {
                lock (_gate)
                {
                    return _nextLoadGate;
                }
            }
            set
            {
                lock (_gate)
                {
                    _nextLoadGate = value;
                }
            }
        }

        public bool IgnoreCancellation
        {
            get
            {
                lock (_gate)
                {
                    return _ignoreCancellation;
                }
            }
            set
            {
                lock (_gate)
                {
                    _ignoreCancellation = value;
                }
            }
        }

        public bool ReturnDefaultLoadedAsset
        {
            get
            {
                lock (_gate)
                {
                    return _returnDefaultLoadedAsset;
                }
            }
            set
            {
                lock (_gate)
                {
                    _returnDefaultLoadedAsset = value;
                }
            }
        }

        public bool ReturnDestroyedAsset
        {
            get
            {
                lock (_gate)
                {
                    return _returnDestroyedAsset;
                }
            }
            set
            {
                lock (_gate)
                {
                    _returnDestroyedAsset = value;
                }
            }
        }

        public CancellationToken LastCancellationToken
        {
            get
            {
                lock (_gate)
                {
                    return _lastCancellationToken;
                }
            }
        }

        public Action<CancellationToken>? OnLoadToken
        {
            get
            {
                lock (_gate)
                {
                    return _onLoadToken;
                }
            }
            set
            {
                lock (_gate)
                {
                    _onLoadToken = value;
                }
            }
        }

        public void SetLoadGate(string address, TaskCompletionSource<bool> gate)
        {
            lock (_gate)
            {
                _loadGatesByAddress[address] = gate;
            }
        }

        public Task PrepareLoadFinishedSignal()
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _nextLoadFinishedSignal = tcs;
            }

            return tcs.Task;
        }

        public Task PrepareReleaseSignal()
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _nextReleaseSignal = tcs;
            }

            return tcs.Task;
        }

        public int LoadCount<T>(string address)
        {
            lock (_gate)
            {
                return _loadCounts.TryGetValue((address, typeof(T)), out var count) ? count : 0;
            }
        }

        public void FailOnLoad(string address)
        {
            lock (_gate)
            {
                _failOnLoad.Add(address);
            }
        }

        public void ClearFailOnLoad(string address)
        {
            lock (_gate)
            {
                _failOnLoad.Remove(address);
            }
        }

        public void ThrowOnRelease(string address)
        {
            lock (_gate)
            {
                _throwOnRelease.Add(address);
            }
        }

        public void ClearThrowOnRelease(string address)
        {
            lock (_gate)
            {
                _throwOnRelease.Remove(address);
            }
        }

        public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : class
        {
            TaskCompletionSource<bool>? gate;
            TaskCompletionSource<bool>? finishedSignal;
            Action<CancellationToken>? onLoadToken;
            var key = (address, typeof(T));

            lock (_gate)
            {
                _lastCancellationToken = cancellationToken;
                _loadCounts[key] = _loadCounts.TryGetValue(key, out var count) ? count + 1 : 1;

                if (_loadGatesByAddress.TryGetValue(address, out var addressGate))
                {
                    _loadGatesByAddress.Remove(address);
                    gate = addressGate;
                }
                else
                {
                    gate = _nextLoadGate;
                    _nextLoadGate = null;
                }

                finishedSignal = _nextLoadFinishedSignal;
                _nextLoadFinishedSignal = null;
                onLoadToken = _onLoadToken;
            }

            onLoadToken?.Invoke(cancellationToken);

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
            bool ignoreCancellation;
            bool shouldFail;
            bool returnDefault;
            bool returnDestroyed;

            lock (_gate)
            {
                ignoreCancellation = _ignoreCancellation;
                shouldFail = _failOnLoad.Contains(address);
                returnDefault = _returnDefaultLoadedAsset;
                returnDestroyed = _returnDestroyedAsset;
            }

            if (!ignoreCancellation)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (shouldFail)
            {
                throw new InvalidOperationException($"Injected failure for '{address}'.");
            }

            if (returnDefault)
            {
                return default;
            }

            object instance;
            if (typeof(T) == typeof(TestAsset))
            {
                var asset = new TestAsset(address);
                if (returnDestroyed)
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
                TaskCompletionSource<bool>? signal;
                bool shouldThrow;
                lock (_gate)
                {
                    _releaseInvocationCount++;
                    _releasedAssets.Add(typed);
                    signal = _nextReleaseSignal;
                    _nextReleaseSignal = null;
                    shouldThrow = _throwOnRelease.Contains(address);
                }

                signal?.TrySetResult(true);

                if (shouldThrow)
                {
                    throw new InvalidOperationException($"Injected release failure for '{address}'.");
                }
            });
        }
    }
}
