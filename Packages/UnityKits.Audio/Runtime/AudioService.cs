using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;
using UnityKits.Assets;

namespace UnityKits.Audio
{
    public sealed class AudioService : IAudioService, IDisposable
    {
        private readonly IAssetLoader _loader;

        private readonly ReactiveProperty<AudioClip?> _currentBgmClip = new(null);
        private readonly ReactiveProperty<bool> _isBgmPlaying = new(false);
        private readonly ReactiveProperty<bool> _isSePlaying = new(false);
        private readonly Subject<AudioClip> _bgmPlayed = new();
        private readonly Subject<AudioClip> _sePlayed = new();

        private readonly AudioSource _bgmSource;
        private readonly IReadOnlyList<AudioSource> _seSources;

        private readonly Dictionary<IAudioChannel, AudioChannelState> _channels = new();
        private readonly Dictionary<AudioSource, AudioChannelState> _seSourceChannels = new();
        private readonly List<IDisposable> _channelSubscriptions = new();
        private AudioChannelState? _bgmChannelState;

        private IAssetLease<AudioClip>? _bgmLease;
        private string? _currentBgmAddress;
        private readonly Dictionary<string, IAssetLease<AudioClip>> _seLeases = new();
        private bool _disposed;
        private int _bgmRequestVersion;
        private CancellationTokenSource? _seMonitorCancellation;

        public AudioService(IAssetLoader loader, AudioSource bgmSource, IReadOnlyList<AudioSource> seSources)
        {
            if (loader is null)
                throw new ArgumentNullException(nameof(loader));
            if (bgmSource is null)
                throw new ArgumentNullException(nameof(bgmSource));
            if (seSources is null)
                throw new ArgumentNullException(nameof(seSources));
            if (seSources.Count == 0)
                throw new ArgumentException("At least one SE source is required", nameof(seSources));
            _loader = loader;
            _bgmSource = bgmSource;
            _seSources = seSources;

            _bgmSource.loop = true;
            _bgmSource.playOnAwake = false;
            foreach (var source in _seSources)
            {
                source.playOnAwake = false;
            }
        }

        public ReadOnlyReactiveProperty<AudioClip?> CurrentBgmClip => _currentBgmClip;
        public ReadOnlyReactiveProperty<bool> IsBgmPlaying => _isBgmPlaying;
        public ReadOnlyReactiveProperty<bool> IsSePlaying => _isSePlaying;
        public Observable<AudioClip> BgmPlayed => _bgmPlayed;
        public Observable<AudioClip> SePlayed => _sePlayed;

        internal AudioSource BgmSource => _bgmSource;

        internal IReadOnlyList<AudioSource> SeSources => _seSources;

        public IAudioChannelState GetChannel(IAudioChannel channel)
        {
            ThrowIfDisposed();
            return GetOrCreate(channel);
        }

        public async UniTask PlayBgmAsync(IAudioChannel channel, string address, CancellationToken cancellation = default)
        {
            ThrowIfDisposed();
            if (channel is null)
                throw new ArgumentNullException(nameof(channel));
            if (string.IsNullOrEmpty(address))
                throw new ArgumentException("Address must not be empty", nameof(address));

            var state = GetOrCreate(channel);

            if (_bgmLease != null && _currentBgmAddress == address)
            {
                _bgmChannelState = state;
                _bgmSource.volume = state.EffectiveVolume.CurrentValue;
                return;
            }

            var version = ++_bgmRequestVersion;
            var lease = await _loader.AcquireAsync<AudioClip>(address, cancellation);

            if (_disposed)
            {
                lease.Dispose();
                throw new ObjectDisposedException(nameof(AudioService));
            }

            if (version != _bgmRequestVersion)
            {
                lease.Dispose();
                return;
            }

            ReleaseBgmLease();
            _bgmLease = lease;
            _currentBgmAddress = address;
            PlayBgmCore(lease.Asset, state);
        }

        public void StopBgm()
        {
            ThrowIfDisposed();
            _bgmRequestVersion++;
            _bgmSource.Stop();
            _bgmSource.clip = null;
            _bgmChannelState = null;
            ReleaseBgmLease();
            _currentBgmClip.Value = null;
            _isBgmPlaying.Value = false;
        }

