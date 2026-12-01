#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Audio.Tests
{
    /// <summary>
    /// アドレスごとにテストトーンのクリップを返す、テスト用のクリップ供給源。
    /// 取得と解放の回数を数え、解放されたクリップは破棄する。
    /// </summary>
    public sealed class FakeAudioAssetSource : IAudioAssetSource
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

        public UniTask<IAudioClipLease> AcquireAsync(string address, CancellationToken cancellation = default)
        {
            AcquireCount++;
            var lease = new FakeLease(AudioTestTone.Create(440f, 0.5f, address));
            _leases.Add(lease);
            return UniTask.FromResult<IAudioClipLease>(lease);
        }

        private sealed class FakeLease : IAudioClipLease
        {
            private AudioClip? _clip;

            public FakeLease(AudioClip clip)
            {
                _clip = clip;
            }

            public bool Disposed => _clip is null;

            public AudioClip Clip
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
