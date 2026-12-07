using System;
using System.Threading;
using R3;

namespace UnityKits.SignalRouter
{
    // ホスト側に Subject や ReactiveProperty を常駐させない。購読中のみ C# イベントへ接続する。
    internal sealed class CommandCompletedObservable : Observable<SignalCommandResult>
    {
        private readonly SignalHost _host;

        public CommandCompletedObservable(SignalHost host) => _host = host;

        protected override IDisposable SubscribeCore(Observer<SignalCommandResult> observer) =>
            new Subscription(_host, observer);

        private sealed class Subscription : IDisposable
        {
            private SignalHost? _host;
            private Action<SignalCommandResult>? _handler;

            public Subscription(SignalHost host, Observer<SignalCommandResult> observer)
            {
                _host = host;
                _handler = observer.OnNext;
                host.CommandCompleted += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var host = Interlocked.Exchange(ref _host, null);
                if (host is not null)
                {
                    host.CommandCompleted -= handler;
                }
            }
        }
    }

    internal sealed class NodeRegisteredObservable : Observable<SignalNodeSnapshot>
    {
        private readonly SignalHost _host;

        public NodeRegisteredObservable(SignalHost host) => _host = host;

        protected override IDisposable SubscribeCore(Observer<SignalNodeSnapshot> observer) =>
            new Subscription(_host, observer);

        private sealed class Subscription : IDisposable
        {
            private SignalHost? _host;
            private Action<SignalNodeSnapshot>? _handler;

            public Subscription(SignalHost host, Observer<SignalNodeSnapshot> observer)
            {
                _host = host;
                _handler = observer.OnNext;
                host.NodeRegistered += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var host = Interlocked.Exchange(ref _host, null);
                if (host is not null)
                {
                    host.NodeRegistered -= handler;
                }
            }
        }
    }

    internal sealed class NodeUnregisteredObservable : Observable<string>
    {
        private readonly SignalHost _host;

        public NodeUnregisteredObservable(SignalHost host) => _host = host;

        protected override IDisposable SubscribeCore(Observer<string> observer) => new Subscription(_host, observer);

        private sealed class Subscription : IDisposable
        {
            private SignalHost? _host;
            private Action<string>? _handler;

            public Subscription(SignalHost host, Observer<string> observer)
            {
                _host = host;
                _handler = observer.OnNext;
                host.NodeUnregistered += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var host = Interlocked.Exchange(ref _host, null);
                if (host is not null)
                {
                    host.NodeUnregistered -= handler;
                }
            }
        }
    }

    internal sealed class RevisionObservable : Observable<long>
    {
        private readonly SignalHost _host;
        private readonly bool _replayCurrent;

        public RevisionObservable(SignalHost host, bool replayCurrent)
        {
            _host = host;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<long> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_host.Revision);
            }

            return new Subscription(_host, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private SignalHost? _host;
            private Action<long>? _handler;

            public Subscription(SignalHost host, Observer<long> observer)
            {
                _host = host;
                _handler = observer.OnNext;
                host.RevisionChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var host = Interlocked.Exchange(ref _host, null);
                if (host is not null)
                {
                    host.RevisionChanged -= handler;
                }
            }
        }
    }

    internal sealed class IsRecordingObservable : Observable<bool>
    {
        private readonly SignalHost _host;
        private readonly bool _replayCurrent;

        public IsRecordingObservable(SignalHost host, bool replayCurrent)
        {
            _host = host;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_host.IsRecording);
            }

            return new Subscription(_host, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private SignalHost? _host;
            private Action<bool>? _handler;

            public Subscription(SignalHost host, Observer<bool> observer)
            {
                _host = host;
                _handler = observer.OnNext;
                host.IsRecordingChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var host = Interlocked.Exchange(ref _host, null);
                if (host is not null)
                {
                    host.IsRecordingChanged -= handler;
                }
            }
        }
    }
}
