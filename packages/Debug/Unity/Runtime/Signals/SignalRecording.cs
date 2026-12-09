using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace UnityKits.Debug.Signals
{
    public sealed class SignalRecordingStep
    {
        public SignalRecordingStep(TimeSpan elapsed, SignalCommand command, SignalResult result)
        {
            Elapsed = elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
            Command = command ?? throw new ArgumentNullException(nameof(command));
            Result = result;
        }

        public TimeSpan Elapsed { get; }

        public SignalCommand Command { get; }

        public SignalResult Result { get; }
    }

    public sealed class SignalRecording
    {
        public SignalRecording(
            string id,
            DateTimeOffset startedAtUtc,
            DateTimeOffset endedAtUtc,
            SignalStateSnapshot initialSnapshot,
            SignalStateSnapshot finalSnapshot,
            IReadOnlyList<SignalRecordingStep> steps
        )
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Recording id must not be empty or whitespace.", nameof(id));
            }

            Id = id;
            StartedAtUtc = startedAtUtc;
            EndedAtUtc = endedAtUtc;
            InitialSnapshot = initialSnapshot ?? throw new ArgumentNullException(nameof(initialSnapshot));
            FinalSnapshot = finalSnapshot ?? throw new ArgumentNullException(nameof(finalSnapshot));
            if (steps is null)
            {
                throw new ArgumentNullException(nameof(steps));
            }

            var copy = new SignalRecordingStep[steps.Count];
            for (var i = 0; i < steps.Count; i++)
            {
                copy[i] = steps[i] ?? throw new ArgumentException("Steps must not contain null.", nameof(steps));
            }

            Steps = Array.AsReadOnly(copy);
        }

        public string Id { get; }

        public DateTimeOffset StartedAtUtc { get; }

        public DateTimeOffset EndedAtUtc { get; }

        public SignalStateSnapshot InitialSnapshot { get; }

        public SignalStateSnapshot FinalSnapshot { get; }

        public IReadOnlyList<SignalRecordingStep> Steps { get; }
    }

    public interface ISignalRecordingStore
    {
        void Save(SignalRecording recording);

        bool TryGet(string id, [NotNullWhen(true)] out SignalRecording? recording);

        IReadOnlyList<string> ListIds();
    }

    public sealed class InMemorySignalRecordingStore : ISignalRecordingStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, SignalRecording> _recordings = new(StringComparer.Ordinal);
        private readonly List<string> _order = new();

        public void Save(SignalRecording recording)
        {
            if (recording is null)
            {
                throw new ArgumentNullException(nameof(recording));
            }

            lock (_gate)
            {
                if (!_recordings.ContainsKey(recording.Id))
                {
                    _order.Add(recording.Id);
                }

                _recordings[recording.Id] = recording;
            }
        }

        public bool TryGet(string id, [NotNullWhen(true)] out SignalRecording? recording)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                recording = null;
                return false;
            }

            lock (_gate)
            {
                return _recordings.TryGetValue(id, out recording);
            }
        }

        public IReadOnlyList<string> ListIds()
        {
            lock (_gate)
            {
                return _order.Count == 0 ? Array.Empty<string>() : _order.ToArray();
            }
        }
    }
}
