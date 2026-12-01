#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Audio.Tests
{
    /// <summary>
    /// アドレスごとに、即時成功・失敗・手動で完了させる保留、を選べるテスト用のクリップ供給源。
    /// 非同期の失敗や競合の振る舞いを確かめるために使う。
    /// </summary>
    public sealed class ControllableAudioAssetSource : IAudioAssetSource
    {
        private readonly Dictionary<string, UniTaskCompletionSource<IAudioClipLease>> _pending = new Dictionary<string, UniTaskCompletionSource<IAudioClipLease>>();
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

        /// <summary>指定したアドレスの取得を失敗させる</summary>
        public void FailOn(string address)
        {
            _failing.Add(address);
        }

        /// <summary>指定したアドレスの取得を、Complete を呼ぶまで保留する</summary>
        public void PendOn(string address)
        {
            _pending[address] = new UniTaskCompletionSource<IAudioClipLease>();
        }

        /// <summary>保留していた取得を成功で完了させる</summary>
        public void Complete(string address)
        {
            var completion = _pending[address];
            _pending.Remove(address);
            completion.TrySetResult(MakeLease(address));
        }

        public UniTask<IAudioClipLease> AcquireAsync(string address, CancellationToken cancellation = default)
        {
            AcquireCount++;
            if (_failing.Contains(address))
            {
                return UniTask.FromException<IAudioClipLease>(new InvalidOperationException($"Failed to acquire: {address}"));
            }
            if (_pending.TryGetValue(address, out var completion))
            {
                return completion.Task;
            }
            return UniTask.FromResult(MakeLease(address));
        }

        private IAudioClipLease MakeLease(string address)
        {
            var lease = new ControllableLease(AudioTestTone.Create(440f, 0.5f, address));
            _leases.Add(lease);
            return lease;
        }

        private sealed class ControllableLease : IAudioClipLease
        {
            private AudioClip? _clip;

            public ControllableLease(AudioClip clip)
            {
                _clip = clip;
            }

            public bool Disposed => _clip is null;

            public AudioClip Clip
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
