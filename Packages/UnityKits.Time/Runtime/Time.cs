using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace UnityKits.Time
{
    public sealed class Time<TChannels>
        where TChannels : class, ITimeChannelSet, new()
    {
        private const float MinDeltaTime = 0f;

        private static readonly ReadOnlyCollection<TimeChannel> _emptyChannels = Array.AsReadOnly(Array.Empty<TimeChannel>());

        private readonly TimeChannel[] _channels;
        private readonly TimeChannel[] _rootChannels;
        private readonly ReadOnlyCollection<TimeChannel> _allChannels;
        private readonly Dictionary<string, TimeChannel> _channelsByPath;
        private bool _isGloballyPaused;

        public Time()
        {
            Channels = new TChannels();
            var roots = Channels.GetRootChannels() ?? throw new InvalidOperationException($"Channel set '{typeof(TChannels).FullName}' returned null root channels.");
            _rootChannels = roots;

            var flattened = new List<TimeChannel>(roots.Length);
            var byPath = new Dictionary<string, TimeChannel>(roots.Length, StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < roots.Length; i++)
            {
                var root = roots[i];
                if (root is null)
                {
                    throw new InvalidOperationException($"Channel set '{typeof(TChannels).FullName}' contains a null root channel.");
                }

                CollectChannel(root, flattened, byPath);
            }

            _channels = flattened.Count == 0 ? Array.Empty<TimeChannel>() : flattened.ToArray();
            _allChannels = _channels.Length == 0 ? _emptyChannels : Array.AsReadOnly(_channels);
            _channelsByPath = byPath;
        }

        public TChannels Channels { get; }

        public IReadOnlyList<TimeChannel> AllChannels => _allChannels;

        public bool IsGloballyPaused
        {
            get => _isGloballyPaused;
            set
            {
                if (_isGloballyPaused == value)
                {
                    return;
                }

                _isGloballyPaused = value;
                IsGloballyPausedChanged?.Invoke(value);

                var roots = _rootChannels;
                for (var i = 0; i < roots.Length; i++)
                {
                    roots[i].SetGlobalPaused(value);
                }
            }
        }

        public event Action<bool>? IsGloballyPausedChanged;

        public bool TryGetChannel(string path, [NotNullWhen(true)] out TimeChannel? channel)
        {
            if (string.IsNullOrEmpty(path))
            {
                channel = null;
                return false;
            }

            return _channelsByPath.TryGetValue(path, out channel);
        }

        public void PauseAll() => IsGloballyPaused = true;

        public void ResumeAll() => IsGloballyPaused = false;

        public void Tick(float unscaledDeltaTime)
        {
            if (!(unscaledDeltaTime >= MinDeltaTime && unscaledDeltaTime < float.PositiveInfinity))
            {
                throw CreateInvalidDeltaTimeException(unscaledDeltaTime);
            }

            var channels = _channels;
            for (var i = 0; i < channels.Length; i++)
            {
                channels[i].Advance(unscaledDeltaTime);
            }
        }

        public void StepFrame(float unscaledDeltaTime)
        {
            if (!(unscaledDeltaTime >= MinDeltaTime && unscaledDeltaTime < float.PositiveInfinity))
            {
                throw CreateInvalidDeltaTimeException(unscaledDeltaTime);
            }

            var channels = _channels;
            for (var i = 0; i < channels.Length; i++)
            {
                channels[i].Step(unscaledDeltaTime);
            }
        }

        private static void CollectChannel(TimeChannel channel, List<TimeChannel> flattened, Dictionary<string, TimeChannel> byPath)
        {
            channel.MarkAttached();

            if (byPath.ContainsKey(channel.Path))
            {
                throw new InvalidOperationException($"Duplicate channel path '{channel.Path}' on '{typeof(TChannels).FullName}'.");
            }

            byPath.Add(channel.Path, channel);
            flattened.Add(channel);

            var children = channel.ChildArray;
            for (var i = 0; i < children.Length; i++)
            {
                var child = children[i];
                if (child is null)
                {
                    throw new InvalidOperationException($"Channel '{channel.Path}' on '{typeof(TChannels).FullName}' contains a null child channel.");
                }

                CollectChannel(child, flattened, byPath);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ArgumentOutOfRangeException CreateInvalidDeltaTimeException(float unscaledDeltaTime)
        {
            return new ArgumentOutOfRangeException(nameof(unscaledDeltaTime), unscaledDeltaTime, "Delta time must be a non-negative finite number.");
        }
    }
}
