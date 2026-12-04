using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    public sealed class Audio<TChannels> : IAudio<TChannels>, IDisposable
        where TChannels : AudioChannel, new()
    {
        private const string HostObjectName = "UnityKits.Audio";

        private readonly AudioEngine _engine;
        private readonly IReadOnlyList<AudioChannel> _allChannels;
        private readonly Dictionary<string, AudioChannel> _channelsByPath;

        public Audio(IAudioClipLoader clipLoader, AudioOptions? options = null, ILogger<Audio<TChannels>>? logger = null)
        {
            if (clipLoader is null)
            {
                throw new ArgumentNullException(nameof(clipLoader));
            }

            var resolvedOptions = options ?? new AudioOptions();
            if (resolvedOptions.PooledSourceCount < AudioOptions.MinPooledSourceCount)
            {
                throw new ArgumentOutOfRangeException(nameof(options), resolvedOptions.PooledSourceCount, "PooledSourceCount must be at least 1.");
            }

            ILogger resolvedLogger = (ILogger?)logger ?? NullLogger<Audio<TChannels>>.Instance;

            Channels = new TChannels();
            var allChannels = new List<AudioChannel>();
            var ownedChannels = new List<AudioChannel> { Channels };
            var channelsByPath = new Dictionary<string, AudioChannel>(StringComparer.OrdinalIgnoreCase);
            CollectDescendants(Channels, allChannels, ownedChannels, channelsByPath);

            _allChannels = allChannels;
            _channelsByPath = channelsByPath;

            var host = new GameObject(HostObjectName);
            var persisted = resolvedOptions.DontDestroyOnLoad && Application.isPlaying;
            if (persisted)
            {
                UnityEngine.Object.DontDestroyOnLoad(host);
            }

            if (resolvedLogger.IsEnabled(LogLevel.Debug))
            {
                resolvedLogger.LogDebug("Created audio host GameObject '{HostName}' (dontDestroyOnLoad: {DontDestroyOnLoad}).", HostObjectName, persisted);
            }

            _engine = new AudioEngine(clipLoader, host, resolvedOptions.PooledSourceCount, ownedChannels, resolvedLogger);
        }

        public TChannels Channels { get; }

        public IReadOnlyList<AudioChannel> AllChannels => _allChannels;

        internal AudioEngine Engine => _engine;

        public bool TryFindChannel(string path, out AudioChannel? channel)
        {
            if (string.IsNullOrEmpty(path))
            {
                channel = null;
                return false;
            }

            return _channelsByPath.TryGetValue(path, out channel);
        }

        public UniTask PlayAsync(AudioDefinition definition, CancellationToken cancellationToken = default) => _engine.PlayAsync(definition, cancellationToken);

        public void Stop(AudioChannel channel) => _engine.Stop(channel);

        public void StopAll() => _engine.StopAll();

        public void Dispose() => _engine.Dispose();

        private static void CollectDescendants(AudioChannel parent, List<AudioChannel> allChannels, List<AudioChannel> ownedChannels, Dictionary<string, AudioChannel> channelsByPath)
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
