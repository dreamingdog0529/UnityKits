#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;

namespace UnityKits.Audio
{
    /// <inheritdoc cref="IAudioService"/>
    public sealed class AudioService : IAudioService, IDisposable
    {
        private const int SePoolSize = 8;

        private readonly IAudioAssetSource _assetSource;

        private readonly ReactiveProperty<float> _bgmVolume = new(1f);
        private readonly ReactiveProperty<float> _seVolume = new(1f);
        private readonly ReactiveProperty<AudioClip?> _currentBgmClip = new(null);
        private readonly ReactiveProperty<bool> _isBgmPlaying = new(false);
        private readonly Subject<AudioClip> _sePlayed = new();

        private readonly GameObject _root;
        private readonly AudioSource _bgmSource;
        private readonly List<AudioSource> _seSources = new();

        private IAudioClipLease? _bgmLease;
        private string? _currentBgmAddress;
        private readonly Dictionary<string, IAudioClipLease> _seLeases = new();
        private bool _disposed;
        private int _bgmRequestVersion;

        public AudioService(IAudioAssetSource assetSource)
        {
            if (assetSource is null)
                throw new ArgumentNullException(nameof(assetSource));
            _assetSource = assetSource;

            _root = new GameObject("UnityKits.AudioService");
            UnityEngine.Object.DontDestroyOnLoad(_root);

            _bgmSource = _root.AddComponent<AudioSource>();
            _bgmSource.loop = true;
            _bgmSource.playOnAwake = false;

            for (var i = 0; i < SePoolSize; i++)
            {
                var source = _root.AddComponent<AudioSource>();
                source.playOnAwake = false;
                _seSources.Add(source);
            }
        }

        public ReadOnlyReactiveProperty<float> BgmVolume => _bgmVolume;
        public ReadOnlyReactiveProperty<float> SeVolume => _seVolume;
        public ReadOnlyReactiveProperty<AudioClip?> CurrentBgmClip => _currentBgmClip;
        public ReadOnlyReactiveProperty<bool> IsBgmPlaying => _isBgmPlaying;
        public Observable<AudioClip> SePlayed => _sePlayed;

        /// <summary>テスト用：BGM 再生に使っているソース</summary>
        internal AudioSource BgmSource => _bgmSource;

        /// <summary>テスト用：SE プールのソース一覧</summary>
        internal IReadOnlyList<AudioSource> SeSources => _seSources;

        public void SetBgmVolume(float volume)
        {
            ThrowIfDisposed();
            var clamped = Mathf.Clamp01(volume);
            _bgmVolume.Value = clamped;
            _bgmSource.volume = clamped;
        }

        public void SetSeVolume(float volume)
        {
            ThrowIfDisposed();
            var clamped = Mathf.Clamp01(volume);
            _seVolume.Value = clamped;
            foreach (var source in _seSources)
            {
                source.volume = clamped;
            }
        }

        public UniTask PlayBgmAsync(AudioClip clip, CancellationToken cancellation = default)
        {
            ThrowIfDisposed();
            if (clip is null)
                throw new ArgumentNullException(nameof(clip));
            cancellation.ThrowIfCancellationRequested();

            _bgmRequestVersion++;
            ReleaseBgmLease();
            PlayBgmCore(clip);
            return UniTask.CompletedTask;
        }

        public async UniTask PlayBgmAsync(string address, CancellationToken cancellation = default)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(address))
                throw new ArgumentException("Address must not be empty", nameof(address));

            // 再生中と同じ BGM の指定は、再読み込みも再スタートもせず再生を継続する
            if (_bgmLease != null && _currentBgmAddress == address)
                return;

            var version = ++_bgmRequestVersion;
            var lease = await _assetSource.AcquireAsync(address, cancellation);

            if (_disposed)
            {
                lease.Dispose();
                throw new ObjectDisposedException(nameof(AudioService));
            }

            // 取得の待機中に別の切り替えや停止が入っていたら、この取得は古いので手放す
            if (version != _bgmRequestVersion)
            {
                lease.Dispose();
                return;
            }

            ReleaseBgmLease();
            _bgmLease = lease;
            _currentBgmAddress = address;
            PlayBgmCore(lease.Clip);
        }

        public void StopBgm()
        {
            ThrowIfDisposed();
            _bgmRequestVersion++;
            _bgmSource.Stop();
            _bgmSource.clip = null;
            ReleaseBgmLease();
            _currentBgmClip.Value = null;
            _isBgmPlaying.Value = false;
        }

        public void PlaySe(AudioClip clip)
        {
            ThrowIfDisposed();
            if (clip is null)
                throw new ArgumentNullException(nameof(clip));

            var source = GetIdleSeSource();
            source.clip = clip;
            source.volume = _seVolume.Value;
            source.Play();
            _sePlayed.OnNext(clip);
        }

        public async UniTask PlaySeAsync(string address, CancellationToken cancellation = default)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(address))
                throw new ArgumentException("Address must not be empty", nameof(address));

            if (_seLeases.TryGetValue(address, out var cached))
            {
                PlaySe(cached.Clip);
                return;
            }

            var lease = await _assetSource.AcquireAsync(address, cancellation);

            if (_disposed)
            {
                lease.Dispose();
                throw new ObjectDisposedException(nameof(AudioService));
            }

            // 待機中に同じアドレスが読み込まれていた場合は、そちらを使い今回のリースは手放す
            if (_seLeases.TryGetValue(address, out var existing))
            {
                lease.Dispose();
                PlaySe(existing.Clip);
                return;
            }

            _seLeases[address] = lease;
            PlaySe(lease.Clip);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _bgmSource.Stop();
            _bgmSource.clip = null;
            foreach (var source in _seSources)
            {
                source.Stop();
                source.clip = null;
            }

            ReleaseBgmLease();
            foreach (var lease in _seLeases.Values)
                lease.Dispose();
            _seLeases.Clear();

            _bgmVolume.Dispose();
            _seVolume.Dispose();
            _currentBgmClip.Dispose();
            _isBgmPlaying.Dispose();
            _sePlayed.Dispose();

            UnityEngine.Object.Destroy(_root);
        }

        private void PlayBgmCore(AudioClip clip)
        {
            _bgmSource.clip = clip;
            _bgmSource.volume = _bgmVolume.Value;
            _bgmSource.Play();
            _currentBgmClip.Value = clip;
            _isBgmPlaying.Value = true;
        }

        private AudioSource GetIdleSeSource()
        {
            foreach (var source in _seSources)
            {
                if (!source.isPlaying)
                    return source;
            }

            return _seSources[0];
        }

        private void ReleaseBgmLease()
        {
            _bgmLease?.Dispose();
            _bgmLease = null;
            _currentBgmAddress = null;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(AudioService));
        }
    }
}
