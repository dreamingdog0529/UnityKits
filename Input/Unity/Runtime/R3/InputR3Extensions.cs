using System;
using System.Threading;
using R3;

namespace UnityKits.Input.R3
{
    public static class InputR3Extensions
    {
        public static Observable<Unit> ObserveStarted(this InputButton button)
        {
            EnsureValid(button);
            return new ButtonObservable(button, InputService.SubscriptionPhase.Started);
        }

        public static Observable<Unit> ObservePerformed(this InputButton button)
        {
            EnsureValid(button);
            return new ButtonObservable(button, InputService.SubscriptionPhase.Performed);
        }

        public static Observable<Unit> ObserveCanceled(this InputButton button)
        {
            EnsureValid(button);
            return new ButtonObservable(button, InputService.SubscriptionPhase.Canceled);
        }

        public static Observable<T> ObserveStarted<T>(this InputValue<T> value)
            where T : struct
        {
            EnsureValid(value);
            return new ValueObservable<T>(value, InputService.SubscriptionPhase.Started);
        }

        public static Observable<T> ObservePerformed<T>(this InputValue<T> value)
            where T : struct
        {
            EnsureValid(value);
            return new ValueObservable<T>(value, InputService.SubscriptionPhase.Performed);
        }

        public static Observable<Unit> ObserveCanceled<T>(this InputValue<T> value)
            where T : struct
        {
            EnsureValid(value);
            return new ValueCanceledObservable<T>(value);
        }

        public static Observable<Unit> ObserveActiveMapsChanged(this InputService service)
        {
            if (service is null)
                throw new ArgumentNullException(nameof(service));

            return new ServiceActionObservable<InputService>(
                service,
                static s => s,
                static (s, h) => s.ActiveMapsChanged += h,
                static (s, h) => s.ActiveMapsChanged -= h
            );
        }

        public static Observable<bool> ObserveIsSuppressed(this InputService service, bool replayCurrent = true)
        {
            if (service is null)
                throw new ArgumentNullException(nameof(service));

            return new ServiceValueObservable<InputService, bool>(
                service,
                replayCurrent,
                static s => s,
                static s => s.IsSuppressed,
                static (s, h) => s.IsSuppressedChanged += h,
                static (s, h) => s.IsSuppressedChanged -= h
            );
        }

        public static Observable<Unit> ObserveBindingsChanged(this InputBindings bindings)
        {
            if (bindings is null)
                throw new ArgumentNullException(nameof(bindings));

            return new ServiceActionObservable<InputBindings>(
                bindings,
                static b => b.Service,
                static (b, h) => b.Changed += h,
                static (b, h) => b.Changed -= h
            );
        }

        public static Observable<bool> ObserveIsRebinding(this InputBindings bindings, bool replayCurrent = true)
        {
            if (bindings is null)
                throw new ArgumentNullException(nameof(bindings));

            return new ServiceValueObservable<InputBindings, bool>(
                bindings,
                replayCurrent,
                static b => b.Service,
                static b => b.IsRebinding,
                static (b, h) => b.IsRebindingChanged += h,
                static (b, h) => b.IsRebindingChanged -= h
            );
        }

        private static void EnsureValid(InputButton button)
        {
            if (!button.IsValid)
                throw new InvalidOperationException("未初期化の InputButton には購読できません。");
        }

        private static void EnsureValid<T>(InputValue<T> value)
            where T : struct
        {
            if (!value.IsValid)
                throw new InvalidOperationException("未初期化の InputValue には購読できません。");
        }

        private abstract class ServiceSubscription<T> : IDisposable
        {
            private InputService? _service;
            private Action? _onDisposing;
            private Observer<T>? _observer;

            protected ServiceSubscription(InputService service, Observer<T> observer)
            {
                _service = service;
                _observer = observer;
            }

            public void Dispose()
            {
                var service = Interlocked.Exchange(ref _service, null);
                if (service is null)
                    return;

                UnsubscribeSource();

                var onDisposing = Interlocked.Exchange(ref _onDisposing, null);
                if (onDisposing is not null)
                    service.Disposing -= onDisposing;

                Interlocked.Exchange(ref _observer, null);
            }

