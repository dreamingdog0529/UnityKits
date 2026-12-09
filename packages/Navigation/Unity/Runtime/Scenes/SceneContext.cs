using System;
using System.Diagnostics.CodeAnalysis;

namespace UnityKits.Navigation
{
    public sealed class SceneEnterContext
    {
        private readonly object? _restoredState;
        private readonly object? _argument;

        internal SceneEnterContext(
            SceneSource scene,
            NavigationMode mode,
            SceneSource? from,
            object? restoredState,
            object? argument
        )
        {
            Scene = scene;
            Mode = mode;
            From = from;
            _restoredState = restoredState;
            _argument = argument;
        }

        public SceneSource Scene { get; }

        public NavigationMode Mode { get; }

        public SceneSource? From { get; }

        public bool IsBackNavigation => Mode == NavigationMode.Back;

        internal object? RestoredState => _restoredState;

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

        public bool TryGetArgument<TArg>([MaybeNullWhen(false)] out TArg argument)
        {
            if (_argument is TArg typed)
            {
                argument = typed;
                return true;
            }

            argument = default;
            return false;
        }
    }

    public sealed class SceneExitContext
    {
        internal SceneExitContext(SceneSource scene, NavigationMode mode, SceneSource? to)
        {
            Scene = scene;
            Mode = mode;
            To = to;
        }

        public SceneSource Scene { get; }

        public NavigationMode Mode { get; }

        public SceneSource? To { get; }
    }

    public readonly struct SceneTransitionEvent : IEquatable<SceneTransitionEvent>
    {
        public SceneTransitionEvent(NavigationMode mode, SceneSource? from, SceneSource? to, int stackCount)
        {
            Mode = mode;
            From = from;
            To = to;
            StackCount = stackCount;
        }

        public NavigationMode Mode { get; }

        public SceneSource? From { get; }

        public SceneSource? To { get; }

        public int StackCount { get; }

        public bool Equals(SceneTransitionEvent other) =>
            Mode == other.Mode && Equals(From, other.From) && Equals(To, other.To) && StackCount == other.StackCount;

        public override bool Equals(object? obj) => obj is SceneTransitionEvent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Mode, From, To, StackCount);

        public static bool operator ==(SceneTransitionEvent left, SceneTransitionEvent right) => left.Equals(right);

        public static bool operator !=(SceneTransitionEvent left, SceneTransitionEvent right) => !left.Equals(right);
    }
}
