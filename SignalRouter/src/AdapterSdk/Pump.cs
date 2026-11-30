using System;
using System.Globalization;
using SignalRouter.Contracts;

namespace SignalRouter.AdapterSdk
{
    public readonly struct FramePhase : IEquatable<FramePhase>
    {
        private readonly string? _value;

        public FramePhase(string value)
        {
            this._value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static FramePhase Update => new FramePhase("Update");

        public static FramePhase LateUpdate => new FramePhase("LateUpdate");

        public bool IsDefault => _value == null;

        public string Value =>
            _value ?? throw new InvalidOperationException("A default FramePhase carries no value.");

        public bool Equals(FramePhase other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is FramePhase other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(FramePhase left, FramePhase right) => left.Equals(right);

        public static bool operator !=(FramePhase left, FramePhase right) => !left.Equals(right);
    }

    public readonly struct LogicalTime : IEquatable<LogicalTime>, IComparable<LogicalTime>
    {
        public LogicalTime(long value)
        {
            Value = value;
        }

        public long Value { get; }

        public int CompareTo(LogicalTime other) => Value.CompareTo(other.Value);

        public bool Equals(LogicalTime other) => Value == other.Value;

        public override bool Equals(object? obj) => obj is LogicalTime other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

        public static bool operator ==(LogicalTime left, LogicalTime right) => left.Equals(right);

        public static bool operator !=(LogicalTime left, LogicalTime right) => !left.Equals(right);

        public static bool operator <(LogicalTime left, LogicalTime right) =>
            left.Value < right.Value;

        public static bool operator >(LogicalTime left, LogicalTime right) =>
            left.Value > right.Value;

        public static bool operator <=(LogicalTime left, LogicalTime right) =>
            left.Value <= right.Value;

        public static bool operator >=(LogicalTime left, LogicalTime right) =>
            left.Value >= right.Value;
    }

    public interface IMonotonicClock
    {
        long Now { get; }
    }

    public readonly struct PumpBudget
    {
        public PumpBudget(
            int maxTurns,
            long deadline,
            LogicalTime logicalNow,
            FramePhase framePhase
        )
        {
            if (maxTurns < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxTurns),
                    "A pump processes at least one turn."
                );
            }

            if (framePhase.IsDefault)
            {
                throw new ArgumentException("A pump requires a frame phase.", nameof(framePhase));
            }

            MaxTurns = maxTurns;
            Deadline = deadline;
            LogicalNow = logicalNow;
            FramePhase = framePhase;
        }

        public int MaxTurns { get; }

        public long Deadline { get; }

        public LogicalTime LogicalNow { get; }

        public FramePhase FramePhase { get; }
    }

    public readonly struct PumpReport
    {
        public PumpReport(
            int turnsExecuted,
            bool workRemaining,
            int controlQueueDepth,
            int sourcePublicationQueueDepth,
            int mutationQueueDepth,
            bool awaitingAdapterCompletion,
            FramePhase? awaitingFramePhase
        )
        {
            if (
                turnsExecuted < 0
                || controlQueueDepth < 0
                || sourcePublicationQueueDepth < 0
                || mutationQueueDepth < 0
            )
            {
                throw new ArgumentOutOfRangeException(
                    nameof(turnsExecuted),
                    "Report counts must not be negative."
                );
            }

            if (awaitingFramePhase.HasValue && awaitingFramePhase.Value.IsDefault)
            {
                throw new ArgumentException(
                    "A present awaited phase must be non-default.",
                    nameof(awaitingFramePhase)
                );
            }

            TurnsExecuted = turnsExecuted;
            WorkRemaining = workRemaining;
            ControlQueueDepth = controlQueueDepth;
            SourcePublicationQueueDepth = sourcePublicationQueueDepth;
            MutationQueueDepth = mutationQueueDepth;
            AwaitingAdapterCompletion = awaitingAdapterCompletion;
            AwaitingFramePhase = awaitingFramePhase;
        }

        public int TurnsExecuted { get; }

        public bool WorkRemaining { get; }

        public int ControlQueueDepth { get; }

        public int SourcePublicationQueueDepth { get; }

        public int MutationQueueDepth { get; }

        public bool AwaitingAdapterCompletion { get; }

        public FramePhase? AwaitingFramePhase { get; }
    }
}
