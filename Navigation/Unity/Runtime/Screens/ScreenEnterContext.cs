using System;
using System.Diagnostics.CodeAnalysis;

namespace UnityKits.Navigation
{
    public sealed class ScreenEnterContext
    {
        private readonly object? _restoredState;

        internal ScreenEnterContext(bool isHistoryReturn, object? restoredState)
        {
            IsHistoryReturn = isHistoryReturn;
            _restoredState = restoredState;
        }

        public bool IsHistoryReturn { get; }

        public bool TryGetRestoredState<TState>([MaybeNullWhen(false)] out TState state)
        {
            if (_restoredState is TState typed)
            {
                state = typed;
                return true;
            }

            state = default;
            return false;
        }
    }

    public readonly struct ScreenTransitionEvent : IEquatable<ScreenTransitionEvent>
    {
        public ScreenTransitionEvent(NavigationMode mode, ScreenRoute? from, ScreenRoute? to, int stackCount)
        {
            Mode = mode;
            From = from;
            To = to;
            StackCount = stackCount;
        }

        public NavigationMode Mode { get; }

        public ScreenRoute? From { get; }

        public ScreenRoute? To { get; }

        public int StackCount { get; }

        public bool Equals(ScreenTransitionEvent other) =>
            Mode == other.Mode
            && ReferenceEquals(From, other.From)
            && ReferenceEquals(To, other.To)
            && StackCount == other.StackCount;

        public override bool Equals(object? obj) => obj is ScreenTransitionEvent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Mode, From, To, StackCount);

        public static bool operator ==(ScreenTransitionEvent left, ScreenTransitionEvent right) => left.Equals(right);

        public static bool operator !=(ScreenTransitionEvent left, ScreenTransitionEvent right) => !left.Equals(right);
    }
}