            protected void AttachLifecycle()
            {
                var service = _service;
                if (service is null)
                    return;

                var onDisposing = new Action(HandleDisposing);
                _onDisposing = onDisposing;
                service.Disposing += onDisposing;
            }

            protected void Emit(T value)
            {
                _observer?.OnNext(value);
            }

            protected abstract void UnsubscribeSource();

            private void HandleDisposing()
            {
                var observer = Interlocked.Exchange(ref _observer, null);
                Dispose();
                observer?.OnCompleted();
            }
        }

        private sealed class ButtonObservable : Observable<Unit>
        {
            private readonly InputButton _button;
            private readonly InputService.SubscriptionPhase _phase;

            public ButtonObservable(InputButton button, InputService.SubscriptionPhase phase)
            {
                _button = button;
                _phase = phase;
            }

            protected override IDisposable SubscribeCore(Observer<Unit> observer)
            {
                var service = _button.Service!;
                if (service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(service, _button, _phase, observer);
            }

            private sealed class Subscription : ServiceSubscription<Unit>
            {
                private IDisposable? _inner;

                public Subscription(
                    InputService service,
                    InputButton button,
                    InputService.SubscriptionPhase phase,
                    Observer<Unit> observer
                )
                    : base(service, observer)
                {
                    _inner = phase switch
                    {
                        InputService.SubscriptionPhase.Started => button.OnStarted(HandleEmit),
                        InputService.SubscriptionPhase.Performed => button.OnPerformed(HandleEmit),
                        InputService.SubscriptionPhase.Canceled => button.OnCanceled(HandleEmit),
                        _ => NoOpDisposable.Instance,
                    };
                    AttachLifecycle();
                }

                protected override void UnsubscribeSource()
                {
                    Interlocked.Exchange(ref _inner, null)?.Dispose();
                }

                private void HandleEmit()
                {
                    Emit(Unit.Default);
                }
            }
        }

