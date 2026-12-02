#nullable enable
using System;

namespace UnityKits.Input
{
    public enum RebindStatus
    {
        Completed,

        Canceled,

        Conflict,

        DeviceMismatch,
    }

    public readonly struct RebindResult : IEquatable<RebindResult>
    {
        public RebindResult(RebindStatus status, string? newPath, InputBindingConflict? conflict)
        {
            Status = status;
            NewPath = newPath;
            Conflict = conflict;
        }

        public RebindStatus Status { get; }

        public string? NewPath { get; }

        public InputBindingConflict? Conflict { get; }

        public static RebindResult Completed(string newPath) => new(RebindStatus.Completed, newPath, null);

        public static RebindResult Canceled => new(RebindStatus.Canceled, null, null);

        public static RebindResult Conflicted(InputBindingConflict conflict) => new(RebindStatus.Conflict, null, conflict);

        public static RebindResult DeviceMismatch(string newPath) => new(RebindStatus.DeviceMismatch, newPath, null);

        public bool Equals(RebindResult other)
        {
            return Status == other.Status && NewPath == other.NewPath && Conflict.Equals(other.Conflict);
        }

        public override bool Equals(object? obj)
        {
            return obj is RebindResult other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Status, NewPath, Conflict);
        }

        public static bool operator ==(RebindResult left, RebindResult right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(RebindResult left, RebindResult right)
        {
            return !left.Equals(right);
        }
    }
}
