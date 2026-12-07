using System;
using System.Threading;
using R3;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.R3;

internal sealed class SaveSessionIsDirtyObservable : Observable<bool>
{
    private readonly ISaveSession _session;
    private readonly bool _replayCurrent;

    public SaveSessionIsDirtyObservable(ISaveSession session, bool replayCurrent)
    {
        _session = session;
        _replayCurrent = replayCurrent;
    }

    protected override IDisposable SubscribeCore(Observer<bool> observer)
    {
        if (_replayCurrent)
            observer.OnNext(_session.IsDirty);

        return new Subscription(_session, observer);
    }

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
                return;

            var session = Interlocked.Exchange(ref _session, null);
            if (session is not null)
                session.DirtyChanged -= handler;
        }
    }
}

internal sealed class SaveSessionLoadedObservable : Observable<Unit>
{
    private readonly ISaveSession _session;

    public SaveSessionLoadedObservable(ISaveSession session) => _session = session;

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
                return;

            var session = Interlocked.Exchange(ref _session, null);
            if (session is not null)
                session.Loaded -= handler;
        }

        private void OnLoaded() => _observer.OnNext(Unit.Default);
    }
}

internal sealed class SaveSessionCommittedObservable : Observable<Unit>
{
    private readonly ISaveSession _session;

    public SaveSessionCommittedObservable(ISaveSession session) => _session = session;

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
                return;

            var session = Interlocked.Exchange(ref _session, null);
            if (session is not null)
                session.Committed -= handler;
        }

        private void OnCommitted() => _observer.OnNext(Unit.Default);
    }
}

internal sealed class DocValueObservable<T> : Observable<T>
    where T : class
{
    private readonly IDoc<T> _doc;
    private readonly bool _replayCurrent;

    public DocValueObservable(IDoc<T> doc, bool replayCurrent)
    {
        _doc = doc;
        _replayCurrent = replayCurrent;
    }

    protected override IDisposable SubscribeCore(Observer<T> observer)
    {
        if (_replayCurrent)
            observer.OnNext(_doc.Value);

        return new Subscription(_doc, observer);
    }

    private sealed class Subscription : IDisposable
    {
        private readonly Observer<T> _observer;
        private IDoc<T>? _doc;
        private Action<DocChange<T>>? _handler;

        public Subscription(IDoc<T> doc, Observer<T> observer)
        {
            _doc = doc;
            _observer = observer;
            _handler = OnChanged;
            doc.Changed += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
                return;

            var doc = Interlocked.Exchange(ref _doc, null);
            if (doc is not null)
                doc.Changed -= handler;
        }

        private void OnChanged(DocChange<T> change) => _observer.OnNext(change.Current);
    }
}

internal sealed class DocChangedObservable<T> : Observable<DocChange<T>>
    where T : class
{
    private readonly IDoc<T> _doc;
    private readonly bool _replayCurrent;

    public DocChangedObservable(IDoc<T> doc, bool replayCurrent)
    {
        _doc = doc;
        _replayCurrent = replayCurrent;
    }

    protected override IDisposable SubscribeCore(Observer<DocChange<T>> observer)
    {
        if (_replayCurrent)
            observer.OnNext(new DocChange<T>(null, _doc.Value));

        return new Subscription(_doc, observer);
    }

    private sealed class Subscription : IDisposable
    {
        private IDoc<T>? _doc;
        private Action<DocChange<T>>? _handler;

        public Subscription(IDoc<T> doc, Observer<DocChange<T>> observer)
        {
            _doc = doc;
            _handler = observer.OnNext;
            doc.Changed += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
                return;

            var doc = Interlocked.Exchange(ref _doc, null);
            if (doc is not null)
                doc.Changed -= handler;
        }
    }
}

internal sealed class BagChangedObservable<TKey, T> : Observable<BagChange<TKey, T>>
    where TKey : notnull
    where T : class
{
    private readonly IBag<TKey, T> _bag;

    public BagChangedObservable(IBag<TKey, T> bag) => _bag = bag;

    protected override IDisposable SubscribeCore(Observer<BagChange<TKey, T>> observer) =>
        new Subscription(_bag, observer);

    private sealed class Subscription : IDisposable
    {
        private IBag<TKey, T>? _bag;
        private Action<BagChange<TKey, T>>? _handler;

        public Subscription(IBag<TKey, T> bag, Observer<BagChange<TKey, T>> observer)
        {
            _bag = bag;
            _handler = observer.OnNext;
            bag.Changed += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
                return;

            var bag = Interlocked.Exchange(ref _bag, null);
            if (bag is not null)
                bag.Changed -= handler;
        }
    }
}

internal sealed class BagCountObservable<TKey, T> : Observable<int>
    where TKey : notnull
    where T : class
{
    private readonly IBag<TKey, T> _bag;
    private readonly bool _replayCurrent;

    public BagCountObservable(IBag<TKey, T> bag, bool replayCurrent)
    {
        _bag = bag;
        _replayCurrent = replayCurrent;
    }

    protected override IDisposable SubscribeCore(Observer<int> observer)
    {
        if (_replayCurrent)
            observer.OnNext(_bag.Count);

        return new Subscription(_bag, observer);
    }

    private sealed class Subscription : IDisposable
    {
        private readonly Observer<int> _observer;
        private IBag<TKey, T>? _bag;
        private Action<BagChange<TKey, T>>? _handler;

        public Subscription(IBag<TKey, T> bag, Observer<int> observer)
        {
            _bag = bag;
            _observer = observer;
            _handler = OnChanged;
            bag.Changed += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
                return;

            var bag = Interlocked.Exchange(ref _bag, null);
            if (bag is not null)
                bag.Changed -= handler;
        }

        private void OnChanged(BagChange<TKey, T> _)
        {
            var bag = Volatile.Read(ref _bag);
            if (bag is not null)
                _observer.OnNext(bag.Count);
        }
    }
}
