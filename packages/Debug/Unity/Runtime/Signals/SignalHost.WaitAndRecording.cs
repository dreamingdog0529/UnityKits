using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Signals
{
    public sealed partial class SignalHost
    {
        public Task<bool> WaitForAsync(
            Func<SignalStateSnapshot, bool> predicate,
            TimeSpan timeout,
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            if (predicate is null)
            {
                throw new ArgumentNullException(nameof(predicate));
            }

            if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(timeout),
                    timeout,
                    "Timeout must be non-negative or Infinite."
                );
            }

            return _waiter.WaitForAsync(CaptureSnapshot, predicate, timeout, cancellationToken);
        }

        public Task<bool> WaitForNodeAsync(
            string nodeId,
            SignalValue? expectedValue = null,
            bool? expectedEnabled = null,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default
        )
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("Node id must not be empty or whitespace.", nameof(nodeId));
            }

            return WaitForAsync(
                snapshot =>
                {
                    if (!snapshot.TryGetNode(nodeId, out var node))
                    {
                        return false;
                    }

                    if (expectedEnabled.HasValue && node.IsEnabled != expectedEnabled.Value)
                    {
                        return false;
                    }

                    if (expectedValue.HasValue && !node.Value.Equals(expectedValue.Value))
                    {
                        return false;
                    }

                    return true;
                },
                timeout ?? TimeSpan.FromSeconds(5),
                cancellationToken
            );
        }

        public string StartRecording(string? recordingId = null)
        {
            ThrowIfDisposed();
            if (recordingId is not null && string.IsNullOrWhiteSpace(recordingId))
            {
                throw new ArgumentException("Recording id must not be empty or whitespace.", nameof(recordingId));
            }

            var initialSnapshot = CaptureSnapshot();
            string id;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_activeRecording is not null)
                {
                    throw new InvalidOperationException("A recording session is already active.");
                }

                id = recordingId
                    ?? string.Concat(
                        "rec-",
                        Interlocked.Increment(ref _nextRecordingSeq).ToString(CultureInfo.InvariantCulture)
                    );
                _activeRecording = new ActiveRecording(id, _timeProvider.GetUtcNow(), initialSnapshot);
            }

            IsRecordingChanged?.Invoke(true);
            Changed?.Invoke();
            return id;
        }

        public SignalRecording StopRecording()
        {
            ThrowIfDisposed();
            var finalSnapshot = CaptureSnapshot();
            ActiveRecording active;
            lock (_gate)
            {
                if (_activeRecording is null)
                {
                    throw new InvalidOperationException("No recording session is currently active.");
                }

                active = _activeRecording;
                _activeRecording = null;
                _lastRecordingId = active.Id;
            }

            var recording = new SignalRecording(
                active.Id,
                active.StartedAtUtc,
                _timeProvider.GetUtcNow(),
                active.InitialSnapshot,
                finalSnapshot,
                active.Steps
            );

            try
            {
                _recordingStore?.Save(recording);
            }
            finally
            {
                IsRecordingChanged?.Invoke(false);
                Changed?.Invoke();
            }

            return recording;
        }

        private sealed class ActiveRecording
        {
            public ActiveRecording(string id, DateTimeOffset startedAtUtc, SignalStateSnapshot initialSnapshot)
            {
                Id = id;
                StartedAtUtc = startedAtUtc;
                InitialSnapshot = initialSnapshot;
            }

            public string Id { get; }

            public DateTimeOffset StartedAtUtc { get; }

            public SignalStateSnapshot InitialSnapshot { get; }

            public List<SignalRecordingStep> Steps { get; } = new();
        }
    }
}
