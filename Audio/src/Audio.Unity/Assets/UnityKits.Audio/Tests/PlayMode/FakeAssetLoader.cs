using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityKits.Assets;

namespace UnityKits.Audio.Tests
{
    public sealed class FakeAssetLoader : IAssetLoader
    {
        private readonly List<FakeLease> _leases = new List<FakeLease>();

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

        public UniTask<IAssetLease<T>> AcquireAsync<T>(string address, CancellationToken cancellation = default)
            where T : UnityEngine.Object
        {
            if (typeof(T) != typeof(AudioClip))
                throw new NotSupportedException("FakeAssetLoader only provides AudioClip assets");

            AcquireCount++;
            var lease = new FakeLease(AudioTestTone.Create(440f, 0.5f, address));
            _leases.Add(lease);
            return UniTask.FromResult<IAssetLease<T>>((IAssetLease<T>)(object)lease);
        }

        public void Dispose() { }

        private sealed class FakeLease : IAssetLease<AudioClip>
        {
            private AudioClip? _clip;

            public FakeLease(AudioClip clip)
            {
                _clip = clip;
            }

            public bool Disposed => _clip == null;

            public AudioClip Asset
            {
                get
                {
                    if (_clip is not { } clip)
                        throw new ObjectDisposedException(nameof(FakeLease));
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
