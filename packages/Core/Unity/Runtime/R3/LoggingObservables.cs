using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using R3;

namespace UnityKits.Logging
{
    // コア側に Subject や ReactiveProperty を常駐させず、購読中のみ C# event へ接続する
    internal abstract class EventObservableBase<TSource, TValue> : Observable<TValue>
        where TSource : class
    {
        protected readonly TSource Source;

        protected EventObservableBase(TSource source)
        {
            Source = source;
        }

        protected abstract class EventSubscription : IDisposable
        {
            private readonly object _gate = new();
            private TSource? _source;
            private Observer<TValue>? _observer;
            private bool _disposed;

            protected EventSubscription(TSource source, Observer<TValue> observer)
            {
                _source = source;
                _observer = observer;
            }

            protected void Emit(TValue value)
            {
                Observer<TValue>? observer;
                lock (_gate)
                {
                    if (_disposed || _observer is null)
                    {
                        return;
                    }

                    observer = _observer;
                }

                if (observer.IsDisposed)
                {
                    Dispose();
                    return;
                }

                observer.OnNext(value);

                if (observer.IsDisposed)
                {
                    Dispose();
                }
            }

            protected abstract void Detach(TSource source);

            public void Dispose()
            {
                TSource? source;
                lock (_gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    source = _source;
                    _source = null;
                    _observer = null;
                }

                if (source is not null)
                {
                    Detach(source);
                }
            }
        }
    }

    internal sealed class LogBufferAddedObservable : EventObservableBase<LogBuffer, LogEntry>
    {
        public LogBufferAddedObservable(LogBuffer buffer)
            : base(buffer) { }

        protected override IDisposable SubscribeCore(Observer<LogEntry> observer) => new Subscription(Source, observer);

        private sealed class Subscription : EventSubscription
        {
            public Subscription(LogBuffer buffer, Observer<LogEntry> observer)
                : base(buffer, observer)
            {
                buffer.Added += OnAdded;
            }

            private void OnAdded(LogEntry entry) => Emit(entry);

            protected override void Detach(LogBuffer source) => source.Added -= OnAdded;
        }
    }

    internal sealed class LogBufferClearedObservable : EventObservableBase<LogBuffer, Unit>
    {
        public LogBufferClearedObservable(LogBuffer buffer)
            : base(buffer) { }

        protected override IDisposable SubscribeCore(Observer<Unit> observer) => new Subscription(Source, observer);

        private sealed class Subscription : EventSubscription
        {
            public Subscription(LogBuffer buffer, Observer<Unit> observer)
                : base(buffer, observer)
            {
                buffer.Cleared += OnCleared;
            }

            private void OnCleared() => Emit(Unit.Default);

            protected override void Detach(LogBuffer source) => source.Cleared -= OnCleared;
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

                // replayCurrent=true 時の順序逆転を防ぐため、購読前に初期値を取得してからイベントへ接続する
                var initial = replayCurrent ? filter.MinimumLevel : default;
                filter.MinimumLevelChanged += OnMinimumLevelChanged;

                var shouldDrain = false;
                lock (_gate)
                {
                    if (_disposed || _observer is null)
                    {
                        return;
                    }

                    if (replayCurrent)
                    {
                        if (_pending is { Count: > 0 })
                        {
                            // 購読直後に到着済みのイベント群より前に initial を配置して順序を保つ
                            var reordered = new Queue<LogLevel>(_pending.Count + 1);
                            reordered.Enqueue(initial);
                            while (_pending.Count > 0)
                            {
                                reordered.Enqueue(_pending.Dequeue());
                            }

                            _pending = reordered;
                        }
                        else
                        {
                            // イベント未着なら現在値を 1 件だけ積む（購読直前の変更を取りこぼさず重複も防ぐ）
                            _pending ??= new Queue<LogLevel>();
                            _pending.Enqueue(filter.MinimumLevel);
                        }
                    }

                    _initialized = true;
                    if (_pending is { Count: > 0 } && !_draining)
                    {
                        _draining = true;
                        shouldDrain = true;
                    }
                }

                if (shouldDrain)
                {
                    Drain();
                }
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
                var exitedNormally = false;
                var shouldDispose = false;
                try
                {
                    while (true)
                    {
                        LogLevel next;
                        Observer<LogLevel> observer;
                        lock (_gate)
                        {
                            if (_disposed || _observer is null || _pending is null || _pending.Count == 0)
                            {
                                _draining = false;
                                exitedNormally = true;
                                return;
                            }

                            if (_observer.IsDisposed)
                            {
                                _draining = false;
                                exitedNormally = true;
                                shouldDispose = true;
                                return;
                            }

                            next = _pending.Dequeue();
                            observer = _observer;
                        }

                        observer.OnNext(next);

                        if (observer.IsDisposed)
                        {
                            shouldDispose = true;
                            return;
                        }
                    }
                }
                finally
                {
                    if (!exitedNormally)
                    {
                        lock (_gate)
                        {
                            _draining = false;
                        }
                    }

                    if (shouldDispose)
                    {
                        Dispose();
                    }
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
                    _pending?.Clear();
                    _pending = null;
                }

                if (filter is not null)
                {
                    filter.MinimumLevelChanged -= OnMinimumLevelChanged;
                }
            }
        }
    }

    internal sealed class LogLevelFilterChangedObservable : EventObservableBase<LogLevelFilter, Unit>
    {
        public LogLevelFilterChangedObservable(LogLevelFilter filter)
            : base(filter) { }

        protected override IDisposable SubscribeCore(Observer<Unit> observer) => new Subscription(Source, observer);

        private sealed class Subscription : EventSubscription
        {
            public Subscription(LogLevelFilter filter, Observer<Unit> observer)
                : base(filter, observer)
            {
                filter.Changed += OnChanged;
            }

            private void OnChanged() => Emit(Unit.Default);

            protected override void Detach(LogLevelFilter source) => source.Changed -= OnChanged;
        }
    }
}
