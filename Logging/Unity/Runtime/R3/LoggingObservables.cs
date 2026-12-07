using System;
using System.Threading;
using Microsoft.Extensions.Logging;
using R3;

namespace UnityKits.Logging
{
    // コア側に Subject や ReactiveProperty を常駐させず、購読中のみ C# event へ接続する
    internal sealed class LogBufferAddedObservable : Observable<LogEntry>
    {
        private readonly LogBuffer _buffer;

        public LogBufferAddedObservable(LogBuffer buffer)
        {
            _buffer = buffer;
        }

        protected override IDisposable SubscribeCore(Observer<LogEntry> observer) =>
            new Subscription(_buffer, observer);

        private sealed class Subscription : IDisposable
        {
            private LogBuffer? _buffer;
            private Action<LogEntry>? _handler;

            public Subscription(LogBuffer buffer, Observer<LogEntry> observer)
            {
                _buffer = buffer;
                _handler = observer.OnNext;
                buffer.Added += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var buffer = Interlocked.Exchange(ref _buffer, null);
                if (buffer is not null)
                {
                    buffer.Added -= handler;
                }
            }
        }
    }

    internal sealed class LogBufferClearedObservable : Observable<Unit>
    {
        private readonly LogBuffer _buffer;

        public LogBufferClearedObservable(LogBuffer buffer)
        {
            _buffer = buffer;
        }

        protected override IDisposable SubscribeCore(Observer<Unit> observer) => new Subscription(_buffer, observer);

        private sealed class Subscription : IDisposable
        {
            private LogBuffer? _buffer;
            private Action? _handler;

            public Subscription(LogBuffer buffer, Observer<Unit> observer)
            {
                _buffer = buffer;
                _handler = () => observer.OnNext(Unit.Default);
                buffer.Cleared += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var buffer = Interlocked.Exchange(ref _buffer, null);
                if (buffer is not null)
                {
                    buffer.Cleared -= handler;
                }
            }
        }
    }

    internal sealed class LogLevelFilterMinimumLevelObservable : Observable<LogLevel>
    {
        private readonly LogLevelFilter _filter;
        private readonly bool _replayCurrent;

        public LogLevelFilterMinimumLevelObservable(LogLevelFilter filter, bool replayCurrent)
        {
            _filter = filter;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<LogLevel> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_filter.MinimumLevel);
            }

            return new Subscription(_filter, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private LogLevelFilter? _filter;
            private Action<LogLevel>? _handler;

            public Subscription(LogLevelFilter filter, Observer<LogLevel> observer)
            {
                _filter = filter;
                _handler = observer.OnNext;
                filter.MinimumLevelChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var filter = Interlocked.Exchange(ref _filter, null);
                if (filter is not null)
                {
                    filter.MinimumLevelChanged -= handler;
                }
            }
        }
    }

    internal sealed class LogLevelFilterChangedObservable : Observable<Unit>
    {
        private readonly LogLevelFilter _filter;

        public LogLevelFilterChangedObservable(LogLevelFilter filter)
        {
            _filter = filter;
        }

        protected override IDisposable SubscribeCore(Observer<Unit> observer) => new Subscription(_filter, observer);

        private sealed class Subscription : IDisposable
        {
            private LogLevelFilter? _filter;
            private Action? _handler;

            public Subscription(LogLevelFilter filter, Observer<Unit> observer)
            {
                _filter = filter;
                _handler = () => observer.OnNext(Unit.Default);
                filter.Changed += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var filter = Interlocked.Exchange(ref _filter, null);
                if (filter is not null)
                {
                    filter.Changed -= handler;
                }
            }
        }
    }
}
