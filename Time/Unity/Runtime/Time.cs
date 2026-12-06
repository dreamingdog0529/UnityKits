using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;

namespace UnityKits.Time
{
    public sealed class Time<TChannels>
        where TChannels : class, ITimeChannelSet, new()
    {
        private const float MinDeltaTime = 0f;

        private static readonly ReadOnlyCollection<TimeChannel> _emptyChannels = Array.AsReadOnly(
            Array.Empty<TimeChannel>()
        );

        private readonly TimeChannel[] _channels;
        private readonly TimeChannel[] _rootChannels;
        private readonly ReadOnlyCollection<TimeChannel> _allChannels;
        private readonly Dictionary<string, TimeChannel> _channelsByPath;
        private bool _isGloballyPausedExplicit;
        private int _globalPauseScopeCount;

        public Time()
        {
            Channels = new TChannels();
            var roots = Channels.GetRootChannels()
                ?? throw new InvalidOperationException(
                    $"Channel set '{typeof(TChannels).FullName}' returned null root channels."
                );
            _rootChannels = roots;

            var flattened = new List<TimeChannel>(roots.Length);
            var byPath = new Dictionary<string, TimeChannel>(roots.Length, StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < roots.Length; i++)
            {
                var root = roots[i];
                if (root is null)
                {
                    throw new InvalidOperationException(
                        $"Channel set '{typeof(TChannels).FullName}' contains a null root channel."
                    );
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
            get => _isGloballyPausedExplicit || _globalPauseScopeCount > 0;
            set
            {
                var wasPaused = IsGloballyPaused;
                _isGloballyPausedExplicit = value;
                NotifyGlobalPauseChangeIfNeeded(wasPaused);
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

        public Time<TChannels> PauseAll()
        {
            IsGloballyPaused = true;
            return this;
        }

        public Time<TChannels> ResumeAll()
        {
            IsGloballyPaused = false;
            return this;
        }

        public Time<TChannels> SetGloballyPaused(bool paused)
        {
            IsGloballyPaused = paused;
            return this;
        }

        public Time<TChannels> ResetAll()
        {
            IsGloballyPaused = false;

            var channels = _channels;
            for (var i = 0; i < channels.Length; i++)
            {
                channels[i].Reset();
            }

            return this;
        }

        public IDisposable PauseAllScope()
        {
            var wasPaused = IsGloballyPaused;
            _globalPauseScopeCount++;
            NotifyGlobalPauseChangeIfNeeded(wasPaused);
            return new GlobalPauseScopeHandle(this);
        }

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

        private void ReleaseGlobalPauseScope()
        {
            var wasPaused = IsGloballyPaused;
            _globalPauseScopeCount--;
            NotifyGlobalPauseChangeIfNeeded(wasPaused);
        }

        private void NotifyGlobalPauseChangeIfNeeded(bool wasPaused)
        {
            var isNowPaused = IsGloballyPaused;
            if (wasPaused == isNowPaused)
            {
                return;
            }

            IsGloballyPausedChanged?.Invoke(isNowPaused);

            var roots = _rootChannels;
            for (var i = 0; i < roots.Length; i++)
            {
                roots[i].SetGlobalPaused(isNowPaused);
            }
        }

        private static void CollectChannel(
            TimeChannel channel,
            List<TimeChannel> flattened,
            Dictionary<string, TimeChannel> byPath
        )
        {
            channel.MarkAttached();

            if (byPath.ContainsKey(channel.Path))
            {
                throw new InvalidOperationException(
                    $"Duplicate channel path '{channel.Path}' on '{typeof(TChannels).FullName}'."
                );
            }

            byPath.Add(channel.Path, channel);
            flattened.Add(channel);

            var children = channel.ChildArray;
            for (var i = 0; i < children.Length; i++)
            {
                var child = children[i];
                if (child is null)
                {
                    throw new InvalidOperationException(
                        $"Channel '{channel.Path}' on '{typeof(TChannels).FullName}' contains a null child channel."
                    );
                }

                CollectChannel(child, flattened, byPath);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ArgumentOutOfRangeException CreateInvalidDeltaTimeException(float unscaledDeltaTime)
        {
            return new ArgumentOutOfRangeException(
                nameof(unscaledDeltaTime),
                unscaledDeltaTime,
                "Delta time must be a non-negative finite number."
            );
        }

        private sealed class GlobalPauseScopeHandle : IDisposable
        {
            private Time<TChannels>? _time;

            public GlobalPauseScopeHandle(Time<TChannels> time)
            {
                _time = time;
            }

            public void Dispose()
            {
                var time = Interlocked.Exchange(ref _time, null);
                time?.ReleaseGlobalPauseScope();
            }
        }
    }
}
