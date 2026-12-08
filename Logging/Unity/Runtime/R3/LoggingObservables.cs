using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;
using R3;

namespace UnityKits.Logging
{
    // コア側に Subject や ReactiveProperty を常駐させず、購読中のみ C# event へ接続する
    internal abstract class EventObservableBase<TSource, TValue> : Observable<TValue>
    {
        protected readonly TSource Source;

        protected EventObservableBase(TSource source)
        {
            Source = source;
        }
    }

    internal sealed class LogBufferAddedObservable : EventObservableBase<LogBuffer, LogEntry>
    {
        public LogBufferAddedObservable(LogBuffer buffer)
            : base(buffer) { }

        protected override IDisposable SubscribeCore(Observer<LogEntry> observer) => new Subscription(Source, observer);

        private sealed class Subscription : IDisposable
        {
            private readonly object _gate = new();
            private LogBuffer? _buffer;
            private Observer<LogEntry>? _observer;
            private bool _disposed;

            public Subscription(LogBuffer buffer, Observer<LogEntry> observer)
            {
                _buffer = buffer;
                _observer = observer;
                buffer.Added += OnAdded;
            }

            private void OnAdded(LogEntry entry)
            {
                lock (_gate)
                {
                    if (_disposed || _observer is null)
                    {
                        return;
                    }

                    if (_observer.IsDisposed)
                    {
                        Dispose();
                        return;
                    }

                    _observer.OnNext(entry);
                }
            }

            public void Dispose()
            {
                LogBuffer? buffer;
                lock (_gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    buffer = _buffer;
                    _buffer = null;
                    _observer = null;
                }

                if (buffer is not null)
                {
                    buffer.Added -= OnAdded;
                }
            }
        }
    }

    internal sealed class LogBufferClearedObservable : EventObservableBase<LogBuffer, Unit>
    {
        public LogBufferClearedObservable(LogBuffer buffer)
            : base(buffer) { }

        protected override IDisposable SubscribeCore(Observer<Unit> observer) => new Subscription(Source, observer);

        private sealed class Subscription : IDisposable
        {
            private readonly object _gate = new();
            private LogBuffer? _buffer;
            private Observer<Unit>? _observer;
            private bool _disposed;

            public Subscription(LogBuffer buffer, Observer<Unit> observer)
            {
                _buffer = buffer;
                _observer = observer;
                buffer.Cleared += OnCleared;
            }

            private void OnCleared()
            {
                lock (_gate)
                {
                    if (_disposed || _observer is null)
                    {
                        return;
                    }

                    if (_observer.IsDisposed)
                    {
                        Dispose();
                        return;
                    }

                    _observer.OnNext(Unit.Default);
                }
            }

            public void Dispose()
            {
                LogBuffer? buffer;
                lock (_gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    buffer = _buffer;
                    _buffer = null;
                    _observer = null;
                }

                if (buffer is not null)
                {
                    buffer.Cleared -= OnCleared;
                }
            }
        }
    }

    internal sealed class LogLevelFilterMinimumLevelObservable : EventObservableBase<LogLevelFilter, LogLevel>
    {
        private readonly bool _replayCurrent;

        public LogLevelFilterMinimumLevelObservable(LogLevelFilter filter, bool replayCurrent)
            : base(filter)
        {
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<LogLevel> observer) =>
            new Subscription(Source, observer, _replayCurrent);

        private sealed class Subscription : IDisposable
        {
            private readonly object _gate = new();
            private LogLevelFilter? _filter;
            private Observer<LogLevel>? _observer;
            private Queue<LogLevel>? _pending;
            private bool _initialized;
            private bool _draining;
            private bool _disposed;

            public Subscription(LogLevelFilter filter, Observer<LogLevel> observer, bool replayCurrent)
            {
                _filter = filter;
                _observer = observer;

                // replayCurrent=true 時の取りこぼし・順序逆転を防ぐため、先にイベントを購読してから初期値をドレインする
                filter.MinimumLevelChanged += OnMinimumLevelChanged;

                if (!replayCurrent)
                {
                    lock (_gate)
                    {
                        _initialized = true;
                    }

                    return;
                }

                var initial = filter.MinimumLevel;
                lock (_gate)
                {
                    if (_disposed || _observer is null)
                    {
                        return;
                    }

                    _pending ??= new Queue<LogLevel>();
                    _pending.Enqueue(initial);
                    _initialized = true;
                    if (_draining)
                    {
                        return;
                    }

                    _draining = true;
                }

                Drain();
            }

            private void OnMinimumLevelChanged(LogLevel level)
            {
                lock (_gate)
                {
                    if (_disposed || _observer is null)
                    {
                        return;
                    }

                    _pending ??= new Queue<LogLevel>();
                    _pending.Enqueue(level);
                    if (!_initialized || _draining)
                    {
                        return;
                    }

                    _draining = true;
                }

                Drain();
            }

            private void Drain()
            {
                while (true)
                {
                    LogLevel next;
                    Observer<LogLevel>? observer;
                    lock (_gate)
                    {
                        if (_disposed || _observer is null || _pending is null || _pending.Count == 0)
                        {
                            _draining = false;
                            return;
                        }

                        if (_observer.IsDisposed)
                        {
                            _draining = false;
                            DisposeCoreLocked(out var filterToDetach);
                            if (filterToDetach is not null)
                            {
                                filterToDetach.MinimumLevelChanged -= OnMinimumLevelChanged;
                            }

                            return;
                        }

                        next = _pending.Dequeue();
                        observer = _observer;
                    }

                    observer.OnNext(next);
                }
            }

            public void Dispose()
            {
                LogLevelFilter? filter;
                lock (_gate)
                {
                    DisposeCoreLocked(out filter);
                }

                if (filter is not null)
                {
                    filter.MinimumLevelChanged -= OnMinimumLevelChanged;
                }
            }

            private void DisposeCoreLocked(out LogLevelFilter? filter)
            {
                if (_disposed)
                {
                    filter = null;
                    return;
                }

                _disposed = true;
                filter = _filter;
                _filter = null;
                _observer = null;
                _pending?.Clear();
                _pending = null;
            }
        }
    }

    internal sealed class LogLevelFilterChangedObservable : EventObservableBase<LogLevelFilter, Unit>
    {
        public LogLevelFilterChangedObservable(LogLevelFilter filter)
            : base(filter) { }

        protected override IDisposable SubscribeCore(Observer<Unit> observer) => new Subscription(Source, observer);

        private sealed class Subscription : IDisposable
        {
            private readonly object _gate = new();
            private LogLevelFilter? _filter;
            private Observer<Unit>? _observer;
            private bool _disposed;

            public Subscription(LogLevelFilter filter, Observer<Unit> observer)
            {
                _filter = filter;
                _observer = observer;
                filter.Changed += OnChanged;
            }

            private void OnChanged()
            {
                lock (_gate)
                {
                    if (_disposed || _observer is null)
                    {
                        return;
                    }

                    if (_observer.IsDisposed)
                    {
                        Dispose();
                        return;
                    }

                    _observer.OnNext(Unit.Default);
                }
            }

            public void Dispose()
            {
                LogLevelFilter? filter;
                lock (_gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    filter = _filter;
                    _filter = null;
                    _observer = null;
                }

                if (filter is not null)
                {
                    filter.Changed -= OnChanged;
                }
            }
        }
    }
}
