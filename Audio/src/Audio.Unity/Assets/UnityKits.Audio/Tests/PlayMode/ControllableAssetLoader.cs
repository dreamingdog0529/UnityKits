using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityKits.Assets;

namespace UnityKits.Audio.Tests
{
    public sealed class ControllableAssetLoader : IAssetLoader
    {
        private readonly Dictionary<string, UniTaskCompletionSource<IAssetLease<AudioClip>>> _pending = new Dictionary<string, UniTaskCompletionSource<IAssetLease<AudioClip>>>();
        private readonly HashSet<string> _failing = new HashSet<string>();
        private readonly List<ControllableLease> _leases = new List<ControllableLease>();

        public int AcquireCount { get; private set; }

        public int ReleasedCount
        {
            get
            {
                var count = 0;
                foreach (var lease in _leases)
                {
                    if (lease.Disposed)
                        count++;
                }
                return count;
            }
        }

        public int LoadedCount => AcquireCount - ReleasedCount;

        public void FailOn(string address)
        {
            _failing.Add(address);
        }

        public void PendOn(string address)
        {
            _pending[address] = new UniTaskCompletionSource<IAssetLease<AudioClip>>();
        }

        public void Complete(string address)
        {
            var completion = _pending[address];
            _pending.Remove(address);
            completion.TrySetResult(MakeLease(address));
        }

        public UniTask<IAssetLease<T>> AcquireAsync<T>(string address, CancellationToken cancellation = default)
            where T : UnityEngine.Object
        {
            if (typeof(T) != typeof(AudioClip))
                throw new NotSupportedException("ControllableAssetLoader only provides AudioClip assets");

            AcquireCount++;
            if (_failing.Contains(address))
            {
                return UniTask.FromException<IAssetLease<T>>(new InvalidOperationException($"Failed to acquire: {address}"));
            }
            if (_pending.TryGetValue(address, out var completion))
            {
                return AwaitCompletion<T>(completion);
            }
            return UniTask.FromResult<IAssetLease<T>>((IAssetLease<T>)(object)MakeLease(address));
        }

        private static async UniTask<IAssetLease<T>> AwaitCompletion<T>(UniTaskCompletionSource<IAssetLease<AudioClip>> completion)
            where T : UnityEngine.Object
        {
            var lease = await completion.Task;
            return (IAssetLease<T>)(object)lease;
        }

        private IAssetLease<AudioClip> MakeLease(string address)
        {
            var lease = new ControllableLease(AudioTestTone.Create(440f, 0.5f, address));
            _leases.Add(lease);
            return lease;
        }

        public void Dispose() { }

        private sealed class ControllableLease : IAssetLease<AudioClip>
        {
            private AudioClip? _clip;

            public ControllableLease(AudioClip clip)
            {
                _clip = clip;
            }

            public bool Disposed => _clip == null;

            public AudioClip Asset
            {
                get
                {
                    if (_clip is not { } clip)
                        throw new ObjectDisposedException(nameof(ControllableLease));
                    return clip;
                }
            }

            public void Dispose()
            {
                if (_clip is { } clip)
                {
                    UnityEngine.Object.Destroy(clip);
                    _clip = null;
                }
            }
        }
    }
}
