using System;
using System.Globalization;

namespace SignalRouter.Contracts
{
    public readonly struct SourceRevision : IEquatable<SourceRevision>, IComparable<SourceRevision>
    {
        public SourceRevision(ulong value)
        {
            Value = value;
        }

        public ulong Value { get; }

        public int CompareTo(SourceRevision other) => Value.CompareTo(other.Value);

        public bool Equals(SourceRevision other) => Value == other.Value;

        public override bool Equals(object? obj) => obj is SourceRevision other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

        public static bool operator ==(SourceRevision left, SourceRevision right) =>
            left.Equals(right);

        public static bool operator !=(SourceRevision left, SourceRevision right) =>
            !left.Equals(right);

        public static bool operator <(SourceRevision left, SourceRevision right) =>
            left.Value < right.Value;

        public static bool operator >(SourceRevision left, SourceRevision right) =>
            left.Value > right.Value;

        public static bool operator <=(SourceRevision left, SourceRevision right) =>
            left.Value <= right.Value;

        public static bool operator >=(SourceRevision left, SourceRevision right) =>
            left.Value >= right.Value;
    }

    public readonly struct LogicalOrder : IEquatable<LogicalOrder>, IComparable<LogicalOrder>
    {
        public LogicalOrder(ulong value)
        {
            Value = value;
        }

        public ulong Value { get; }

        public int CompareTo(LogicalOrder other) => Value.CompareTo(other.Value);

        public bool Equals(LogicalOrder other) => Value == other.Value;

        public override bool Equals(object? obj) => obj is LogicalOrder other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

        public static bool operator ==(LogicalOrder left, LogicalOrder right) => left.Equals(right);

        public static bool operator !=(LogicalOrder left, LogicalOrder right) =>
            !left.Equals(right);

        public static bool operator <(LogicalOrder left, LogicalOrder right) =>
            left.Value < right.Value;

        public static bool operator >(LogicalOrder left, LogicalOrder right) =>
            left.Value > right.Value;

        public static bool operator <=(LogicalOrder left, LogicalOrder right) =>
            left.Value <= right.Value;

        public static bool operator >=(LogicalOrder left, LogicalOrder right) =>
            left.Value >= right.Value;
    }

    public readonly struct ViewSequence : IEquatable<ViewSequence>, IComparable<ViewSequence>
    {
        public ViewSequence(ulong value)
        {
            Value = value;
        }

        public ulong Value { get; }

        public int CompareTo(ViewSequence other) => Value.CompareTo(other.Value);

        public bool Equals(ViewSequence other) => Value == other.Value;

        public override bool Equals(object? obj) => obj is ViewSequence other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

        public static bool operator ==(ViewSequence left, ViewSequence right) => left.Equals(right);

        public static bool operator !=(ViewSequence left, ViewSequence right) =>
            !left.Equals(right);

        public static bool operator <(ViewSequence left, ViewSequence right) =>
            left.Value < right.Value;

        public static bool operator >(ViewSequence left, ViewSequence right) =>
            left.Value > right.Value;

        public static bool operator <=(ViewSequence left, ViewSequence right) =>
            left.Value <= right.Value;

        public static bool operator >=(ViewSequence left, ViewSequence right) =>
            left.Value >= right.Value;
    }

    public readonly struct EvidenceSequence
        : IEquatable<EvidenceSequence>,
            IComparable<EvidenceSequence>
    {
        public EvidenceSequence(ulong value)
        {
            Value = value;
        }

        public ulong Value { get; }

        public int CompareTo(EvidenceSequence other) => Value.CompareTo(other.Value);

        public bool Equals(EvidenceSequence other) => Value == other.Value;

        public override bool Equals(object? obj) => obj is EvidenceSequence other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

        public static bool operator ==(EvidenceSequence left, EvidenceSequence right) =>
            left.Equals(right);

        public static bool operator !=(EvidenceSequence left, EvidenceSequence right) =>
            !left.Equals(right);

        public static bool operator <(EvidenceSequence left, EvidenceSequence right) =>
            left.Value < right.Value;

        public static bool operator >(EvidenceSequence left, EvidenceSequence right) =>
            left.Value > right.Value;

        public static bool operator <=(EvidenceSequence left, EvidenceSequence right) =>
            left.Value <= right.Value;

        public static bool operator >=(EvidenceSequence left, EvidenceSequence right) =>
            left.Value >= right.Value;
    }
}
