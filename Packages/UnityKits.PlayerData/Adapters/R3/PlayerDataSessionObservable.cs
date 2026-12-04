using System;
using System.Threading;
using R3;

namespace UnityKits.PlayerData.Sessions;

internal sealed class PlayerDataSessionDirtyObservable : Observable<bool>
{
    private readonly ISaveSession _session;

    public PlayerDataSessionDirtyObservable(ISaveSession session)
    {
        _session = session;
    }

    protected override IDisposable SubscribeCore(Observer<bool> observer) => new Subscription(_session, observer);

    private sealed class Subscription : IDisposable
    {
        private ISaveSession? _session;
        private Action<bool>? _handler;

        public Subscription(ISaveSession session, Observer<bool> observer)
        {
            _session = session;
            _handler = observer.OnNext;
            session.DirtyChanged += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
            {
                return;
            }

            var session = Interlocked.Exchange(ref _session, null);
            if (session is not null)
            {
                session.DirtyChanged -= handler;
            }
        }
    }
}

internal sealed class PlayerDataSessionLoadedObservable : Observable<Unit>
{
    private readonly ISaveSession _session;

    public PlayerDataSessionLoadedObservable(ISaveSession session)
    {
        _session = session;
    }

    protected override IDisposable SubscribeCore(Observer<Unit> observer) => new Subscription(_session, observer);

    private sealed class Subscription : IDisposable
    {
        private readonly Observer<Unit> _observer;
        private ISaveSession? _session;
        private Action? _handler;

        public Subscription(ISaveSession session, Observer<Unit> observer)
        {
            _session = session;
            _observer = observer;
            _handler = OnLoaded;
            session.Loaded += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
            {
                return;
            }

            var session = Interlocked.Exchange(ref _session, null);
            if (session is not null)
            {
                session.Loaded -= handler;
            }
        }

        private void OnLoaded() => _observer.OnNext(Unit.Default);
    }
}

internal sealed class PlayerDataSessionCommittedObservable : Observable<Unit>
{
    private readonly ISaveSession _session;

    public PlayerDataSessionCommittedObservable(ISaveSession session)
    {
        _session = session;
    }

    protected override IDisposable SubscribeCore(Observer<Unit> observer) => new Subscription(_session, observer);

    private sealed class Subscription : IDisposable
    {
        private readonly Observer<Unit> _observer;
        private ISaveSession? _session;
        private Action? _handler;

        public Subscription(ISaveSession session, Observer<Unit> observer)
        {
            _session = session;
            _observer = observer;
            _handler = OnCommitted;
            session.Committed += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
            {
                return;
            }

            var session = Interlocked.Exchange(ref _session, null);
            if (session is not null)
            {
                session.Committed -= handler;
            }
        }

        private void OnCommitted() => _observer.OnNext(Unit.Default);
    }
}
