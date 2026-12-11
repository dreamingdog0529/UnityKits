using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.Audio.Godot.Internal;

namespace UnityKits.Audio.Godot
{
    /// <summary>
    /// Godot 4 の <see cref="AudioStreamPlayer"/> および <see cref="AudioStreamPlayer3D"/> を用いた
    /// <see cref="IAudioPlaybackBackend"/> 実装。
    /// </summary>
    public sealed class GodotAudioBackend : IAudioPlaybackBackend, IAudioPlaybackHandleController
    {
        private const string HostNodeName = "UnityKitsAudio";
        private const string ExclusivePlayerNamePrefix = "Exclusive_";
        private const string ExclusivePlayerSuffixA = "_A";
        private const string ExclusivePlayerSuffixB = "_B";
        private const int NotDisposed = 0;
        private const int Disposed = 1;

        private readonly IGodotAudioStreamLoader _streamLoader;
        private readonly ILogger _logger;
        private readonly IAudioPositionSource? _listenerPositionSource;
        private readonly Func<AudioChannel, StringName> _busResolverDelegate;
        private readonly Func<AudioPosition?> _resolveListenerPositionDelegate;
        private readonly int _pooledSourceCount;
        private readonly GodotAudioHostNode _host;
        private readonly GodotVoicePool _voicePool;
        private readonly Dictionary<AudioChannel, GodotExclusiveDeck> _decksByChannel = new();
        private readonly List<GodotExclusiveDeck> _decks = new();
        private readonly Dictionary<AudioChannel, StringName?> _buses = new();
        private readonly Dictionary<AudioChannel, int> _overlappingStopVersions = new();
        private readonly CancellationTokenSource _disposeCts = new();
        private readonly CancellationToken _disposeToken;

        private IReadOnlyList<AudioChannel> _channels = Array.Empty<AudioChannel>();
        private int _stopAllVersion;
        private int _disposed;
        private bool _hostDestroyed;
        private bool _isTicking;

        /// <summary>
        /// 指定した親ノード配下に音声ホストノードを作成してバックエンドを初期化する。
        /// </summary>
        public GodotAudioBackend(
            Node parent,
            IGodotAudioStreamLoader? streamLoader = null,
            AudioOptions? options = null,
            ILogger? logger = null,
            IAudioPositionSource? listenerPositionSource = null
        )
        {
            ArgumentNullException.ThrowIfNull(parent);
            ObjectDisposedException.ThrowIf(
                !GodotObject.IsInstanceValid(parent) || parent.IsQueuedForDeletion(),
                parent
            );

            _streamLoader = streamLoader ?? GodotResourceAudioStreamLoader.Shared;
            _logger = logger ?? NullLogger.Instance;
            _listenerPositionSource = listenerPositionSource;
            _busResolverDelegate = ResolveBus;
            _resolveListenerPositionDelegate = ResolveListenerPosition;

            var effectiveOptions = options ?? new AudioOptions();
            _pooledSourceCount = effectiveOptions.PooledSourceCount;
            _disposeToken = _disposeCts.Token;

            var host = new GodotAudioHostNode { Name = HostNodeName };
            try
            {
                parent.AddChild(host);
                if (!ReferenceEquals(host.GetParent(), parent))
                {
                    throw new InvalidOperationException(
                        "Failed to attach GodotAudioHostNode to the specified parent Node."
                    );
                }

                _host = host;
                _voicePool = new GodotVoicePool(this, _host, _pooledSourceCount, _busResolverDelegate, _logger);
                _host.Initialize(this, OnHostPredeleting);
            }
            catch
            {
                host.Detach();
                if (GodotObject.IsInstanceValid(host))
                {
                    host.GetParent()?.RemoveChild(host);
                    host.Free();
                }

                _disposeCts.Dispose();
                throw;
            }
        }

