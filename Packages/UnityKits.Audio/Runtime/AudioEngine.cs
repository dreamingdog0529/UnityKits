using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    internal sealed class AudioEngine : IDisposable
    {
        private readonly IAudioClipLoader _clipLoader;
        private readonly GameObject _host;
        private readonly PlaybackDriver _driver;
        private readonly VoicePool _voicePool;
        private readonly ClipLeaseCache _clipCache;
        private readonly ILogger _logger;
        private readonly IReadOnlyList<AudioChannel> _ownedChannels;
        private readonly Dictionary<AudioChannel, ExclusiveDeck> _decks = new();
        private readonly List<ExclusiveDeck> _deckList = new();
        private readonly CancellationTokenSource _disposeCts = new();
        private int _disposed;
        private bool _hostDestroyed;

        public AudioEngine(IAudioClipLoader clipLoader, GameObject host, int pooledSourceCount, IReadOnlyList<AudioChannel> ownedChannels, ILogger logger)
        {
            _clipLoader = clipLoader;
            _host = host;
            _ownedChannels = ownedChannels;
            _logger = logger;

            _driver = _host.AddComponent<PlaybackDriver>();
            _driver.Initialize(this);
            _voicePool = new VoicePool(this, _host, pooledSourceCount, _logger);
            _clipCache = new ClipLeaseCache(_clipLoader, _logger);

            for (var i = 0; i < _ownedChannels.Count; i++)
            {
                _ownedChannels[i].AttachPlayback(this);
            }
        }

        internal GameObject Host => _host;

        internal PlaybackDriver Driver => _driver;

        internal IReadOnlyList<AudioSource> PooledSources => _voicePool.Sources;

        private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        internal bool TryGetDeckSources(AudioChannel channel, out AudioSource? sourceA, out AudioSource? sourceB)
        {
            if (_decks.TryGetValue(channel, out var deck))
            {
                sourceA = deck.SourceA;
                sourceB = deck.SourceB;
                return true;
            }

            sourceA = null;
            sourceB = null;
            return false;
        }

        public UniTask PlayAsync(AudioDefinition definition, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (definition is null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (_hostDestroyed || _host == null)
            {
                return UniTask.CompletedTask;
            }

            return definition.Mode == AudioPlaybackMode.Exclusive ? PlayExclusiveAsync(definition, cancellationToken) : PlayOverlappingAsync(definition, cancellationToken);
        }

        public void Stop(AudioChannel channel)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            if (IsDisposed)
            {
                return;
            }

            if (_decks.TryGetValue(channel, out var deck))
            {
                deck.Stop();
            }

            _voicePool.StopChannel(channel);
            channel.SetCurrentClip(null);
            channel.SetPlaying(false);
            UpdateDriverState();

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug("Stopped playback on channel '{ChannelPath}'.", channel.Path);
            }
        }

        public void StopAll()
        {
            if (IsDisposed)
            {
                return;
            }

            for (var i = 0; i < _deckList.Count; i++)
            {
                _deckList[i].Stop();
            }

            _voicePool.StopAll();

            for (var i = 0; i < _ownedChannels.Count; i++)
            {
                var channel = _ownedChannels[i];
                channel.SetCurrentClip(null);
                channel.SetPlaying(false);
            }

            UpdateDriverState();

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug("Stopped playback on all channels.");
            }
        }

        public void OnChannelEffectiveVolumeChanged(AudioChannel channel)
        {
            if (IsDisposed || _hostDestroyed)
            {
                return;
            }

            if (_decks.TryGetValue(channel, out var deck))
            {
                deck.ApplyVolume();
            }

            _voicePool.ApplyVolume(channel);
        }

        public void OnChannelVoicePoolIdle(AudioChannel channel)
        {
            if (IsDisposed)
            {
                return;
            }

            if (!_decks.TryGetValue(channel, out var deck) || !deck.HasActivePlayback)
            {
                channel.SetPlaying(false);
            }
        }

        public void Tick(float deltaTime)
        {
            if (IsDisposed || _hostDestroyed)
            {
                SetDriverEnabled(false);
                return;
            }

            for (var i = 0; i < _deckList.Count; i++)
            {
                var deck = _deckList[i];
                if (deck.NeedsUpdate && deck.Tick(deltaTime))
                {
                    OnExclusiveDeckIdle(deck.Channel);
                }
            }

            _voicePool.Tick(deltaTime);
            UpdateDriverState();
        }

        public void OnHostDestroyed()
        {
            if (IsDisposed)
            {
                return;
            }

            _hostDestroyed = true;
            _logger.LogWarning("Audio host GameObject was destroyed before Audio was disposed.");

            for (var i = 0; i < _deckList.Count; i++)
            {
                _deckList[i].Stop();
            }

            _voicePool.StopAll();

            for (var i = 0; i < _ownedChannels.Count; i++)
            {
                var channel = _ownedChannels[i];
                channel.SetCurrentClip(null);
                channel.SetPlaying(false);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _disposeCts.Cancel();
            _disposeCts.Dispose();

            for (var i = 0; i < _deckList.Count; i++)
            {
                _deckList[i].Dispose();
            }

            _deckList.Clear();
            _decks.Clear();

            _voicePool.Dispose();
            _clipCache.Dispose();

            SetDriverEnabled(false);

            if (_host != null)
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug("Destroying audio host GameObject '{HostName}'.", _host.name);
                }

                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(_host);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(_host);
                }
            }

            for (var i = 0; i < _ownedChannels.Count; i++)
            {
                _ownedChannels[i].DisposeInternal();
            }
        }

        internal static void DisposeLeaseSafely(AudioClipLease lease, string address, ILogger logger)
        {
            try
            {
                lease.Dispose();
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Failed to dispose audio clip lease for '{Address}'.", address);
            }
        }

        private async UniTask PlayExclusiveAsync(AudioDefinition definition, CancellationToken cancellationToken)
        {
            var deck = GetOrCreateDeck(definition.Channel);
            if (deck.TryReusePlayingAddress(definition))
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug("Skipped reload for active exclusive audio '{Address}' on channel '{ChannelPath}'.", definition.Address, definition.Channel.Path);
                }

                UpdateDriverState();
                return;
            }

            var version = deck.BeginRequest();
            AudioClipLease lease;
            CancellationTokenSource? linkedCts = null;
            try
            {
                CancellationToken effectiveToken;
                if (cancellationToken.CanBeCanceled)
                {
                    linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, cancellationToken);
                    effectiveToken = linkedCts.Token;
                }
                else
                {
                    effectiveToken = _disposeCts.Token;
                }

                lease = await _clipLoader.LoadAsync(definition.Address, effectiveToken);
            }
            catch (OperationCanceledException) when (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(AudioEngine));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Failed to load audio clip '{Address}' on channel '{ChannelPath}'.", definition.Address, definition.Channel.Path);
                throw;
            }
            finally
            {
                linkedCts?.Dispose();
            }

            if (IsDisposed)
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                throw new ObjectDisposedException(nameof(AudioEngine));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (_hostDestroyed || _host == null || !deck.IsCurrentRequest(version))
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                return;
            }

            deck.StartPlayback(definition, lease);
            definition.Channel.SetCurrentClip(lease.Clip);
            definition.Channel.SetPlaying(true);
            definition.Channel.NotifyPlayed(lease.Clip);
            UpdateDriverState();
        }

        private UniTask PlayOverlappingAsync(AudioDefinition definition, CancellationToken cancellationToken)
        {
            if (_clipCache.TryGetCached(definition.Address, out var cachedClip) && cachedClip != null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                StartOverlappingPlayback(definition, cachedClip);
                return UniTask.CompletedTask;
            }

            return PlayOverlappingSlowAsync(definition, cancellationToken);
        }

        private async UniTask PlayOverlappingSlowAsync(AudioDefinition definition, CancellationToken cancellationToken)
        {
            var clip = await _clipCache.GetOrLoadAsync(definition.Address, definition.Channel.Path, _disposeCts.Token, cancellationToken);

            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(AudioEngine));
            }

            if (_hostDestroyed || _host == null)
            {
                return;
            }

            StartOverlappingPlayback(definition, clip);
        }

        private void StartOverlappingPlayback(AudioDefinition definition, AudioClip clip)
        {
            _voicePool.Play(definition, clip);
            definition.Channel.SetPlaying(true);
            definition.Channel.NotifyPlayed(clip);
            UpdateDriverState();

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug("Started overlapping playback '{Address}' on channel '{ChannelPath}'.", definition.Address, definition.Channel.Path);
            }
        }

        private ExclusiveDeck GetOrCreateDeck(AudioChannel channel)
        {
            if (_decks.TryGetValue(channel, out var deck))
            {
                return deck;
            }

            // Decks are not preallocated for every channel so overlapping-only channels never pay for unused AudioSources.
            deck = new ExclusiveDeck(channel, _host.AddComponent<AudioSource>(), _host.AddComponent<AudioSource>(), _logger);
            _decks.Add(channel, deck);
            _deckList.Add(deck);
            return deck;
        }

        private void OnExclusiveDeckIdle(AudioChannel channel)
        {
            if (IsDisposed)
            {
                return;
            }

            channel.SetCurrentClip(null);
            if (!_voicePool.HasActiveVoices(channel))
            {
                channel.SetPlaying(false);
            }
        }

        private void UpdateDriverState()
        {
            if (IsDisposed || _hostDestroyed)
            {
                SetDriverEnabled(false);
                return;
            }

            SetDriverEnabled(HasPendingDriverWork());
        }

        private bool HasPendingDriverWork()
        {
            for (var i = 0; i < _deckList.Count; i++)
            {
                if (_deckList[i].NeedsUpdate)
                {
                    return true;
                }
            }

            return _voicePool.NeedsUpdate;
        }

        private void SetDriverEnabled(bool enabled)
        {
            if (_driver != null && _driver.enabled != enabled)
            {
                _driver.enabled = enabled;
            }
        }

        private void ThrowIfDisposed()
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(AudioEngine));
            }
        }
    }
}
