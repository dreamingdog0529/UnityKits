using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace UnityKits.Foundation.Disposables
{
    public sealed class DisposableScope : IDisposable
    {
        private readonly object _lock = new object();
        private readonly List<IDisposable> _items = new List<IDisposable>();
        private bool _disposed;

        public static IDisposable Empty => EmptyDisposable.Instance;

        public int Count
        {
            get
            {
                lock (_lock)
                {
                    return _items.Count;
                }
            }
        }

        public bool IsDisposed
        {
            get
            {
                lock (_lock)
                {
                    return _disposed;
                }
            }
        }

        public static IDisposable Create(Action onDispose)
        {
            Throw.IfArgumentNull(onDispose);
            return new ActionDisposable(onDispose);
        }

        public static IDisposable Create<TState>(TState state, Action<TState> onDispose)
        {
            Throw.IfArgumentNull(onDispose);
            return new StateActionDisposable<TState>(state, onDispose);
        }

        public static IDisposable Combine(params IDisposable?[] disposables)
        {
            Throw.IfArgumentNull(disposables);

            var count = 0;
            for (var i = 0; i < disposables.Length; i++)
            {
                if (disposables[i] is not null)
                {
                    count++;
                }
            }

            if (count == 0)
            {
                return Empty;
            }

            var copy = new IDisposable[count];
            var index = 0;
            for (var i = 0; i < disposables.Length; i++)
            {
                var item = disposables[i];
                if (item is not null)
                {
                    copy[index++] = item;
                }
            }

            return new CombinedDisposable(copy);
        }

        public DisposableScope Add(IDisposable disposable)
        {
            Throw.IfArgumentNull(disposable);

            var shouldDisposeNow = false;
            lock (_lock)
            {
                if (_disposed)
                {
                    shouldDisposeNow = true;
                }
                else
                {
                    _items.Add(disposable);
                }
            }

            if (shouldDisposeNow)
            {
                disposable.Dispose();
            }

            return this;
        }

        public DisposableScope Add(Action onDispose)
        {
            Throw.IfArgumentNull(onDispose);
            return Add(Create(onDispose));
        }

        public DisposableScope Add<TState>(TState state, Action<TState> onDispose)
        {
            Throw.IfArgumentNull(onDispose);
            return Add(Create(state, onDispose));
        }

        public DisposableScope Clear()
        {
            IDisposable[]? snapshot = null;
            lock (_lock)
            {
                if (_items.Count > 0)
                {
                    snapshot = _items.ToArray();
                    _items.Clear();
                }
            }

            if (snapshot is not null)
            {
                DisposeAllLifo(snapshot);
            }

            return this;
        }

        public void Dispose()
        {
            IDisposable[]? snapshot = null;
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                if (_items.Count > 0)
                {
                    snapshot = _items.ToArray();
                    _items.Clear();
                }
            }

            if (snapshot is not null)
            {
                DisposeAllLifo(snapshot);
            }
        }

        private static void DisposeAllLifo(IDisposable[] items)
        {
            List<Exception>? exceptions = null;

            for (var i = items.Length - 1; i >= 0; i--)
            {
                try
                {
                    items[i].Dispose();
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }

            if (exceptions is null)
            {
                return;
            }

            if (exceptions.Count == 1)
            {
                ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            }

            throw new AggregateException(exceptions);
        }

        private sealed class EmptyDisposable : IDisposable
        {
            public static readonly EmptyDisposable Instance = new EmptyDisposable();

            private EmptyDisposable() { }

            public void Dispose() { }
        }

        private sealed class ActionDisposable : IDisposable
        {
            private Action? _onDispose;

            public ActionDisposable(Action onDispose)
            {
                _onDispose = onDispose;
            }

            public void Dispose()
            {
                var action = Interlocked.Exchange(ref _onDispose, null);
                action?.Invoke();
            }
        }

        private sealed class StateActionDisposable<TState> : IDisposable
        {
            private TState _state;
            private Action<TState>? _onDispose;

            public StateActionDisposable(TState state, Action<TState> onDispose)
            {
                _state = state;
                _onDispose = onDispose;
            }

            public void Dispose()
            {
                var action = Interlocked.Exchange(ref _onDispose, null);
                if (action is null)
                {
                    return;
                }

                var state = _state;
                _state = default!;
                action(state);
            }
        }

        private sealed class CombinedDisposable : IDisposable
        {
            private IDisposable[]? _disposables;

            public CombinedDisposable(IDisposable[] disposables)
            {
                _disposables = disposables;
            }

            public void Dispose()
            {
                var items = Interlocked.Exchange(ref _disposables, null);
                if (items is null)
                {
                    return;
                }

                DisposeAllLifo(items);
            }
        }
    }

    public static class DisposableScopeExtensions
    {
        public static T AddTo<T>(this T disposable, DisposableScope scope)
            where T : IDisposable
        {
            Throw.IfArgumentNull(disposable);
            Throw.IfArgumentNull(scope);

            scope.Add(disposable);
            return disposable;
        }
    }
}
