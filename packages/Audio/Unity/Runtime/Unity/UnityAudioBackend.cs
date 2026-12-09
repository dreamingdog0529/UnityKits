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
    public sealed class UnityAudioBackend : IAudioPlaybackBackend, IAudioPlaybackHandleController
    {
        private const string HostObjectName = "UnityKits.Audio";
        private const long InvalidGeneration = 0;

        private readonly IAudioResourceLoader _resourceLoader;
        private readonly IAudioPositionSource? _listenerPositionSource;
        private readonly Func<AudioPosition?> _resolveListenerPositionDelegate;
        private readonly int _pooledSourceCount;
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
        private AudioListener? _cachedAudioListener;
        private int _stopAllVersion;
        private int _disposed;
        private bool _hostDestroyed;

        public UnityAudioBackend(
            IAudioResourceLoader resourceLoader,
            AudioOptions? options = null,
            IReadOnlyDictionary<AudioChannel, AudioMixerGroup>? mixerGroups = null,
            ILogger? logger = null,
            IAudioPositionSource? listenerPositionSource = null
        )
        {
            _resourceLoader = resourceLoader ?? throw new ArgumentNullException(nameof(resourceLoader));
            _listenerPositionSource = listenerPositionSource;
            _resolveListenerPositionDelegate = ResolveListenerPosition;

            var resolvedOptions = options ?? new AudioOptions();
            if (resolvedOptions.PooledSourceCount < AudioOptions.MinPooledSourceCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    resolvedOptions.PooledSourceCount,
                    "PooledSourceCount must be at least 1."
                );
            }

            _pooledSourceCount = resolvedOptions.PooledSourceCount;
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
                _voicePool = new VoicePool(this, _host, _pooledSourceCount, ResolveMixerGroup, _logger);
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

        public ValueTask<AudioPlaybackHandle> PlayAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            if (definition is null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (_hostDestroyed || _host == null)
            {
                return new ValueTask<AudioPlaybackHandle>(AudioPlaybackHandle.Invalid);
            }

            return definition.Mode == AudioPlaybackMode.Exclusive
                ? PlayExclusiveAsync(definition, cancellationToken)
                : PlayOverlappingAsync(definition, cancellationToken);
        }

        bool IAudioPlaybackHandleController.IsAlive(int id, long generation)
        {
            if (IsDisposed || _hostDestroyed || id < 0 || generation <= InvalidGeneration)
            {
                return false;
            }

            if (id < _pooledSourceCount)
            {
                return _voicePool.IsAlive(id, generation);
            }

            var deckIndex = id - _pooledSourceCount;
            return deckIndex < _deckList.Count && _deckList[deckIndex].IsAlive(generation);
        }

        void IAudioPlaybackHandleController.Stop(int id, long generation)
        {
            if (IsDisposed || _hostDestroyed || id < 0 || generation <= InvalidGeneration)
            {
                return;
            }

            if (id < _pooledSourceCount)
            {
                if (_voicePool.Stop(id, generation))
                {
                    UpdateDriverState();
                }

                return;
            }

            var deckIndex = id - _pooledSourceCount;
            if (deckIndex < _deckList.Count && _deckList[deckIndex].Stop(generation))
            {
                OnExclusiveDeckIdle(_deckList[deckIndex].Channel, notifyStopped: true);
                UpdateDriverState();
            }
        }

        void IAudioPlaybackHandleController.SetPosition(int id, long generation, AudioPosition position)
        {
            if (IsDisposed || _hostDestroyed || id < 0 || generation <= InvalidGeneration)
            {
                return;
            }

            if (id < _pooledSourceCount)
            {
                _voicePool.SetPosition(id, generation, position);
                UpdateDriverState();
                return;
            }

            var deckIndex = id - _pooledSourceCount;
            if (deckIndex < _deckList.Count)
            {
                _deckList[deckIndex].SetPosition(generation, position);
            }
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

        internal void OnChannelVoicePoolIdle(AudioChannel channel, bool notifyStopped = false)
        {
            if (IsDisposed)
            {
                return;
            }

            if (!_decks.TryGetValue(channel, out var deck) || !deck.HasActivePlayback)
            {
                var wasPlaying = channel.IsPlaying;
                channel.SetPlaying(false);
                if (notifyStopped && wasPlaying)
                {
                    channel.NotifyStopped();
                }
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

        internal void LateTick()
        {
            if (IsDisposed || _hostDestroyed)
            {
                return;
            }

            if (_voicePool.LateTick())
            {
                UpdateDriverState();
            }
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
            _cachedAudioListener = null;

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

        internal static void DisposeLeaseSafely(AudioResourceLease lease, string address, ILogger logger)
        {
            try
            {
                lease.Dispose();
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Failed to dispose audio resource lease for '{Address}'.", address);
            }
        }

        private async ValueTask<AudioPlaybackHandle> PlayExclusiveAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken
        )
        {
            var deck = GetOrCreateDeck(definition.Channel);
            if (deck.TryReusePlayingAddress(definition, out var reusedGeneration))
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
                return new AudioPlaybackHandle(this, _pooledSourceCount + deck.DeckIndex, reusedGeneration);
            }

            var version = deck.BeginRequest();
            var lease = await LoadResourceLeaseAsync(definition, cancellationToken);

            if (IsDisposed || _hostDestroyed || _host == null || !deck.IsCurrentRequest(version))
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                return AudioPlaybackHandle.Invalid;
            }

            long generation;
            try
            {
                generation = deck.StartPlayback(definition, lease);
            }
            catch
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                throw;
            }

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

            return new AudioPlaybackHandle(this, _pooledSourceCount + deck.DeckIndex, generation);
        }

        private async ValueTask<AudioPlaybackHandle> PlayOverlappingAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken
        )
        {
            var stopAllVersion = _stopAllVersion;
            var channelStopVersion = GetOverlappingStopVersion(definition.Channel);
            var lease = await LoadResourceLeaseAsync(definition, cancellationToken);

            if (
                IsDisposed
                || _hostDestroyed
                || _host == null
                || stopAllVersion != _stopAllVersion
                || channelStopVersion != GetOverlappingStopVersion(definition.Channel)
            )
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                return AudioPlaybackHandle.Invalid;
            }

            int voiceIndex;
            long generation;
            bool played;
            try
            {
                played = _voicePool.TryPlay(
                    definition,
                    lease,
                    _resolveListenerPositionDelegate,
                    out voiceIndex,
                    out generation
                );
            }
            catch
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                throw;
            }

            if (!played)
            {
                DisposeLeaseSafely(lease, definition.Address, _logger);
                return AudioPlaybackHandle.Invalid;
            }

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

            return new AudioPlaybackHandle(this, voiceIndex, generation);
        }

        private async ValueTask<AudioResourceLease> LoadResourceLeaseAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken
        )
        {
            AudioResourceLease lease;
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

                lease = await _resourceLoader.LoadAsync(definition.Address, effectiveToken);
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
                    "Failed to load audio resource '{Address}' on channel '{ChannelPath}'.",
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

        private AudioPosition? ResolveListenerPosition()
        {
            if (_listenerPositionSource is not null)
            {
                return _listenerPositionSource.TryGetPosition(out var sourcePosition) ? sourcePosition : null;
            }

            if (_cachedAudioListener == null || !_cachedAudioListener.isActiveAndEnabled)
            {
                _cachedAudioListener = UnityEngine.Object.FindAnyObjectByType<AudioListener>();
            }

            if (_cachedAudioListener == null || !_cachedAudioListener.isActiveAndEnabled)
            {
                return null;
            }

            return _cachedAudioListener.transform.position.ToAudioPosition();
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
                _deckList.Count,
                _host.AddComponent<AudioSource>(),
                _host.AddComponent<AudioSource>(),
                ResolveMixerGroup,
                _logger
            );
            _decks.Add(channel, deck);
            _deckList.Add(deck);
            return deck;
        }

        private void OnExclusiveDeckIdle(AudioChannel channel, bool notifyStopped = false)
        {
            if (IsDisposed)
            {
                return;
            }

            channel.SetCurrentAddress(null);
            if (!_voicePool.HasActiveVoices(channel))
            {
                var wasPlaying = channel.IsPlaying;
                channel.SetPlaying(false);
                if (notifyStopped && wasPlaying)
                {
                    channel.NotifyStopped();
                }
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
