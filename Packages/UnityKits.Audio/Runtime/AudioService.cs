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
        public const int DefaultPooledSourceCount = 8;

        private readonly IAssetLoader _loader;
        private readonly GameObject _host;
        private readonly List<AudioSource> _pooledSources = new();

        private readonly Dictionary<IAudioChannel, AudioChannelState> _channels = new();
        private readonly Dictionary<AudioChannelState, AudioChannelPlayback> _playbacks = new();
        private readonly Dictionary<AudioChannelState, StreamDeck> _decks = new();
        private readonly Dictionary<AudioSource, PlaybackSlot> _slots = new();
        private readonly Dictionary<string, IAssetLease<AudioClip>> _pooledLeases = new();
        private readonly List<IDisposable> _channelSubscriptions = new();
        private bool _disposed;
        private CancellationTokenSource? _monitorCancellation;

        public AudioService(IAssetLoader loader, GameObject host, int pooledSourceCount = DefaultPooledSourceCount)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _host = host != null ? host : throw new ArgumentNullException(nameof(host));
            if (pooledSourceCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(pooledSourceCount), pooledSourceCount, "1以上で指定してください");
            }

            for (var i = 0; i < pooledSourceCount; i++)
            {
                var source = _host.AddComponent<AudioSource>();
                source.playOnAwake = false;
                _pooledSources.Add(source);
            }
        }

        internal IReadOnlyList<AudioSource> PooledSources => _pooledSources;

        internal IReadOnlyList<AudioSource> GetDeckSources(IAudioChannel channel)
        {
            var deck = GetOrCreateDeck(GetOrCreate(channel));
            return new[] { deck.SourceA, deck.SourceB };
        }

        public IAudioChannelState GetChannel(IAudioChannel channel)
        {
            ThrowIfDisposed();
            return GetOrCreate(channel);
        }

        public AudioChannelPlayback GetPlayback(IAudioChannel channel)
        {
            ThrowIfDisposed();
            var state = GetOrCreate(channel);
            if (_playbacks.TryGetValue(state, out var playback))
            {
                return playback;
            }

            playback = new AudioChannelPlayback();
            playback.StopHandler = () => Stop(channel);
            _playbacks.Add(state, playback);
            return playback;
        }

        public UniTask PlayAsync(AudioDefinition definition, CancellationToken cancellation = default)
        {
            ThrowIfDisposed();
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            return definition.Mode == AudioPlaybackMode.Stream ? PlayStreamAsync(definition, cancellation) : PlayPooledAsync(definition, cancellation);
        }

        public void Stop(IAudioChannel channel)
        {
            ThrowIfDisposed();
            if (channel == null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            var state = GetOrCreate(channel);
            if (!_decks.TryGetValue(state, out var deck))
            {
                return;
            }

            deck.RequestVersion++;
            CancelFade(deck);
            StopSource(deck.SourceA);
            StopSource(deck.SourceB);
            deck.Active = deck.SourceA;
            deck.CurrentDefinition = null;
            deck.CurrentAddress = null;
            deck.OutgoingLease?.Dispose();
            deck.OutgoingLease = null;
            ReleaseDeckLease(deck);
            var playback = GetPlayback(channel);
            playback.SetCurrentClip(null);
            playback.SetPlaying(false);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            _monitorCancellation?.Cancel();
            _monitorCancellation?.Dispose();
            _monitorCancellation = null;

            foreach (var deck in _decks.Values)
            {
                CancelFade(deck);
                StopSource(deck.SourceA);
                StopSource(deck.SourceB);
                deck.OutgoingLease?.Dispose();
                deck.OutgoingLease = null;
                ReleaseDeckLease(deck);
            }

            _decks.Clear();
            foreach (var source in _pooledSources)
            {
                StopSource(source);
            }

            foreach (var lease in _pooledLeases.Values)
            {
                lease.Dispose();
            }

            _pooledLeases.Clear();
            _slots.Clear();

            foreach (var subscription in _channelSubscriptions)
            {
                subscription.Dispose();
            }

            _channelSubscriptions.Clear();
            foreach (var playback in _playbacks.Values)
            {
                playback.Dispose();
            }

            _playbacks.Clear();
            foreach (var state in new List<AudioChannelState>(_channels.Values))
            {
                state.Dispose();
            }

            _channels.Clear();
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

        private StreamDeck GetOrCreateDeck(AudioChannelState state)
        {
            if (_decks.TryGetValue(state, out var deck))
            {
                return deck;
            }

            deck = new StreamDeck(state, _host.AddComponent<AudioSource>(), _host.AddComponent<AudioSource>());
            deck.SourceA.playOnAwake = false;
            deck.SourceB.playOnAwake = false;
            _decks.Add(state, deck);
            return deck;
        }

        private async UniTask PlayStreamAsync(AudioDefinition definition, CancellationToken cancellation)
        {
            var state = GetOrCreate(definition.Channel);
            var deck = GetOrCreateDeck(state);

            if (deck.CurrentAddress == definition.Address && deck.Lease != null)
            {
                deck.CurrentDefinition = definition;
                if (_slots.TryGetValue(deck.Active, out var currentSlot))
                {
                    currentSlot.Definition = definition;
                }

                ApplySourceVolume(deck.Active);
                return;
            }

            var version = ++deck.RequestVersion;
            var lease = await _loader.AcquireAsync<AudioClip>(definition.Address, cancellation);

            if (_disposed)
            {
                lease.Dispose();
                throw new ObjectDisposedException(nameof(AudioService));
            }

            if (version != deck.RequestVersion)
            {
                lease.Dispose();
                return;
            }

            StartStreamOnDeck(deck, definition, lease);
        }

        private void StartStreamOnDeck(StreamDeck deck, AudioDefinition definition, IAssetLease<AudioClip> lease)
        {
            var state = deck.State;
            var playback = GetPlayback(state.Channel);
            var fadeIn = definition.FadeIn ?? DefaultCrossfadeOf(state.Channel);
            var fadeOut = definition.FadeOut ?? DefaultCrossfadeOf(state.Channel);
            var outgoing = deck.Active;
            var outgoingHasClip = _slots.ContainsKey(outgoing) && outgoing.clip != null;
            CancelFade(deck);
            deck.OutgoingLease?.Dispose();
            deck.OutgoingLease = null;

            if (!outgoingHasClip || (fadeIn <= TimeSpan.Zero && fadeOut <= TimeSpan.Zero))
            {
                StopSource(outgoing);
                ReleaseDeckLease(deck);
                deck.Lease = lease;
                deck.CurrentDefinition = definition;
                deck.CurrentAddress = definition.Address;
                PlayOnSource(outgoing, definition, lease.Asset, 1f);
                playback.SetCurrentClip(lease.Asset);
                playback.SetPlaying(true);
                playback.NotifyPlayed(lease.Asset);
                StartMonitor();
                return;
            }

            var incoming = deck.Active == deck.SourceA ? deck.SourceB : deck.SourceA;
            StopSource(incoming);
            var previousLease = deck.Lease;
            deck.Lease = lease;
            deck.CurrentDefinition = definition;
            deck.CurrentAddress = definition.Address;
            deck.Active = incoming;
            PlayOnSource(incoming, definition, lease.Asset, fadeIn > TimeSpan.Zero ? 0f : 1f);
            playback.SetCurrentClip(lease.Asset);
            playback.SetPlaying(true);
            playback.NotifyPlayed(lease.Asset);
            StartMonitor();
            deck.OutgoingLease = previousLease;
            deck.FadeCancellation = new CancellationTokenSource();
            RunCrossfade(deck, outgoing, incoming, previousLease, fadeOut, fadeIn, deck.FadeCancellation.Token).Forget();
        }

        private async UniTaskVoid RunCrossfade(StreamDeck deck, AudioSource outgoing, AudioSource incoming, IAssetLease<AudioClip>? previousLease, TimeSpan fadeOut, TimeSpan fadeIn, CancellationToken cancellation)
        {
            var elapsedSeconds = 0f;
            var fadeInSeconds = (float)fadeIn.TotalSeconds;
            var fadeOutSeconds = (float)fadeOut.TotalSeconds;
            var totalSeconds = Mathf.Max(fadeInSeconds, fadeOutSeconds);
            try
            {
                while (elapsedSeconds < totalSeconds)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellation);
                    if (_disposed)
                    {
                        return;
                    }

                    elapsedSeconds += Time.deltaTime;
                    if (_slots.TryGetValue(outgoing, out var outSlot))
                    {
                        outSlot.FadeFactor = fadeOutSeconds <= 0f ? 0f : Mathf.Clamp01(1f - elapsedSeconds / fadeOutSeconds);
                        ApplySourceVolume(outgoing);
                    }

                    if (_slots.TryGetValue(incoming, out var inSlot))
                    {
                        inSlot.FadeFactor = fadeInSeconds <= 0f ? 1f : Mathf.Clamp01(elapsedSeconds / fadeInSeconds);
                        ApplySourceVolume(incoming);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_disposed)
            {
                return;
            }

            StopSource(outgoing);
            previousLease?.Dispose();
            if (deck.OutgoingLease == previousLease)
            {
                deck.OutgoingLease = null;
            }

            if (_slots.TryGetValue(incoming, out var slot))
            {
                slot.FadeFactor = 1f;
                ApplySourceVolume(incoming);
            }
        }

        private async UniTask PlayPooledAsync(AudioDefinition definition, CancellationToken cancellation)
        {
            var state = GetOrCreate(definition.Channel);

            if (_pooledLeases.TryGetValue(definition.Address, out var cached))
            {
                PlayPooledCore(definition, state, cached.Asset);
                return;
            }

            var lease = await _loader.AcquireAsync<AudioClip>(definition.Address, cancellation);

            if (_disposed)
            {
                lease.Dispose();
                throw new ObjectDisposedException(nameof(AudioService));
            }

            if (_pooledLeases.TryGetValue(definition.Address, out var existing))
            {
                lease.Dispose();
                PlayPooledCore(definition, state, existing.Asset);
                return;
            }

            _pooledLeases[definition.Address] = lease;
            PlayPooledCore(definition, state, lease.Asset);
        }

        private void PlayPooledCore(AudioDefinition definition, AudioChannelState state, AudioClip clip)
        {
            var source = GetIdlePooledSource();
            var fadeIn = definition.FadeIn ?? TimeSpan.Zero;
            var slot = new PlaybackSlot(state, definition, fadeIn > TimeSpan.Zero ? 0f : 1f);
            _slots[source] = slot;
            source.clip = clip;
            source.loop = definition.Loop;
            ApplySourceVolume(source);
            source.Play();
            if (fadeIn > TimeSpan.Zero)
            {
                slot.FadeCancellation = new CancellationTokenSource();
                RunFadeIn(source, slot, fadeIn, slot.FadeCancellation.Token).Forget();
            }

            var playback = GetPlayback(state.Channel);
            playback.SetPlaying(true);
            playback.NotifyPlayed(clip);
            StartMonitor();
        }

        private async UniTaskVoid RunFadeIn(AudioSource source, PlaybackSlot slot, TimeSpan fadeIn, CancellationToken cancellation)
        {
            var elapsedSeconds = 0f;
            var fadeInSeconds = (float)fadeIn.TotalSeconds;
            try
            {
                while (elapsedSeconds < fadeInSeconds)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellation);
                    if (_disposed)
                    {
                        return;
                    }

                    elapsedSeconds += Time.deltaTime;
                    slot.FadeFactor = Mathf.Clamp01(elapsedSeconds / fadeInSeconds);
                    ApplySourceVolume(source);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            slot.FadeFactor = 1f;
            ApplySourceVolume(source);
        }

        private void PlayOnSource(AudioSource source, AudioDefinition definition, AudioClip clip, float fadeFactor)
        {
            _slots[source] = new PlaybackSlot(GetOrCreate(definition.Channel), definition, fadeFactor);
            source.clip = clip;
            source.loop = definition.Loop;
            ApplySourceVolume(source);
            source.Play();
        }

        // 実効音量の変更を、そのチャンネルで再生中のソースへ即時に反映する
        private void ApplyEffectiveVolume(AudioChannelState state)
        {
            if (_disposed)
            {
                return;
            }

            foreach (var pair in _slots)
            {
                if (pair.Value.State == state)
                {
                    ApplySourceVolume(pair.Key);
                }
            }
        }

        private void ApplySourceVolume(AudioSource source)
        {
            if (_slots.TryGetValue(source, out var slot))
            {
                source.volume = slot.State.EffectiveVolume.CurrentValue * slot.Definition.Volume * slot.FadeFactor;
            }
        }

        private void StartMonitor()
        {
            if (_monitorCancellation != null)
            {
                return;
            }

            _monitorCancellation = new CancellationTokenSource();
            MonitorPlayingAsync(_monitorCancellation.Token).Forget();
        }

        private async UniTaskVoid MonitorPlayingAsync(CancellationToken cancellation)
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
                {
                    return;
                }

                foreach (var pair in _playbacks)
                {
                    pair.Value.SetPlaying(ComputeIsPlaying(pair.Key));
                }
            }
        }

        private bool ComputeIsPlaying(AudioChannelState state)
        {
            if (_decks.TryGetValue(state, out var deck) && deck.Active.isPlaying)
            {
                return true;
            }

            foreach (var source in _pooledSources)
            {
                if (source.isPlaying && _slots.TryGetValue(source, out var slot) && slot.State == state)
                {
                    return true;
                }
            }

            return false;
        }

        private AudioSource GetIdlePooledSource()
        {
            foreach (var source in _pooledSources)
            {
                if (!source.isPlaying)
                {
                    return source;
                }
            }

            return _pooledSources[0];
        }

        private void StopSource(AudioSource source)
        {
            if (_slots.TryGetValue(source, out var slot))
            {
                slot.FadeCancellation?.Cancel();
                slot.FadeCancellation?.Dispose();
                _slots.Remove(source);
            }

            source.Stop();
            source.clip = null;
        }

        private static TimeSpan DefaultCrossfadeOf(IAudioChannel channel) => channel is AudioChannelNode node ? node.DefaultCrossfadeDuration : TimeSpan.Zero;

        private static void CancelFade(StreamDeck deck)
        {
            deck.FadeCancellation?.Cancel();
            deck.FadeCancellation?.Dispose();
            deck.FadeCancellation = null;
        }

        private static void ReleaseDeckLease(StreamDeck deck)
        {
            deck.Lease?.Dispose();
            deck.Lease = null;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(AudioService));
            }
        }

        private sealed class PlaybackSlot
        {
            public PlaybackSlot(AudioChannelState state, AudioDefinition definition, float fadeFactor)
            {
                State = state;
                Definition = definition;
                FadeFactor = fadeFactor;
            }

            public AudioChannelState State { get; }

            public AudioDefinition Definition { get; set; }

            public float FadeFactor { get; set; }

            public CancellationTokenSource? FadeCancellation { get; set; }
        }

        private sealed class StreamDeck
        {
            public StreamDeck(AudioChannelState state, AudioSource sourceA, AudioSource sourceB)
            {
                State = state;
                SourceA = sourceA;
                SourceB = sourceB;
                Active = sourceA;
            }

            public AudioChannelState State { get; }

            public AudioSource SourceA { get; }

            public AudioSource SourceB { get; }

            public AudioSource Active { get; set; }

            public IAssetLease<AudioClip>? Lease { get; set; }

            public IAssetLease<AudioClip>? OutgoingLease { get; set; }

            public AudioDefinition? CurrentDefinition { get; set; }

            public string? CurrentAddress { get; set; }

            public int RequestVersion { get; set; }

            public CancellationTokenSource? FadeCancellation { get; set; }
        }
    }
}
