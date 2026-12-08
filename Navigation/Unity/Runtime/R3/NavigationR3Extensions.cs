using System;
using System.Collections.Generic;
using System.Threading;
using R3;

namespace UnityKits.Navigation
{
    public static class NavigationR3Extensions
    {
        public static Observable<bool> ObserveIsTransitioning(this ISceneNavigator navigator, bool replayCurrent = true)
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<bool>(
                () => navigator.IsTransitioning,
                h => navigator.IsTransitioningChanged += h,
                h => navigator.IsTransitioningChanged -= h,
                replayCurrent
            );
        }

        public static Observable<float> ObserveTransitionProgress(
            this ISceneNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<float>(
                () => navigator.TransitionProgress,
                h => navigator.TransitionProgressChanged += h,
                h => navigator.TransitionProgressChanged -= h,
                replayCurrent
            );
        }

        public static Observable<IReadOnlyList<SceneSource>> ObserveStack(
            this ISceneNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<IReadOnlyList<SceneSource>>(
                () => navigator.Stack,
                h => navigator.StackChanged += h,
                h => navigator.StackChanged -= h,
                replayCurrent
            );
        }

        public static Observable<SceneSource?> ObserveCurrent(this ISceneNavigator navigator, bool replayCurrent = true)
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new DerivedEventObservable<IReadOnlyList<SceneSource>, SceneSource?>(
                () => navigator.Current,
                stack => stack.Count > 0 ? stack[stack.Count - 1] : null,
                h => navigator.StackChanged += h,
                h => navigator.StackChanged -= h,
                replayCurrent
            );
        }

        public static Observable<SceneTransitionEvent> ObserveTransitionCompleted(this ISceneNavigator navigator)
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventOnlyObservable<SceneTransitionEvent>(
                h => navigator.TransitionCompleted += h,
                h => navigator.TransitionCompleted -= h
            );
        }

        public static Observable<bool> ObserveIsTransitioning(
            this IScreenNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<bool>(
                () => navigator.IsTransitioning,
                h => navigator.IsTransitioningChanged += h,
                h => navigator.IsTransitioningChanged -= h,
                replayCurrent
            );
        }

        public static Observable<IReadOnlyList<ScreenRoute>> ObserveStack(
            this IScreenNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<IReadOnlyList<ScreenRoute>>(
                () => navigator.Stack,
                h => navigator.StackChanged += h,
                h => navigator.StackChanged -= h,
                replayCurrent
            );
        }

        public static Observable<ScreenRoute?> ObserveCurrent(
            this IScreenNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new DerivedEventObservable<IReadOnlyList<ScreenRoute>, ScreenRoute?>(
                () => navigator.Current,
                stack => stack.Count > 0 ? stack[stack.Count - 1] : null,
                h => navigator.StackChanged += h,
                h => navigator.StackChanged -= h,
                replayCurrent
            );
        }

        public static Observable<ScreenTransitionEvent> ObserveTransitionCompleted(this IScreenNavigator navigator)
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventOnlyObservable<ScreenTransitionEvent>(
                h => navigator.TransitionCompleted += h,
                h => navigator.TransitionCompleted -= h
            );
        }

        private sealed class EventObservable<T> : Observable<T>
        {
            private readonly Func<T> _getter;
            private readonly Action<Action<T>> _subscribe;
            private readonly Action<Action<T>> _unsubscribe;
            private readonly bool _replayCurrent;

            public EventObservable(
                Func<T> getter,
                Action<Action<T>> subscribe,
                Action<Action<T>> unsubscribe,
                bool replayCurrent
            )
            {
                _getter = getter;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<T> observer)
            {
                if (!_replayCurrent)
                {
                    var direct = new DirectSubscription<T>(observer, _subscribe, _unsubscribe);
                    return direct;
                }

                var sub = new ReplaySubscription<T, T>(observer, _getter, null, _subscribe, _unsubscribe);
                return sub.Start();
            }
        }

        private sealed class DerivedEventObservable<TSource, TResult> : Observable<TResult>
        {
            private readonly Func<TResult> _getter;
            private readonly Func<TSource, TResult> _selector;
            private readonly Action<Action<TSource>> _subscribe;
            private readonly Action<Action<TSource>> _unsubscribe;
            private readonly bool _replayCurrent;

            public DerivedEventObservable(
                Func<TResult> getter,
                Func<TSource, TResult> selector,
                Action<Action<TSource>> subscribe,
                Action<Action<TSource>> unsubscribe,
                bool replayCurrent
            )
            {
                _getter = getter;
                _selector = selector;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<TResult> observer)
            {
                if (!_replayCurrent)
                {
                    return new DerivedDirectSubscription<TSource, TResult>(
                        observer,
                        _selector,
                        _subscribe,
                        _unsubscribe
                    );
                }

                var sub = new ReplaySubscription<TSource, TResult>(
                    observer,
                    _getter,
                    _selector,
                    _subscribe,
                    _unsubscribe
                );
                return sub.Start();
            }
        }

        private sealed class EventOnlyObservable<T> : Observable<T>
        {
            private readonly Action<Action<T>> _subscribe;
            private readonly Action<Action<T>> _unsubscribe;

            public EventOnlyObservable(Action<Action<T>> subscribe, Action<Action<T>> unsubscribe)
            {
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
            }

            protected override IDisposable SubscribeCore(Observer<T> observer) =>
                new DirectSubscription<T>(observer, _subscribe, _unsubscribe);
        }

        private sealed class DirectSubscription<T> : IDisposable
        {
            private readonly Observer<T> _observer;
            private Action<Action<T>>? _unsubscribe;
            private Action<T>? _handler;

            public DirectSubscription(Observer<T> observer, Action<Action<T>> subscribe, Action<Action<T>> unsubscribe)
            {
                _observer = observer;
                _unsubscribe = unsubscribe;
                _handler = OnEvent;
                subscribe(_handler);
            }

            private void OnEvent(T value)
            {
                if (Volatile.Read(ref _unsubscribe) is null)
                    return;

                _observer.OnNext(value);
            }

            public void Dispose()
            {
                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                var handler = Interlocked.Exchange(ref _handler, null);
                if (unsubscribe is not null && handler is not null)
                {
                    unsubscribe(handler);
                }
            }
        }

        private sealed class DerivedDirectSubscription<TSource, TResult> : IDisposable
        {
            private readonly Observer<TResult> _observer;
            private readonly Func<TSource, TResult> _selector;
            private Action<Action<TSource>>? _unsubscribe;
            private Action<TSource>? _handler;

            public DerivedDirectSubscription(
                Observer<TResult> observer,
                Func<TSource, TResult> selector,
                Action<Action<TSource>> subscribe,
                Action<Action<TSource>> unsubscribe
            )
            {
                _observer = observer;
                _selector = selector;
                _unsubscribe = unsubscribe;
                _handler = OnEvent;
                subscribe(_handler);
            }

            private void OnEvent(TSource value)
            {
                if (Volatile.Read(ref _unsubscribe) is null)
                    return;

                _observer.OnNext(_selector(value));
            }

            public void Dispose()
            {
                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                var handler = Interlocked.Exchange(ref _handler, null);
                if (unsubscribe is not null && handler is not null)
                {
                    unsubscribe(handler);
                }
            }
        }

        private sealed class ReplaySubscription<TSource, TResult> : IDisposable
        {
            private readonly object _gate = new();
            private readonly Observer<TResult> _observer;
            private readonly Func<TResult> _getter;
            private readonly Func<TSource, TResult>? _selector;
            private readonly Action<Action<TSource>> _subscribe;
            private Action<Action<TSource>>? _unsubscribe;
            private Action<TSource>? _handler;
            private Queue<TResult>? _buffered;
            private bool _replaying = true;
            private bool _disposed;

            public ReplaySubscription(
                Observer<TResult> observer,
                Func<TResult> getter,
                Func<TSource, TResult>? selector,
                Action<Action<TSource>> subscribe,
                Action<Action<TSource>> unsubscribe
            )
            {
                _observer = observer;
                _getter = getter;
                _selector = selector;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
            }

            public IDisposable Start()
            {
                var handler = new Action<TSource>(OnEvent);
                _handler = handler;
                _subscribe(handler);

                TResult initial;
                try
                {
                    initial = _getter();
                }
                catch
                {
                    Dispose();
                    throw;
                }

                try
                {
                    _observer.OnNext(initial);
                    while (true)
                    {
                        TResult next;
                        lock (_gate)
                        {
                            if (_disposed || _observer.IsDisposed)
                            {
                                _replaying = false;
                                _buffered = null;
                                break;
                            }

                            if (_buffered is null || _buffered.Count == 0)
                            {
                                _replaying = false;
                                break;
                            }

                            next = _buffered.Dequeue();
                        }

                        _observer.OnNext(next);
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }

                if (_observer.IsDisposed)
                {
                    Dispose();
                    return Disposable.Empty;
                }

                return this;
            }

            private void OnEvent(TSource value)
            {
                var mapped = _selector is not null ? _selector(value) : (TResult)(object)value!;
                lock (_gate)
                {
                    if (_disposed)
                        return;

                    if (_replaying)
                    {
                        _buffered ??= new Queue<TResult>();
                        _buffered.Enqueue(mapped);
                        return;
                    }
                }

                _observer.OnNext(mapped);
            }

            public void Dispose()
            {
                lock (_gate)
                {
                    if (_disposed)
                        return;

                    _disposed = true;
                    _replaying = false;
                    _buffered = null;
                }

                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                var handler = Interlocked.Exchange(ref _handler, null);
                if (unsubscribe is not null && handler is not null)
                {
                    unsubscribe(handler);
                }
            }
        }
    }
}