        private sealed class ValueObservable<T> : Observable<T>
            where T : struct
        {
            private readonly InputValue<T> _value;
            private readonly InputService.SubscriptionPhase _phase;

            public ValueObservable(InputValue<T> value, InputService.SubscriptionPhase phase)
            {
                _value = value;
                _phase = phase;
            }

            protected override IDisposable SubscribeCore(Observer<T> observer)
            {
                var service = _value.Service!;
                if (service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(service, _value, _phase, observer);
            }

            private sealed class Subscription : ServiceSubscription<T>
            {
                private IDisposable? _inner;

                public Subscription(
                    InputService service,
                    InputValue<T> value,
                    InputService.SubscriptionPhase phase,
                    Observer<T> observer
                )
                    : base(service, observer)
                {
                    _inner = phase switch
                    {
                        InputService.SubscriptionPhase.Started => value.OnStarted(Emit),
                        InputService.SubscriptionPhase.Performed => value.OnPerformed(Emit),
                        _ => NoOpDisposable.Instance,
                    };
                    AttachLifecycle();
                }

                protected override void UnsubscribeSource()
                {
                    Interlocked.Exchange(ref _inner, null)?.Dispose();
                }
            }
        }

        private sealed class ValueCanceledObservable<T> : Observable<Unit>
            where T : struct
        {
            private readonly InputValue<T> _value;

            public ValueCanceledObservable(InputValue<T> value)
            {
                _value = value;
            }

            protected override IDisposable SubscribeCore(Observer<Unit> observer)
            {
                var service = _value.Service!;
                if (service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(service, _value, observer);
            }

            private sealed class Subscription : ServiceSubscription<Unit>
            {
                private IDisposable? _inner;

                public Subscription(InputService service, InputValue<T> value, Observer<Unit> observer)
                    : base(service, observer)
                {
                    _inner = value.OnCanceled(HandleEmit);
                    AttachLifecycle();
                }

                protected override void UnsubscribeSource()
                {
                    Interlocked.Exchange(ref _inner, null)?.Dispose();
                }

                private void HandleEmit()
                {
                    Emit(Unit.Default);
                }
            }
        }

        private sealed class ServiceActionObservable<TSource> : Observable<Unit>
            where TSource : class
        {
            private readonly TSource _source;
            private readonly Func<TSource, InputService> _getService;
            private readonly Action<TSource, Action> _subscribe;
            private readonly Action<TSource, Action> _unsubscribe;

            public ServiceActionObservable(
                TSource source,
                Func<TSource, InputService> getService,
                Action<TSource, Action> subscribe,
                Action<TSource, Action> unsubscribe
            )
            {
                _source = source;
                _getService = getService;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
            }

            protected override IDisposable SubscribeCore(Observer<Unit> observer)
            {
                var service = _getService(_source);
                if (service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(service, _source, observer, _subscribe, _unsubscribe);
            }

            private sealed class Subscription : ServiceSubscription<Unit>
            {
                private readonly Action<TSource, Action> _unsubscribe;
                private TSource? _source;
                private Action? _onChanged;

                public Subscription(
                    InputService service,
                    TSource source,
                    Observer<Unit> observer,
                    Action<TSource, Action> subscribe,
                    Action<TSource, Action> unsubscribe
                )
                    : base(service, observer)
                {
                    _source = source;
                    _unsubscribe = unsubscribe;
                    _onChanged = HandleChanged;
                    subscribe(source, _onChanged);
                    AttachLifecycle();
                }

                protected override void UnsubscribeSource()
                {
                    var source = Interlocked.Exchange(ref _source, null);
                    var onChanged = Interlocked.Exchange(ref _onChanged, null);
                    if (source is not null && onChanged is not null)
                        _unsubscribe(source, onChanged);
                }

                private void HandleChanged()
                {
                    Emit(Unit.Default);
                }
            }
        }

        private sealed class ServiceValueObservable<TSource, TValue> : Observable<TValue>
            where TSource : class
        {
            private readonly TSource _source;
            private readonly bool _replayCurrent;
            private readonly Func<TSource, InputService> _getService;
            private readonly Func<TSource, TValue> _getCurrent;
            private readonly Action<TSource, Action<TValue>> _subscribe;
            private readonly Action<TSource, Action<TValue>> _unsubscribe;

            public ServiceValueObservable(
                TSource source,
                bool replayCurrent,
                Func<TSource, InputService> getService,
                Func<TSource, TValue> getCurrent,
                Action<TSource, Action<TValue>> subscribe,
                Action<TSource, Action<TValue>> unsubscribe
            )
            {
                _source = source;
                _replayCurrent = replayCurrent;
                _getService = getService;
                _getCurrent = getCurrent;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
            }

            protected override IDisposable SubscribeCore(Observer<TValue> observer)
            {
                var service = _getService(_source);
                if (service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(
                    service,
                    _source,
                    observer,
                    _replayCurrent,
                    _getCurrent,
                    _subscribe,
                    _unsubscribe
                );
            }

            private sealed class Subscription : ServiceSubscription<TValue>
            {
                private readonly Action<TSource, Action<TValue>> _unsubscribe;
                private TSource? _source;
                private Action<TValue>? _onChanged;

                public Subscription(
                    InputService service,
                    TSource source,
                    Observer<TValue> observer,
                    bool replayCurrent,
                    Func<TSource, TValue> getCurrent,
                    Action<TSource, Action<TValue>> subscribe,
                    Action<TSource, Action<TValue>> unsubscribe
                )
                    : base(service, observer)
                {
                    _source = source;
                    _unsubscribe = unsubscribe;
                    _onChanged = Emit;
                    subscribe(source, _onChanged);
                    AttachLifecycle();

                    if (replayCurrent)
                    {
                        try
                        {
                            observer.OnNext(getCurrent(source));
                        }
                        catch
                        {
                            Dispose();
                            throw;
                        }
                    }
                }

                protected override void UnsubscribeSource()
                {
                    var source = Interlocked.Exchange(ref _source, null);
                    var onChanged = Interlocked.Exchange(ref _onChanged, null);
                    if (source is not null && onChanged is not null)
                        _unsubscribe(source, onChanged);
                }
            }
        }
    }
}
