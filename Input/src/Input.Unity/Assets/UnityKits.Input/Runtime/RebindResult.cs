#nullable enable
using System;

namespace UnityKits.Input
{
    /// <summary>対話的リバインドの結果種別</summary>
    public enum RebindStatus
    {
        /// <summary>新しいバインディングが適用され、保存された</summary>
        Completed,

        /// <summary>ESC や呼び出し側のキャンセルで取り消された。バインディングは変わらない</summary>
        Canceled,

        /// <summary>他のバインディングと競合したため、元のバインディングに戻した</summary>
        Conflict,

        /// <summary>対象バインディングのコントロールスキームで使えないデバイスの入力だったため、元のバインディングに戻した</summary>
        DeviceMismatch,
    }

    /// <summary>対話的リバインドの結果</summary>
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
