using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine;
using UnityEngine.Audio;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    public sealed class UnityAudioBackend : IAudioPlaybackBackend
    {
        private const string HostObjectName = "UnityKits.Audio";

        private readonly IAudioClipLoader _clipLoader;
        private readonly GameObject _host;
        private readonly PlaybackDriver _driver;
        private readonly VoicePool _voicePool;
        private readonly ILogger _logger;
        private readonly Dictionary<AudioChannel, AudioMixerGroup> _mixerGroups;
        private readonly Dictionary<AudioChannel, ExclusiveDeck> _decks = new();
        private readonly List<ExclusiveDeck> _deckList = new();
        private readonly Dictionary<AudioChannel, int> _overlappingStopVersions = new();
        private readonly CancellationTokenSource _disposeCts = new();
        private readonly CancellationToken _disposeToken;
        private IReadOnlyList<AudioChannel> _ownedChannels = Array.Empty<AudioChannel>();
        private int _stopAllVersion;
        private int _disposed;
        private bool _hostDestroyed;

        public UnityAudioBackend(
            IAudioClipLoader clipLoader,
            AudioOptions? options = null,
            IReadOnlyDictionary<AudioChannel, AudioMixerGroup>? mixerGroups = null,
            ILogger? logger = null
        )
        {
            _clipLoader = clipLoader ?? throw new ArgumentNullException(nameof(clipLoader));

            var resolvedOptions = options ?? new AudioOptions();
            if (resolvedOptions.PooledSourceCount < AudioOptions.MinPooledSourceCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    resolvedOptions.PooledSourceCount,
                    "PooledSourceCount must be at least 1."
                );
            }

            _disposeToken = _disposeCts.Token;
            _logger = logger ?? NullLogger.Instance;
            _mixerGroups = mixerGroups is not null
                ? new Dictionary<AudioChannel, AudioMixerGroup>(mixerGroups)
                : new Dictionary<AudioChannel, AudioMixerGroup>();

            _host = new GameObject(HostObjectName);
            try
            {
                var persisted = resolvedOptions.DontDestroyOnLoad && Application.isPlaying;
                if (persisted)
                {
                    UnityEngine.Object.DontDestroyOnLoad(_host);
                }

                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug(
                        "Created audio host GameObject '{HostName}' (dontDestroyOnLoad: {DontDestroyOnLoad}).",
                        HostObjectName,
                        persisted
                    );
                }

                _driver = _host.AddComponent<PlaybackDriver>();
                _driver.Initialize(this);
                _voicePool = new VoicePool(this, _host, resolvedOptions.PooledSourceCount, ResolveMixerGroup, _logger);
            }
            catch
            {
                _disposeCts.Dispose();
                if (_host != null)
                {
                    if (Application.isPlaying)
                    {
                        UnityEngine.Object.Destroy(_host);
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(_host);
                    }
                }

                throw;
            }
        }

        internal GameObject Host => _host;

        internal PlaybackDriver Driver => _driver;

        internal IReadOnlyList<AudioSource> PooledSources => _voicePool.Sources;

        private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public void AttachChannels(IReadOnlyList<AudioChannel> channels)
        {
            _ownedChannels = channels ?? throw new ArgumentNullException(nameof(channels));
        }

        public void SetMixerGroup(AudioChannel channel, AudioMixerGroup? mixerGroup)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            if (IsDisposed || _hostDestroyed)
            {
                return;
            }

            if (mixerGroup == null)
            {
                _mixerGroups.Remove(channel);
            }
            else
            {
                _mixerGroups[channel] = mixerGroup;
            }

            RefreshMixerGroupSubtree(channel);
        }

        internal AudioMixerGroup? ResolveMixerGroup(AudioChannel channel)
        {
            for (var current = channel; current is not null; current = current.Parent)
            {
                if (_mixerGroups.TryGetValue(current, out var group) && group != null)
                {
                    return group;
                }
            }

            return null;
        }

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

        public ValueTask PlayAsync(AudioDefinition definition, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (definition is null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (_hostDestroyed || _host == null)
            {
                return default;
            }

            return definition.Mode == AudioPlaybackMode.Exclusive
                ? PlayExclusiveAsync(definition, cancellationToken)
                : PlayOverlappingAsync(definition, cancellationToken);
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

            var wasPlaying = channel.IsPlaying;
            _overlappingStopVersions[channel] = GetOverlappingStopVersion(channel) + 1;

            if (_decks.TryGetValue(channel, out var deck))
            {
                deck.Stop();
            }

            _voicePool.StopChannel(channel);
            channel.SetCurrentAddress(null);
            channel.SetPlaying(false);
            if (wasPlaying)
            {
                channel.NotifyStopped();
            }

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

            _stopAllVersion++;

            for (var i = 0; i < _deckList.Count; i++)
            {
                _deckList[i].Stop();
            }

            _voicePool.StopAll();

            for (var i = 0; i < _ownedChannels.Count; i++)
            {
                var channel = _ownedChannels[i];
                var wasPlaying = channel.IsPlaying;
                channel.SetCurrentAddress(null);
                channel.SetPlaying(false);
                if (wasPlaying)
                {
                    channel.NotifyStopped();
                }
            }

            UpdateDriverState();

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug("Stopped playback on all channels.");
            }
        }

        public void OnChannelEffectiveStateChanged(AudioChannel channel)
        {
            if (IsDisposed || _hostDestroyed)
            {
                return;
            }

            if (_decks.TryGetValue(channel, out var deck))
            {
                deck.ApplyState();
            }

            _voicePool.ApplyState(channel);
            UpdateDriverState();
        }

        internal void OnChannelVoicePoolIdle(AudioChannel channel)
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

        internal void Tick(float deltaTime)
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

        internal void OnHostDestroyed()
        {
            if (IsDisposed)
            {
                return;
            }

            _hostDestroyed = true;
            _stopAllVersion++;
            _logger.LogWarning("Audio host GameObject was destroyed before Audio was disposed.");

            for (var i = 0; i < _deckList.Count; i++)
            {
                _deckList[i].Stop();
            }

            _voicePool.StopAll();

            for (var i = 0; i < _ownedChannels.Count; i++)
            {
                var channel = _ownedChannels[i];
                var wasPlaying = channel.IsPlaying;
                channel.SetCurrentAddress(null);
                channel.SetPlaying(false);
                if (wasPlaying)
                {
                    channel.NotifyStopped();
                }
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

        private async ValueTask PlayExclusiveAsync(AudioDefinition definition, CancellationToken cancellationToken)
        {
            var deck = GetOrCreateDeck(definition.Channel);
            if (deck.TryReusePlayingAddress(definition))
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug(
                        "Skipped reload for active exclusive audio '{Address}' on channel '{ChannelPath}'.",
                        definition.Address,
                        definition.Channel.Path
                    );
                }

                UpdateDriverState();
                return;
            }

            var version = deck.BeginRequest();
            var lease = await LoadClipLeaseAsync(definition, cancellationToken);

            if (_hostDestroyed || _host == null || !deck.IsCurrentRequest(version))
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                return;
            }

            deck.StartPlayback(definition, lease);
            definition.Channel.SetCurrentAddress(definition.Address);
            definition.Channel.SetPlaying(true);
            definition.Channel.NotifyPlayed(
                new AudioPlaybackEvent(
                    definition.Channel,
                    definition.Address,
                    definition.Mode,
                    definition.Volume,
                    definition.Pitch,
                    definition.Loop
                )
            );
            UpdateDriverState();
        }

        private async ValueTask PlayOverlappingAsync(AudioDefinition definition, CancellationToken cancellationToken)
        {
            var stopAllVersion = _stopAllVersion;
            var channelStopVersion = GetOverlappingStopVersion(definition.Channel);
            var lease = await LoadClipLeaseAsync(definition, cancellationToken);

            if (
                _hostDestroyed
                || _host == null
                || stopAllVersion != _stopAllVersion
                || channelStopVersion != GetOverlappingStopVersion(definition.Channel)
            )
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                return;
            }

            _voicePool.Play(definition, lease);
            definition.Channel.SetPlaying(true);
            definition.Channel.NotifyPlayed(
                new AudioPlaybackEvent(
                    definition.Channel,
                    definition.Address,
                    definition.Mode,
                    definition.Volume,
                    definition.Pitch,
                    definition.Loop
                )
            );
            UpdateDriverState();

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(
                    "Started overlapping playback '{Address}' on channel '{ChannelPath}'.",
                    definition.Address,
                    definition.Channel.Path
                );
            }
        }

        private async ValueTask<AudioClipLease> LoadClipLeaseAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken
        )
        {
            AudioClipLease lease;
            CancellationTokenSource? linkedCts = null;
            try
            {
                CancellationToken effectiveToken;
                if (cancellationToken.CanBeCanceled)
                {
                    linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeToken, cancellationToken);
                    effectiveToken = linkedCts.Token;
                }
                else
                {
                    effectiveToken = _disposeToken;
                }

                lease = await _clipLoader.LoadAsync(definition.Address, effectiveToken);
            }
            catch (OperationCanceledException) when (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(UnityAudioBackend));
            }
            catch (ObjectDisposedException) when (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(UnityAudioBackend));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Failed to load audio clip '{Address}' on channel '{ChannelPath}'.",
                    definition.Address,
                    definition.Channel.Path
                );
                throw;
            }
            finally
            {
                linkedCts?.Dispose();
            }

            if (IsDisposed)
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                throw new ObjectDisposedException(nameof(UnityAudioBackend));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                cancellationToken.ThrowIfCancellationRequested();
            }

            return lease;
        }

        private ExclusiveDeck GetOrCreateDeck(AudioChannel channel)
        {
            if (_decks.TryGetValue(channel, out var deck))
            {
                return deck;
            }

            // Decks are not preallocated for every channel so overlapping-only channels never pay for unused AudioSources.
            deck = new ExclusiveDeck(
                channel,
                _host.AddComponent<AudioSource>(),
                _host.AddComponent<AudioSource>(),
                ResolveMixerGroup,
                _logger
            );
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

            channel.SetCurrentAddress(null);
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

        private int GetOverlappingStopVersion(AudioChannel channel) =>
            _overlappingStopVersions.TryGetValue(channel, out var version) ? version : 0;

        private void RefreshMixerGroupSubtree(AudioChannel channel)
        {
            if (_decks.TryGetValue(channel, out var deck))
            {
                deck.RefreshMixerGroup();
            }

            _voicePool.RefreshMixerGroup(channel);

            var children = channel.RawChildren;
            for (var i = 0; i < children.Count; i++)
            {
                RefreshMixerGroupSubtree(children[i]);
            }
        }

        private void ThrowIfDisposed()
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(UnityAudioBackend));
            }
        }
    }
}
