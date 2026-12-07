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

            return new ActiveMapsChangedObservable(service);
        }

        public static Observable<bool> ObserveIsSuppressed(this InputService service, bool replayCurrent = true)
        {
            if (service is null)
                throw new ArgumentNullException(nameof(service));

            return new IsSuppressedObservable(service, replayCurrent);
        }

        public static Observable<Unit> ObserveBindingsChanged(this InputBindings bindings)
        {
            if (bindings is null)
                throw new ArgumentNullException(nameof(bindings));

            return new BindingsChangedObservable(bindings);
        }

        public static Observable<bool> ObserveIsRebinding(this InputBindings bindings, bool replayCurrent = true)
        {
            if (bindings is null)
                throw new ArgumentNullException(nameof(bindings));

            return new IsRebindingObservable(bindings, replayCurrent);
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

                Action emit = () => observer.OnNext(Unit.Default);
                var inner = _phase switch
                {
                    InputService.SubscriptionPhase.Started => _button.OnStarted(emit),
                    InputService.SubscriptionPhase.Performed => _button.OnPerformed(emit),
                    InputService.SubscriptionPhase.Canceled => _button.OnCanceled(emit),
                    _ => NoOpDisposable.Instance,
                };

                return new LifecycleSubscription<Unit>(service, inner, observer);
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

                Action<T> emit = observer.OnNext;
                var inner = _phase switch
                {
                    InputService.SubscriptionPhase.Started => _value.OnStarted(emit),
                    InputService.SubscriptionPhase.Performed => _value.OnPerformed(emit),
                    _ => NoOpDisposable.Instance,
                };

                return new LifecycleSubscription<T>(service, inner, observer);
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

                var inner = _value.OnCanceled(() => observer.OnNext(Unit.Default));
                return new LifecycleSubscription<Unit>(service, inner, observer);
            }
        }

        private sealed class ActiveMapsChangedObservable : Observable<Unit>
        {
            private readonly InputService _service;

            public ActiveMapsChangedObservable(InputService service)
            {
                _service = service;
            }

            protected override IDisposable SubscribeCore(Observer<Unit> observer)
            {
                if (_service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(_service, observer);
            }

            private sealed class Subscription : IDisposable
            {
                private InputService? _service;
                private Action? _onChanged;
                private Action? _onDisposing;
                private Observer<Unit>? _observer;

                public Subscription(InputService service, Observer<Unit> observer)
                {
                    _service = service;
                    _observer = observer;
                    _onChanged = HandleChanged;
                    _onDisposing = HandleDisposing;
                    service.ActiveMapsChanged += _onChanged;
                    service.Disposing += _onDisposing;
                }

                public void Dispose()
                {
                    var service = Interlocked.Exchange(ref _service, null);
                    if (service is null)
                        return;

                    var onChanged = Interlocked.Exchange(ref _onChanged, null);
                    if (onChanged is not null)
                        service.ActiveMapsChanged -= onChanged;

                    var onDisposing = Interlocked.Exchange(ref _onDisposing, null);
                    if (onDisposing is not null)
                        service.Disposing -= onDisposing;

                    Interlocked.Exchange(ref _observer, null);
                }

                private void HandleChanged()
                {
                    _observer?.OnNext(Unit.Default);
                }

                private void HandleDisposing()
                {
                    var observer = Interlocked.Exchange(ref _observer, null);
                    Dispose();
                    observer?.OnCompleted();
                }
            }
        }

        private sealed class IsSuppressedObservable : Observable<bool>
        {
            private readonly InputService _service;
            private readonly bool _replayCurrent;

            public IsSuppressedObservable(InputService service, bool replayCurrent)
            {
                _service = service;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<bool> observer)
            {
                if (_service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(_service, observer, _replayCurrent);
            }

            private sealed class Subscription : IDisposable
            {
                private InputService? _service;
                private Action<bool>? _onChanged;
                private Action? _onDisposing;
                private Observer<bool>? _observer;

                public Subscription(InputService service, Observer<bool> observer, bool replayCurrent)
                {
                    _service = service;
                    _observer = observer;
                    _onChanged = HandleChanged;
                    _onDisposing = HandleDisposing;
                    service.IsSuppressedChanged += _onChanged;
                    service.Disposing += _onDisposing;

                    if (replayCurrent)
                        observer.OnNext(service.IsSuppressed);
                }

                public void Dispose()
                {
                    var service = Interlocked.Exchange(ref _service, null);
                    if (service is null)
                        return;

                    var onChanged = Interlocked.Exchange(ref _onChanged, null);
                    if (onChanged is not null)
                        service.IsSuppressedChanged -= onChanged;

                    var onDisposing = Interlocked.Exchange(ref _onDisposing, null);
                    if (onDisposing is not null)
                        service.Disposing -= onDisposing;

                    Interlocked.Exchange(ref _observer, null);
                }

                private void HandleChanged(bool value)
                {
                    _observer?.OnNext(value);
                }

                private void HandleDisposing()
                {
                    var observer = Interlocked.Exchange(ref _observer, null);
                    Dispose();
                    observer?.OnCompleted();
                }
            }
        }

        private sealed class BindingsChangedObservable : Observable<Unit>
        {
            private readonly InputBindings _bindings;

            public BindingsChangedObservable(InputBindings bindings)
            {
                _bindings = bindings;
            }

            protected override IDisposable SubscribeCore(Observer<Unit> observer)
            {
                var service = _bindings.Service;
                if (service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(service, _bindings, observer);
            }

            private sealed class Subscription : IDisposable
            {
                private InputService? _service;
                private InputBindings? _bindings;
                private Action? _onChanged;
                private Action? _onDisposing;
                private Observer<Unit>? _observer;

                public Subscription(InputService service, InputBindings bindings, Observer<Unit> observer)
                {
                    _service = service;
                    _bindings = bindings;
                    _observer = observer;
                    _onChanged = HandleChanged;
                    _onDisposing = HandleDisposing;
                    bindings.Changed += _onChanged;
                    service.Disposing += _onDisposing;
                }

                public void Dispose()
                {
                    var service = Interlocked.Exchange(ref _service, null);
                    if (service is null)
                        return;

                    var bindings = Interlocked.Exchange(ref _bindings, null);
                    var onChanged = Interlocked.Exchange(ref _onChanged, null);
                    if (bindings is not null && onChanged is not null)
                        bindings.Changed -= onChanged;

                    var onDisposing = Interlocked.Exchange(ref _onDisposing, null);
                    if (onDisposing is not null)
                        service.Disposing -= onDisposing;

                    Interlocked.Exchange(ref _observer, null);
                }

                private void HandleChanged()
                {
                    _observer?.OnNext(Unit.Default);
                }

                private void HandleDisposing()
                {
                    var observer = Interlocked.Exchange(ref _observer, null);
                    Dispose();
                    observer?.OnCompleted();
                }
            }
        }

        private sealed class IsRebindingObservable : Observable<bool>
        {
            private readonly InputBindings _bindings;
            private readonly bool _replayCurrent;

            public IsRebindingObservable(InputBindings bindings, bool replayCurrent)
            {
                _bindings = bindings;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<bool> observer)
            {
                var service = _bindings.Service;
                if (service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(service, _bindings, observer, _replayCurrent);
            }

            private sealed class Subscription : IDisposable
            {
                private InputService? _service;
                private InputBindings? _bindings;
                private Action<bool>? _onChanged;
                private Action? _onDisposing;
                private Observer<bool>? _observer;

                public Subscription(
                    InputService service,
                    InputBindings bindings,
                    Observer<bool> observer,
                    bool replayCurrent
                )
                {
                    _service = service;
                    _bindings = bindings;
                    _observer = observer;
                    _onChanged = HandleChanged;
                    _onDisposing = HandleDisposing;
                    bindings.IsRebindingChanged += _onChanged;
                    service.Disposing += _onDisposing;

                    if (replayCurrent)
                        observer.OnNext(bindings.IsRebinding);
                }

                public void Dispose()
                {
                    var service = Interlocked.Exchange(ref _service, null);
                    if (service is null)
                        return;

                    var bindings = Interlocked.Exchange(ref _bindings, null);
                    var onChanged = Interlocked.Exchange(ref _onChanged, null);
                    if (bindings is not null && onChanged is not null)
                        bindings.IsRebindingChanged -= onChanged;

                    var onDisposing = Interlocked.Exchange(ref _onDisposing, null);
                    if (onDisposing is not null)
                        service.Disposing -= onDisposing;

                    Interlocked.Exchange(ref _observer, null);
                }

                private void HandleChanged(bool value)
                {
                    _observer?.OnNext(value);
                }

                private void HandleDisposing()
                {
                    var observer = Interlocked.Exchange(ref _observer, null);
                    Dispose();
                    observer?.OnCompleted();
                }
            }
        }

        private sealed class LifecycleSubscription<T> : IDisposable
        {
            private InputService? _service;
            private IDisposable? _inner;
            private Action? _onDisposing;
            private Observer<T>? _observer;

            public LifecycleSubscription(InputService service, IDisposable inner, Observer<T> observer)
            {
                _service = service;
                _inner = inner;
                _observer = observer;
                _onDisposing = HandleDisposing;
                service.Disposing += _onDisposing;
            }

            public void Dispose()
            {
                var service = Interlocked.Exchange(ref _service, null);
                if (service is null)
                    return;

                var onDisposing = Interlocked.Exchange(ref _onDisposing, null);
                if (onDisposing is not null)
                    service.Disposing -= onDisposing;

                var inner = Interlocked.Exchange(ref _inner, null);
                inner?.Dispose();

                Interlocked.Exchange(ref _observer, null);
            }

            private void HandleDisposing()
            {
                var observer = Interlocked.Exchange(ref _observer, null);
                Dispose();
                observer?.OnCompleted();
            }
        }
    }
}