        public async UniTask PlaySeAsync(IAudioChannel channel, string address, CancellationToken cancellation = default)
        {
            ThrowIfDisposed();
            if (channel is null)
                throw new ArgumentNullException(nameof(channel));
            if (string.IsNullOrEmpty(address))
                throw new ArgumentException("Address must not be empty", nameof(address));

            var state = GetOrCreate(channel);

            if (_seLeases.TryGetValue(address, out var cached))
            {
                PlaySeCore(cached.Asset, state);
                return;
            }

            var lease = await _loader.AcquireAsync<AudioClip>(address, cancellation);

            if (_disposed)
            {
                lease.Dispose();
                throw new ObjectDisposedException(nameof(AudioService));
            }

            if (_seLeases.TryGetValue(address, out var existing))
            {
                lease.Dispose();
                PlaySeCore(existing.Asset, state);
                return;
            }

            _seLeases[address] = lease;
            PlaySeCore(lease.Asset, state);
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

            _seMonitorCancellation?.Cancel();
            _seMonitorCancellation?.Dispose();
            _seMonitorCancellation = null;

            ReleaseBgmLease();
            foreach (var lease in _seLeases.Values)
                lease.Dispose();
            _seLeases.Clear();

            foreach (var subscription in _channelSubscriptions)
                subscription.Dispose();
            _channelSubscriptions.Clear();
            foreach (var state in new List<AudioChannelState>(_channels.Values))
                state.Dispose();
            _channels.Clear();
            _seSourceChannels.Clear();
            _bgmChannelState = null;

            _currentBgmClip.Dispose();
            _isBgmPlaying.Dispose();
            _isSePlaying.Dispose();
            _bgmPlayed.Dispose();
            _sePlayed.Dispose();
        }

        // 親は定義が持つため、初回アクセス時に定義から再帰的に作る
        private AudioChannelState GetOrCreate(IAudioChannel channel)
        {
            if (channel == null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            if (channel.Name == null)
            {
                throw new ArgumentException("名前のないチャンネルは使えません", nameof(channel));
            }

            if (_channels.TryGetValue(channel, out var state))
            {
                return state;
            }

            AudioChannelState parentState = null!;
            if (channel.Parent != null)
            {
                parentState = GetOrCreate(channel.Parent);
            }
            state = new AudioChannelState(channel, parentState);
            _channels.Add(channel, state);
            _channelSubscriptions.Add(state.EffectiveVolume.Subscribe(_ => ApplyEffectiveVolume(state)));
            return state;
        }

        // 実効音量の変更を、そのチャンネルで再生中のソースへ即時に反映する
        private void ApplyEffectiveVolume(AudioChannelState state)
        {
            if (_disposed)
                return;

            if (_bgmChannelState == state)
            {
                _bgmSource.volume = state.EffectiveVolume.CurrentValue;
            }

            foreach (var pair in _seSourceChannels)
            {
                if (pair.Value == state)
                {
                    pair.Key.volume = state.EffectiveVolume.CurrentValue;
                }
            }
        }

        private void PlayBgmCore(AudioClip clip, AudioChannelState state)
        {
            _bgmChannelState = state;
            _bgmSource.clip = clip;
            _bgmSource.volume = state.EffectiveVolume.CurrentValue;
            _bgmSource.Play();
            _currentBgmClip.Value = clip;
            _isBgmPlaying.Value = true;
            _bgmPlayed.OnNext(clip);
        }

        private void PlaySeCore(AudioClip clip, AudioChannelState state)
        {
            var source = GetIdleSeSource();
            _seSourceChannels[source] = state;
            source.clip = clip;
            source.volume = state.EffectiveVolume.CurrentValue;
            source.Play();
            _isSePlaying.Value = true;
            StartSeMonitor();
            _sePlayed.OnNext(clip);
        }

        private void StartSeMonitor()
        {
            if (_seMonitorCancellation != null)
                return;
            _seMonitorCancellation = new CancellationTokenSource();
            MonitorSePlayingAsync(_seMonitorCancellation.Token).Forget();
        }

        private async UniTaskVoid MonitorSePlayingAsync(CancellationToken cancellation)
        {
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellation);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                if (_disposed)
                    return;
                var anyPlaying = false;
                foreach (var source in _seSources)
                {
                    if (source.isPlaying)
                    {
                        anyPlaying = true;
                        break;
                    }
                }
                _isSePlaying.Value = anyPlaying;
            }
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