        /// <summary>
        /// 指定チャネルと子孫チャネルの出力オーディオバスを設定する。
        /// </summary>
        public void SetBus(AudioChannel channel, StringName? bus)
        {
            ArgumentNullException.ThrowIfNull(channel);
            if (IsDisposed || _hostDestroyed)
            {
                return;
            }

            if (bus is null || bus.IsEmpty)
            {
                _buses.Remove(channel);
            }
            else
            {
                _buses[channel] = bus;
            }

            RefreshBusSubtree(channel);
        }

        /// <inheritdoc />
        public void AttachChannels(IReadOnlyList<AudioChannel> channels)
        {
            ArgumentNullException.ThrowIfNull(channels);
            _channels = channels;
        }

        /// <inheritdoc />
        public ValueTask<AudioPlaybackHandle> PlayAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken = default
        )
        {
            ArgumentNullException.ThrowIfNull(definition);
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            cancellationToken.ThrowIfCancellationRequested();

            if (_hostDestroyed || !GodotObject.IsInstanceValid(_host))
            {
                return new ValueTask<AudioPlaybackHandle>(AudioPlaybackHandle.Invalid);
            }

            return definition.Mode == AudioPlaybackMode.Exclusive
                ? PlayExclusiveAsync(definition, cancellationToken)
                : PlayOverlappingAsync(definition, cancellationToken);
        }

        /// <inheritdoc />
        public void Stop(AudioChannel channel)
        {
            ArgumentNullException.ThrowIfNull(channel);
            if (IsDisposed)
            {
                return;
            }

            IncrementOverlappingStopVersion(channel);
            var hadPlayback = channel.IsPlaying;

            if (_decksByChannel.TryGetValue(channel, out var deck))
            {
                hadPlayback |= deck.HasActivePlayback;
                deck.Stop();
            }

            if (_voicePool.HasActiveVoices(channel))
            {
                hadPlayback = true;
                _voicePool.StopChannel(channel);
            }

            channel.SetPlaying(false);
            channel.SetCurrentAddress(null);
            if (hadPlayback)
            {
                channel.NotifyStopped();
            }

            UpdateHostProcessingState();
        }

        /// <inheritdoc />
        public void StopAll()
        {
            if (IsDisposed)
            {
                return;
            }

            _stopAllVersion++;
            StopAllPlaybackAndNotifyChannels();
            UpdateHostProcessingState();
        }

        /// <inheritdoc />
        public void OnChannelEffectiveStateChanged(AudioChannel channel)
        {
            ArgumentNullException.ThrowIfNull(channel);
            if (IsDisposed || _hostDestroyed)
            {
                return;
            }

            if (_decksByChannel.TryGetValue(channel, out var deck))
            {
                deck.ApplyState();
            }

            _voicePool.ApplyState(channel);
            UpdateHostProcessingState();
        }

        /// <inheritdoc />
        public bool IsAlive(int id, long generation)
        {
            if (IsDisposed || _hostDestroyed || id < 0)
            {
                return false;
            }

            if (id < _pooledSourceCount)
            {
                return _voicePool.IsAlive(id, generation);
            }

            var deckIndex = id - _pooledSourceCount;
            if ((uint)deckIndex >= (uint)_decks.Count)
            {
                return false;
            }

            return _decks[deckIndex].IsAlive(generation);
        }

        /// <inheritdoc />
        public void Stop(int id, long generation)
        {
            if (IsDisposed || _hostDestroyed || id < 0)
            {
                return;
            }

            if (id < _pooledSourceCount)
            {
                if (_voicePool.Stop(id, generation, out var channel, out var channelBecameIdle))
                {
                    if (channelBecameIdle && channel is not null)
                    {
                        OnChannelVoicePoolIdle(channel, notifyStopped: true);
                    }

                    UpdateHostProcessingState();
                }

                return;
            }

            var deckIndex = id - _pooledSourceCount;
            if ((uint)deckIndex >= (uint)_decks.Count)
            {
                return;
            }

            var deck = _decks[deckIndex];
            if (deck.Stop(generation))
            {
                OnExclusiveDeckIdle(deck.Channel, notifyStopped: true);
                UpdateHostProcessingState();
            }
        }

