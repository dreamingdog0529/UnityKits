using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using R3;

namespace UnityKits.Foundation.Time
{
    public sealed class Time<TChannels> : IDisposable
        where TChannels : class, new()
    {
        private const float MinDeltaTime = 0f;

        private readonly TimeChannel[] _channels;
        private readonly TimeChannel[] _rootChannels;
        private readonly ReadOnlyCollection<TimeChannel> _allChannels;
        private readonly Dictionary<string, TimeChannel> _channelsByPath;
        private readonly ReactiveProperty<bool> _isGloballyPausedProperty;
        private bool _isGloballyPaused;
        private bool _disposed;

        public Time()
        {
            Channels = new TChannels();
            (_channels, _rootChannels, _channelsByPath) = TimeChannelTree.Build(Channels);
            _allChannels = Array.AsReadOnly(_channels);
            _isGloballyPausedProperty = new ReactiveProperty<bool>(false);
        }

        public TChannels Channels { get; }

        public IReadOnlyList<TimeChannel> AllChannels => _allChannels;

        public ReadOnlyReactiveProperty<bool> IsGloballyPaused => _isGloballyPausedProperty;

        public bool TryGetChannel(string path, [NotNullWhen(true)] out TimeChannel? channel)
        {
            if (string.IsNullOrEmpty(path))
            {
                channel = null;
                return false;
            }

            return _channelsByPath.TryGetValue(path, out channel);
        }

        public void PauseAll()
        {
            SetGloballyPaused(true);
        }

        public void ResumeAll()
        {
            SetGloballyPaused(false);
        }

        public void Tick(float unscaledDeltaTime)
        {
            ThrowIfDisposed();
            ValidateDeltaTime(unscaledDeltaTime);

            var channels = _channels;
            for (var i = 0; i < channels.Length; i++)
            {
                channels[i].Advance(unscaledDeltaTime);
            }
        }

        public void StepFrame(float unscaledDeltaTime)
        {
            ThrowIfDisposed();
            ValidateDeltaTime(unscaledDeltaTime);

            var channels = _channels;
            for (var i = 0; i < channels.Length; i++)
            {
                channels[i].Step(unscaledDeltaTime);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isGloballyPausedProperty.Dispose();

            var channels = _channels;
            for (var i = 0; i < channels.Length; i++)
            {
                channels[i].Dispose();
            }
        }

        private void SetGloballyPaused(bool paused)
        {
            ThrowIfDisposed();

            if (_isGloballyPaused == paused)
            {
                return;
            }

            _isGloballyPaused = paused;
            _isGloballyPausedProperty.Value = paused;

            var roots = _rootChannels;
            for (var i = 0; i < roots.Length; i++)
            {
                roots[i].SetGlobalPaused(paused);
            }
        }

        private static void ValidateDeltaTime(float unscaledDeltaTime)
        {
            if (float.IsNaN(unscaledDeltaTime) || float.IsInfinity(unscaledDeltaTime) || unscaledDeltaTime < MinDeltaTime)
            {
                throw new ArgumentOutOfRangeException(nameof(unscaledDeltaTime), unscaledDeltaTime, "Delta time must be a non-negative finite number.");
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(Time<TChannels>));
            }
        }
    }
}
