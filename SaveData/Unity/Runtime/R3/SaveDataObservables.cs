using System;
using System.Collections.Generic;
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

    protected override IDisposable SubscribeCore(Observer<bool> observer) =>
        new Subscription(_session, observer, _replayCurrent);

    private sealed class Subscription : IDisposable
    {
        private readonly Observer<bool> _observer;
        private readonly object _gate = new();
        private ISaveSession? _session;
        private Action<bool>? _handler;
        private Queue<bool>? _pending;
        private bool _initializing;

        public Subscription(ISaveSession session, Observer<bool> observer, bool replayCurrent)
        {
            _session = session;
            _observer = observer;
            _handler = OnDirtyChanged;

            if (!replayCurrent)
            {
                session.DirtyChanged += _handler;
                return;
            }

            _initializing = true;
            session.DirtyChanged += _handler;

            var initial = session.IsDirty;
            observer.OnNext(initial);

            var lastEmitted = initial;
            while (true)
            {
                Queue<bool>? batch;
                lock (_gate)
                {
                    if (_pending is null || _pending.Count == 0)
                    {
                        _initializing = false;
                        _pending = null;
                        break;
                    }

                    batch = _pending;
                    _pending = null;
                }

                while (batch.Count > 0)
                {
                    if (Volatile.Read(ref _handler) is null)
                        return;
                    var next = batch.Dequeue();
                    if (next != lastEmitted)
                    {
                        lastEmitted = next;
                        _observer.OnNext(next);
                    }
                }
            }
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

        private void OnDirtyChanged(bool isDirty)
        {
            lock (_gate)
            {
                if (_initializing)
                {
                    _pending ??= new Queue<bool>();
                    _pending.Enqueue(isDirty);
                    return;
                }
            }

            _observer.OnNext(isDirty);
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

    protected override IDisposable SubscribeCore(Observer<T> observer) =>
        new Subscription(_doc, observer, _replayCurrent);

    private sealed class Subscription : IDisposable
    {
        private readonly Observer<T> _observer;
        private readonly object _gate = new();
        private IDoc<T>? _doc;
        private Action<DocChange<T>>? _handler;
        private Queue<T>? _pending;
        private bool _initializing;

        public Subscription(IDoc<T> doc, Observer<T> observer, bool replayCurrent)
        {
            _doc = doc;
            _observer = observer;
            _handler = OnChanged;

            if (!replayCurrent)
            {
                doc.Changed += _handler;
                return;
            }

            _initializing = true;
            doc.Changed += _handler;

            var initial = doc.Value;
            observer.OnNext(initial);

            var lastEmitted = initial;
            while (true)
            {
                Queue<T>? batch;
                lock (_gate)
                {
                    if (_pending is null || _pending.Count == 0)
                    {
                        _initializing = false;
                        _pending = null;
                        break;
                    }

                    batch = _pending;
                    _pending = null;
                }

                while (batch.Count > 0)
                {
                    if (Volatile.Read(ref _handler) is null)
                        return;
                    var next = batch.Dequeue();
                    if (!ReferenceEquals(next, lastEmitted))
                    {
                        lastEmitted = next;
                        _observer.OnNext(next);
                    }
                }
            }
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

        private void OnChanged(DocChange<T> change)
        {
            lock (_gate)
            {
                if (_initializing)
                {
                    _pending ??= new Queue<T>();
                    _pending.Enqueue(change.Current);
                    return;
                }
            }

            _observer.OnNext(change.Current);
        }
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

    protected override IDisposable SubscribeCore(Observer<DocChange<T>> observer) =>
        new Subscription(_doc, observer, _replayCurrent);

    private sealed class Subscription : IDisposable
    {
        private readonly Observer<DocChange<T>> _observer;
        private readonly object _gate = new();
        private IDoc<T>? _doc;
        private Action<DocChange<T>>? _handler;
        private Queue<DocChange<T>>? _pending;
        private bool _initializing;

        public Subscription(IDoc<T> doc, Observer<DocChange<T>> observer, bool replayCurrent)
        {
            _doc = doc;
            _observer = observer;
            _handler = OnChanged;

            if (!replayCurrent)
            {
                doc.Changed += _handler;
                return;
            }

            _initializing = true;
            doc.Changed += _handler;

            var initial = doc.Value;
            observer.OnNext(new DocChange<T>(null, initial));

            var lastEmitted = initial;
            while (true)
            {
                Queue<DocChange<T>>? batch;
                lock (_gate)
                {
                    if (_pending is null || _pending.Count == 0)
                    {
                        _initializing = false;
                        _pending = null;
                        break;
                    }

                    batch = _pending;
                    _pending = null;
                }

                while (batch.Count > 0)
                {
                    if (Volatile.Read(ref _handler) is null)
                        return;
                    var next = batch.Dequeue();
                    if (!ReferenceEquals(next.Current, lastEmitted))
                    {
                        lastEmitted = next.Current;
                        _observer.OnNext(next);
                    }
                }
            }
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

        private void OnChanged(DocChange<T> change)
        {
            lock (_gate)
            {
                if (_initializing)
                {
                    _pending ??= new Queue<DocChange<T>>();
                    _pending.Enqueue(change);
                    return;
                }
            }

            _observer.OnNext(change);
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

    protected override IDisposable SubscribeCore(Observer<int> observer) =>
        new Subscription(_bag, observer, _replayCurrent);

    private sealed class Subscription : IDisposable
    {
        private readonly Observer<int> _observer;
        private readonly object _gate = new();
        private IBag<TKey, T>? _bag;
        private Action<BagChange<TKey, T>>? _handler;
        private Queue<int>? _pending;
        private bool _initializing;

        public Subscription(IBag<TKey, T> bag, Observer<int> observer, bool replayCurrent)
        {
            _bag = bag;
            _observer = observer;
            _handler = OnChanged;

            if (!replayCurrent)
            {
                bag.Changed += _handler;
                return;
            }

            _initializing = true;
            bag.Changed += _handler;

            var initial = bag.Count;
            observer.OnNext(initial);

            var lastEmitted = initial;
            while (true)
            {
                Queue<int>? batch;
                lock (_gate)
                {
                    if (_pending is null || _pending.Count == 0)
                    {
                        _initializing = false;
                        _pending = null;
                        break;
                    }

                    batch = _pending;
                    _pending = null;
                }

                while (batch.Count > 0)
                {
                    if (Volatile.Read(ref _handler) is null)
                        return;
                    var next = batch.Dequeue();
                    if (next != lastEmitted)
                    {
                        lastEmitted = next;
                        _observer.OnNext(next);
                    }
                }
            }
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

        private void OnChanged(BagChange<TKey, T> change)
        {
            if (change.Kind == PlayerDataChangeKind.Upserted && change.Previous is not null)
                return;

            var bag = Volatile.Read(ref _bag);
            if (bag is null)
                return;

            var count = bag.Count;
            lock (_gate)
            {
                if (_initializing)
                {
                    _pending ??= new Queue<int>();
                    _pending.Enqueue(count);
                    return;
                }
            }

            _observer.OnNext(count);
        }
    }
}
