using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Input
{
    public sealed class BackInputRouter
    {
        public const int ScreenPriority = 100;
        public const int ScenePriority = 0;

        private readonly List<HandlerEntry> _entries = new();
        private readonly List<HandlerEntry> _dispatchBuffer = new();
        private long _nextSequence;
        private int _dispatching;

        public bool IsDispatching => Volatile.Read(ref _dispatching) != 0;

        public int HandlerCount => _entries.Count;

        public event Action<bool>? Dispatched;

        public IDisposable Register(int priority, Func<CancellationToken, ValueTask<bool>> handler)
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            var entry = new HandlerEntry(this, priority, ++_nextSequence, handler);
            InsertSorted(entry);
            return entry;
        }

        public IDisposable Register(int priority, Func<bool> handler)
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            return Register(priority, _ => new ValueTask<bool>(handler()));
        }

        public IDisposable RegisterScreen(Func<CancellationToken, ValueTask<bool>> handler)
        {
            return Register(ScreenPriority, handler);
        }

        public IDisposable RegisterScreen(Func<bool> handler)
        {
            return Register(ScreenPriority, handler);
        }

        public IDisposable RegisterScene(Func<CancellationToken, ValueTask<bool>> handler)
        {
            return Register(ScenePriority, handler);
        }

        public IDisposable RegisterScene(Func<bool> handler)
        {
            return Register(ScenePriority, handler);
        }

        public async ValueTask<bool> DispatchAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.CompareExchange(ref _dispatching, 1, 0) != 0)
                return false;

            var handled = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                _dispatchBuffer.Clear();
                for (var i = 0; i < _entries.Count; i++)
                {
                    _dispatchBuffer.Add(_entries[i]);
                }

                for (var i = 0; i < _dispatchBuffer.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var entry = _dispatchBuffer[i];
                    if (entry.IsDisposed)
                        continue;

                    if (await entry.Handler(cancellationToken))
                    {
                        handled = true;
                        break;
                    }
                }
            }
            finally
            {
                _dispatchBuffer.Clear();
                Volatile.Write(ref _dispatching, 0);
            }

            Dispatched?.Invoke(handled);
            return handled;
        }

        private void InsertSorted(HandlerEntry entry)
        {
            // 優先度が高い順、同一優先度内は後入れ先出し（LIFO: Sequence が大きいほど先頭）
            var index = 0;
            while (index < _entries.Count)
            {
                var current = _entries[index];
                if (
                    entry.Priority > current.Priority
                    || (entry.Priority == current.Priority && entry.Sequence > current.Sequence)
                )
                {
                    break;
                }

                index++;
            }

            _entries.Insert(index, entry);
        }

        private void Remove(HandlerEntry entry)
        {
            _entries.Remove(entry);
        }

        private sealed class HandlerEntry : IDisposable
        {
            private BackInputRouter? _router;

            internal HandlerEntry(
                BackInputRouter router,
                int priority,
                long sequence,
                Func<CancellationToken, ValueTask<bool>> handler
            )
            {
                _router = router;
                Priority = priority;
                Sequence = sequence;
                Handler = handler;
            }

            internal int Priority { get; }

            internal long Sequence { get; }

            internal Func<CancellationToken, ValueTask<bool>> Handler { get; }

            internal bool IsDisposed => Volatile.Read(ref _router) is null;

            public void Dispose()
            {
                var router = Interlocked.Exchange(ref _router, null);
                router?.Remove(this);
            }
        }
    }
}
