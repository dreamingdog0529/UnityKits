using System.Diagnostics.CodeAnalysis;

namespace UnityKits.SceneScope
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
}
