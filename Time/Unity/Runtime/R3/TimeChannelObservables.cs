using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.Time
{
    // コア側に Subject や ReactiveProperty を常駐させない。購読中のみイベントへ接続して未購読コストとリークを防ぐため。
    internal sealed class EventObservable<TSource, TValue> : Observable<TValue>
        where TSource : class
    {
        private readonly TSource _source;
        private readonly Func<TSource, TValue> _getCurrent;
        private readonly Action<TSource, Action<TValue>> _subscribe;
        private readonly Action<TSource, Action<TValue>> _unsubscribe;
        private readonly bool _replayCurrent;

        public EventObservable(
            TSource source,
            Func<TSource, TValue> getCurrent,
            Action<TSource, Action<TValue>> subscribe,
            Action<TSource, Action<TValue>> unsubscribe,
            bool replayCurrent
        )
        {
            _source = source;
            _getCurrent = getCurrent;
            _subscribe = subscribe;
            _unsubscribe = unsubscribe;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<TValue> observer)
        {
            if (!_replayCurrent)
            {
                return new EventSubscription(_source, _subscribe, _unsubscribe, observer, initializing: false);
            }

            var subscription = new EventSubscription(_source, _subscribe, _unsubscribe, observer, initializing: true);
            try
            {
                var initial = _getCurrent(_source);
                observer.OnNext(initial);

                if (observer.IsDisposed || !subscription.FinishInitialization())
                {
                    subscription.Dispose();
                    return Disposable.Empty;
                }

                return subscription;
            }
            catch
            {
                subscription.Dispose();
                throw;
            }
        }

        private sealed class EventSubscription : IDisposable
        {
            private readonly object _gate = new object();
            private readonly Observer<TValue> _observer;
            private readonly Action<TSource, Action<TValue>> _unsubscribe;
            private readonly Action<TValue> _handler;
            private TSource? _source;
            private bool _disposed;
            private bool _initializing;
            private bool _isEmitting;
            private bool _hasPending;
            private TValue _pendingValue = default!;
            private Queue<TValue>? _overflowQueue;

            public EventSubscription(
                TSource source,
                Action<TSource, Action<TValue>> subscribe,
                Action<TSource, Action<TValue>> unsubscribe,
                Observer<TValue> observer,
                bool initializing
            )
            {
                _source = source;
                _unsubscribe = unsubscribe;
                _observer = observer;
                _initializing = initializing;
                _handler = OnValueChanged;
                subscribe(source, _handler);
            }

            public bool FinishInitialization()
            {
                TValue nextValue;
                lock (_gate)
                {
                    _initializing = false;
                    if (_disposed || _observer.IsDisposed)
                    {
                        ClearPendingLocked();
                        return false;
                    }

                    if (!_hasPending)
                    {
                        return true;
                    }

                    nextValue = DequeuePendingLocked();
                    _isEmitting = true;
                }

                DrainEmit(nextValue);
                return !_observer.IsDisposed;
            }

            private void OnValueChanged(TValue value)
            {
                lock (_gate)
                {
                    if (_disposed || _observer.IsDisposed)
                    {
                        return;
                    }

                    if (_initializing || _isEmitting)
                    {
                        EnqueuePendingLocked(value);
                        return;
                    }

                    _isEmitting = true;
                }

                DrainEmit(value);
            }

            private void DrainEmit(TValue initialValue)
            {
                var current = initialValue;
                while (true)
                {
                    var completedNormally = false;
                    bool hasNext;

                    try
                    {
                        _observer.OnNext(current);
                        completedNormally = true;
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            if (!completedNormally || _disposed || _observer.IsDisposed || !_hasPending)
                            {
                                _isEmitting = false;
                                if (!completedNormally || _disposed || _observer.IsDisposed)
                                {
                                    ClearPendingLocked();
                                }

                                hasNext = false;
                            }
                            else
                            {
                                current = DequeuePendingLocked();
                                hasNext = true;
                            }
                        }
                    }

                    if (!hasNext)
                    {
                        return;
                    }
                }
            }

            private void EnqueuePendingLocked(TValue value)
            {
                if (!_hasPending)
                {
                    _hasPending = true;
                    _pendingValue = value;
                    return;
                }

                _overflowQueue ??= new Queue<TValue>(2);
                _overflowQueue.Enqueue(value);
            }

            private TValue DequeuePendingLocked()
            {
                var value = _pendingValue;
                if (_overflowQueue is not null && _overflowQueue.Count > 0)
                {
                    _pendingValue = _overflowQueue.Dequeue();
                }
                else
                {
                    _hasPending = false;
                    _pendingValue = default!;
                }

                return value;
            }

            private void ClearPendingLocked()
            {
                _hasPending = false;
                _pendingValue = default!;
                _overflowQueue?.Clear();
            }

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
                    ClearPendingLocked();
                    source = _source;
                    _source = null;
                }

                if (source is not null)
                {
                    _unsubscribe(source, _handler);
                }
            }
        }
    }
}