        /// <inheritdoc />
        public void SetPosition(int id, long generation, AudioPosition position)
        {
            if (IsDisposed || _hostDestroyed || id < 0)
            {
                return;
            }

            if (id < _pooledSourceCount)
            {
                _voicePool.SetPosition(id, generation, position);
                return;
            }

            var deckIndex = id - _pooledSourceCount;
            if ((uint)deckIndex < (uint)_decks.Count)
            {
                _decks[deckIndex].SetPosition(generation, position);
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, Disposed) != NotDisposed)
            {
                return;
            }

            try
            {
                _disposeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 二重キャンセル時の例外は無視する。
            }

            for (var i = 0; i < _decks.Count; i++)
            {
                _decks[i].Dispose();
            }

            _decks.Clear();
            _decksByChannel.Clear();
            _voicePool.Dispose();
            _buses.Clear();
            _overlappingStopVersions.Clear();

            if (!_hostDestroyed && GodotObject.IsInstanceValid(_host))
            {
                _host.Detach();
                _host.GetParent()?.RemoveChild(_host);
                if (_isTicking)
                {
                    _host.QueueFree();
                }
                else
                {
                    _host.Free();
                }
            }

            _disposeCts.Dispose();
        }

        internal void Tick(float deltaTime)
        {
            if (IsDisposed || _hostDestroyed)
            {
                return;
            }

            _isTicking = true;
            try
            {
                for (var i = 0; i < _decks.Count; i++)
                {
                    var deck = _decks[i];
                    if (deck.Tick(deltaTime))
                    {
                        OnExclusiveDeckIdle(deck.Channel, notifyStopped: false);
                    }
                }

                if (IsDisposed || _hostDestroyed)
                {
                    return;
                }

                _voicePool.Tick(deltaTime);
                UpdateHostProcessingState();
            }
            finally
            {
                _isTicking = false;
            }
        }

        internal void OnChannelVoicePoolIdle(AudioChannel channel, bool notifyStopped)
        {
            if (IsDisposed)
            {
                return;
            }

            if (_decksByChannel.TryGetValue(channel, out var deck) && deck.HasActivePlayback)
            {
                return;
            }

            var hadPlayback = channel.IsPlaying;
            channel.SetPlaying(false);
            if (notifyStopped && hadPlayback)
            {
                channel.NotifyStopped();
            }
        }

        private bool IsDisposed => Volatile.Read(ref _disposed) != NotDisposed;

        private void OnHostPredeleting()
        {
            if (IsDisposed)
            {
                return;
            }

            _hostDestroyed = true;
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                GodotAudioLog.HostFreedBeforeDispose(_logger);
            }

            StopAllPlaybackAndNotifyChannels();
        }

        private void StopAllPlaybackAndNotifyChannels()
        {
            for (var i = 0; i < _decks.Count; i++)
            {
                _decks[i].Stop();
            }

            _voicePool.StopAll();

            for (var i = 0; i < _channels.Count; i++)
            {
                var channel = _channels[i];
                var hadPlayback = channel.IsPlaying;
                channel.SetPlaying(false);
                channel.SetCurrentAddress(null);
                if (hadPlayback)
                {
                    channel.NotifyStopped();
                }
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
                definition.Channel.SetPlaying(true);
                definition.Channel.SetCurrentAddress(definition.Address);
                UpdateHostProcessingState();
                return new AudioPlaybackHandle(this, _pooledSourceCount + deck.DeckIndex, reusedGeneration);
            }

            var requestVersion = deck.BeginRequest();
            var lease = await LoadStreamLeaseAsync(definition.Address, cancellationToken);

            if (IsDisposed)
            {
                GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, definition.Address);
                throw new ObjectDisposedException(nameof(GodotAudioBackend));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, definition.Address);
                throw new OperationCanceledException(cancellationToken);
            }

            if (_hostDestroyed || !GodotObject.IsInstanceValid(_host) || !deck.IsCurrentRequest(requestVersion))
            {
                GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, definition.Address);
                return AudioPlaybackHandle.Invalid;
            }

            long generation;
            try
            {
                generation = deck.StartPlayback(definition, lease);
            }
            catch
            {
                GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, definition.Address);
                throw;
            }

            definition.Channel.SetPlaying(true);
            definition.Channel.SetCurrentAddress(definition.Address);
            definition.Channel.NotifyPlayed(CreatePlaybackEvent(definition));
            UpdateHostProcessingState();
            return new AudioPlaybackHandle(this, _pooledSourceCount + deck.DeckIndex, generation);
        }

        private async ValueTask<AudioPlaybackHandle> PlayOverlappingAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken
        )
        {
            var stopAllVersion = _stopAllVersion;
            var channelStopVersion = GetOverlappingStopVersion(definition.Channel);

            var lease = await LoadStreamLeaseAsync(definition.Address, cancellationToken);

            if (IsDisposed)
            {
                GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, definition.Address);
                throw new ObjectDisposedException(nameof(GodotAudioBackend));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, definition.Address);
                throw new OperationCanceledException(cancellationToken);
            }

            if (
                _hostDestroyed
                || !GodotObject.IsInstanceValid(_host)
                || stopAllVersion != _stopAllVersion
                || channelStopVersion != GetOverlappingStopVersion(definition.Channel)
            )
            {
                GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, definition.Address);
                return AudioPlaybackHandle.Invalid;
            }

            bool started;
            int voiceIndex;
            long generation;
            try
            {
                started = _voicePool.TryPlay(
                    definition,
                    lease,
                    _resolveListenerPositionDelegate,
                    out voiceIndex,
                    out generation
                );
            }
            catch
            {
                GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, definition.Address);
                throw;
            }

            if (!started)
            {
                GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, definition.Address);
                return AudioPlaybackHandle.Invalid;
            }

            definition.Channel.SetPlaying(true);
            definition.Channel.NotifyPlayed(CreatePlaybackEvent(definition));
            UpdateHostProcessingState();
            return new AudioPlaybackHandle(this, voiceIndex, generation);
        }

        private async ValueTask<GodotAudioStreamLease> LoadStreamLeaseAsync(
            string address,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            cancellationToken.ThrowIfCancellationRequested();

            CancellationTokenSource? linkedCts = null;
            var effectiveToken = _disposeToken;
            if (cancellationToken.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeToken, cancellationToken);
                effectiveToken = linkedCts.Token;
            }

            try
            {
                return await _streamLoader.LoadAsync(address, effectiveToken);
            }
            catch (OperationCanceledException)
            {
                ObjectDisposedException.ThrowIf(IsDisposed, this);
                throw;
            }
            catch (ObjectDisposedException) when (IsDisposed)
            {
                throw;
            }
            catch (Exception exception)
            {
                if (_logger.IsEnabled(LogLevel.Error))
                {
                    GodotAudioLog.StreamLoadFailed(_logger, address, exception);
                }

                throw;
            }
            finally
            {
                linkedCts?.Dispose();
            }
        }

        private GodotExclusiveDeck GetOrCreateDeck(AudioChannel channel)
        {
            if (_decksByChannel.TryGetValue(channel, out var existing))
            {
                return existing;
            }

            var deckIndex = _decks.Count;
            var sanitizedPath = channel.Path.Replace('.', '_');
            var playerA = new AudioStreamPlayer
            {
                Name = $"{ExclusivePlayerNamePrefix}{sanitizedPath}{ExclusivePlayerSuffixA}",
                Autoplay = false,
            };
            var playerB = new AudioStreamPlayer
            {
                Name = $"{ExclusivePlayerNamePrefix}{sanitizedPath}{ExclusivePlayerSuffixB}",
                Autoplay = false,
            };

            _host.AddChild(playerA);
            _host.AddChild(playerB);

            var deck = new GodotExclusiveDeck(channel, deckIndex, playerA, playerB, _busResolverDelegate, _logger);
            _decks.Add(deck);
            _decksByChannel[channel] = deck;
            return deck;
        }

        private void OnExclusiveDeckIdle(AudioChannel channel, bool notifyStopped)
        {
            if (IsDisposed)
            {
                return;
            }

            channel.SetCurrentAddress(null);
            if (_voicePool.HasActiveVoices(channel))
            {
                return;
            }

            var hadPlayback = channel.IsPlaying;
            channel.SetPlaying(false);
            if (notifyStopped && hadPlayback)
            {
                channel.NotifyStopped();
            }
        }

        private void UpdateHostProcessingState()
        {
            if (IsDisposed || _hostDestroyed || !GodotObject.IsInstanceValid(_host))
            {
                return;
            }

            var needsUpdate = _voicePool.NeedsUpdate;
            if (!needsUpdate)
            {
                for (var i = 0; i < _decks.Count; i++)
                {
                    if (_decks[i].NeedsUpdate)
                    {
                        needsUpdate = true;
                        break;
                    }
                }
            }

            _host.SetProcessingEnabled(needsUpdate);
        }

        private StringName ResolveBus(AudioChannel channel)
        {
            var current = channel;
            while (current is not null)
            {
                if (_buses.TryGetValue(current, out var bus) && bus is not null && !bus.IsEmpty)
                {
                    return bus;
                }

                current = current.Parent;
            }

            return GodotAudioPlayerUtility.DefaultBusName;
        }

        private void RefreshBusSubtree(AudioChannel channel)
        {
            if (_decksByChannel.TryGetValue(channel, out var deck))
            {
                deck.RefreshBus();
            }

            _voicePool.RefreshBus(channel);

            var children = channel.Children;
            for (var i = 0; i < children.Count; i++)
            {
                RefreshBusSubtree(children[i]);
            }
        }

        private AudioPosition? ResolveListenerPosition()
        {
            if (_listenerPositionSource is not null)
            {
                try
                {
                    if (_listenerPositionSource.TryGetPosition(out var sourcePosition))
                    {
                        return sourcePosition;
                    }
                }
                catch (Exception exception)
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        GodotAudioLog.ListenerPositionSourceFailed(_logger, exception);
                    }
                }

                return null;
            }

            if (!GodotObject.IsInstanceValid(_host) || !_host.IsInsideTree())
            {
                return null;
            }

            var viewport = _host.GetViewport();
            if (viewport is null || !GodotObject.IsInstanceValid(viewport))
            {
                return null;
            }

            var listener3D = viewport.GetAudioListener3D();
            if (listener3D is not null && GodotObject.IsInstanceValid(listener3D))
            {
                return listener3D.GlobalPosition.ToAudioPosition();
            }

            var camera3D = viewport.GetCamera3D();
            if (camera3D is not null && GodotObject.IsInstanceValid(camera3D))
            {
                return camera3D.GlobalPosition.ToAudioPosition();
            }

            return null;
        }

        private int GetOverlappingStopVersion(AudioChannel channel) =>
            _overlappingStopVersions.TryGetValue(channel, out var version) ? version : 0;

        private void IncrementOverlappingStopVersion(AudioChannel channel) =>
            _overlappingStopVersions[channel] = GetOverlappingStopVersion(channel) + 1;

        private static AudioPlaybackEvent CreatePlaybackEvent(AudioDefinition definition) =>
            new(
                definition.Channel,
                definition.Address,
                definition.Mode,
                definition.Volume,
                definition.Pitch,
                definition.Loop
            );
    }
}
