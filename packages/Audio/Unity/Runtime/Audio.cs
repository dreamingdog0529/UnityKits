using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Audio
{
    public sealed class Audio<TChannels> : IAudio<TChannels>, IDisposable
        where TChannels : AudioChannel, IAudioChannelSet, new()
    {
        private readonly IAudioPlaybackBackend _backend;
        private readonly IReadOnlyList<AudioChannel> _allChannels;
        private readonly List<AudioChannel> _ownedChannels;
        private readonly Dictionary<string, AudioChannel> _channelsByPath;
        private readonly Func<AudioDefinition, CancellationToken, ValueTask<AudioPlaybackHandle>> _playExecutor;
        private int _disposed;

        public Audio(IAudioPlaybackBackend backend)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));

            Channels = new TChannels();
            var allChannels = new List<AudioChannel>();
            var ownedChannels = new List<AudioChannel> { Channels };
            var channelsByPath = new Dictionary<string, AudioChannel>(StringComparer.OrdinalIgnoreCase);
            CollectDescendants(Channels, allChannels, ownedChannels, channelsByPath);

            _allChannels = allChannels;
            _ownedChannels = ownedChannels;
            _channelsByPath = channelsByPath;
            _playExecutor = PlayAsync;

            for (var i = 0; i < _ownedChannels.Count; i++)
            {
                _ownedChannels[i].AttachBackend(_backend);
            }

            try
            {
                _backend.AttachChannels(_ownedChannels);
            }
            catch
            {
                for (var i = 0; i < _ownedChannels.Count; i++)
                {
                    _ownedChannels[i].DetachBackend();
                }

                throw;
            }
        }

        public TChannels Channels { get; }

        public IReadOnlyList<AudioChannel> AllChannels => _allChannels;

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        internal IAudioPlaybackBackend Backend => _backend;

        public bool TryFindChannel(string? path, [NotNullWhen(true)] out AudioChannel? channel)
        {
            if (string.IsNullOrEmpty(path))
            {
                channel = null;
                return false;
            }

            return _channelsByPath.TryGetValue(path, out channel);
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

            return _backend.PlayAsync(definition, cancellationToken);
        }

        public AudioPlayRequest Play(AudioChannel channel, string address) =>
            new(_playExecutor, channel, address, AudioPlaybackMode.Overlapping);

        public AudioPlayRequest PlayExclusive(AudioChannel channel, string address) =>
            new(_playExecutor, channel, address, AudioPlaybackMode.Exclusive);

        public AudioPlayRequest PlayOverlapping(AudioChannel channel, string address) =>
            new(_playExecutor, channel, address, AudioPlaybackMode.Overlapping);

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

            _backend.Stop(channel);
        }

        public void StopAll()
        {
            if (IsDisposed)
            {
                return;
            }

            _backend.StopAll();
        }

        public void MuteAll()
        {
            Channels.Mute();
        }

        public void UnmuteAll()
        {
            Channels.Unmute();
        }

        public void PauseAll()
        {
            Channels.Pause();
        }

        public void ResumeAll()
        {
            Channels.Resume();
        }

        public void ResetAll()
        {
            for (var i = 0; i < _ownedChannels.Count; i++)
            {
                _ownedChannels[i].Reset();
            }
        }

        public IDisposable MuteAllScope() => Channels.MuteScope();

        public IDisposable PauseAllScope() => Channels.PauseScope();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _backend.Dispose();
            }
            finally
            {
                for (var i = 0; i < _ownedChannels.Count; i++)
                {
                    _ownedChannels[i].DisposeInternal();
                }
            }
        }

        private void ThrowIfDisposed()
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(Audio<TChannels>));
            }
        }

        private static void CollectDescendants(
            AudioChannel parent,
            List<AudioChannel> allChannels,
            List<AudioChannel> ownedChannels,
            Dictionary<string, AudioChannel> channelsByPath
        )
        {
            var children = parent.RawChildren;
            for (var i = 0; i < children.Count; i++)
            {
                var child = children[i];
                allChannels.Add(child);
                ownedChannels.Add(child);
                channelsByPath[child.Path] = child;
                CollectDescendants(child, allChannels, ownedChannels, channelsByPath);
            }
        }
    }
}
