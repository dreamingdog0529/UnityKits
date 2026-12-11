using System;
using System.Collections.Generic;
using System.Threading;
using R3;
using UnityEngine.InputSystem;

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

        public static Observable<bool> ObserveIsActive(this InputButton button, bool replayCurrent = true)
        {
            EnsureValid(button);
            return new ButtonIsActiveObservable(button, replayCurrent);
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

        public static Observable<InputDevice?> ObserveActiveDevice(this InputDevices devices, bool replayCurrent = true)
        {
            if (devices is null)
                throw new ArgumentNullException(nameof(devices));

            return new ServiceProjectedStateObservable<InputDevices, InputDevice?>(
                devices,
                replayCurrent,
                static d => d.Service,
                static d => d.ActiveDevice,
                static (d, h) => d.ActiveDeviceChanged += h,
                static (d, h) => d.ActiveDeviceChanged -= h,
                EqualityComparer<InputDevice?>.Default
            );
        }

        public static Observable<InputDeviceFamily> ObserveActiveDeviceFamily(
            this InputDevices devices,
            bool replayCurrent = true
        )
        {
            if (devices is null)
                throw new ArgumentNullException(nameof(devices));

            return new ServiceProjectedStateObservable<InputDevices, InputDeviceFamily>(
                devices,
                replayCurrent,
                static d => d.Service,
                static d => d.ActiveDeviceFamily,
                static (d, h) => d.ActiveDeviceChanged += h,
                static (d, h) => d.ActiveDeviceChanged -= h,
                EqualityComparer<InputDeviceFamily>.Default
            );
        }

        public static Observable<bool> ObserveIsDeviceLost(this InputDevices devices, bool replayCurrent = true)
        {
            if (devices is null)
                throw new ArgumentNullException(nameof(devices));

            return new DeviceLostStateObservable(devices, replayCurrent);
        }

        public static Observable<Unit> ObserveAssignedDevicesChanged(this InputDevices devices)
        {
            if (devices is null)
                throw new ArgumentNullException(nameof(devices));

            return new ServiceActionObservable<InputDevices>(
                devices,
                static d => d.Service,
                static (d, h) => d.AssignedDevicesChanged += h,
                static (d, h) => d.AssignedDevicesChanged -= h
            );
        }

        public static Observable<InputDevice> ObserveDeviceLost(this InputDevices devices)
        {
            if (devices is null)
                throw new ArgumentNullException(nameof(devices));

            return new ServiceEventObservable<InputDevices, InputDevice>(
                devices,
                static d => d.Service,
                static (d, h) => d.DeviceLost += h,
                static (d, h) => d.DeviceLost -= h
            );
        }

        public static Observable<InputDevice> ObserveDeviceRegained(this InputDevices devices)
        {
            if (devices is null)
                throw new ArgumentNullException(nameof(devices));

            return new ServiceEventObservable<InputDevices, InputDevice>(
                devices,
                static d => d.Service,
                static (d, h) => d.DeviceRegained += h,
                static (d, h) => d.DeviceRegained -= h
            );
        }

        public static Observable<Unit> ObserveAdjustmentsChanged(this InputAdjustments adjustments)
        {
            if (adjustments is null)
                throw new ArgumentNullException(nameof(adjustments));

            return new ServiceActionObservable<InputAdjustments>(
                adjustments,
                static a => a.Service,
                static (a, h) => a.Changed += h,
                static (a, h) => a.Changed -= h
            );
        }

        public static Observable<Unit> ObserveHintsChanged(this InputHints hints)
        {
            if (hints is null)
                throw new ArgumentNullException(nameof(hints));

            return new ServiceActionObservable<InputHints>(
                hints,
                static h => h.Service,
                static (h, handler) => h.Changed += handler,
                static (h, handler) => h.Changed -= handler
            );
        }

        public static Observable<InputHint> ObserveHint(
            this InputHints hints,
            InputAction action,
            bool replayCurrent = true
        )
        {
            if (hints is null)
                throw new ArgumentNullException(nameof(hints));
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            return new ServiceProjectedStateObservable<InputHints, InputHint>(
                hints,
                replayCurrent,
                static h => h.Service,
                h => h.GetHint(action),
                static (h, handler) => h.Changed += handler,
                static (h, handler) => h.Changed -= handler,
                EqualityComparer<InputHint>.Default
            );
        }

        public static Observable<InputHint> ObserveHint(
            this InputHints hints,
            InputButton button,
            bool replayCurrent = true
        )
        {
            if (hints is null)
                throw new ArgumentNullException(nameof(hints));
            EnsureValid(button);

            return ObserveHint(hints, button.Action!, replayCurrent);
        }

        public static Observable<InputHint> ObserveHint<T>(
            this InputHints hints,
            InputValue<T> value,
            bool replayCurrent = true
        )
            where T : struct
        {
            if (hints is null)
                throw new ArgumentNullException(nameof(hints));
            EnsureValid(value);

            return ObserveHint(hints, value.Action!, replayCurrent);
        }

        public static Observable<InputHint> ObserveHint(
            this InputHints hints,
            string mapName,
            string actionName,
            bool replayCurrent = true
        )
        {
            if (hints is null)
                throw new ArgumentNullException(nameof(hints));

            var action = hints.Service.ResolveActionInternal(mapName, actionName);
            return ObserveHint(hints, action, replayCurrent);
        }

        public static Observable<InputPlayer> ObservePlayerJoined(this InputSession session)
        {
            if (session is null)
                throw new ArgumentNullException(nameof(session));

            return new SessionEventObservable<InputPlayer>(
                session,
                static (s, h) => s.PlayerJoined += h,
                static (s, h) => s.PlayerJoined -= h
            );
        }

        public static Observable<InputPlayer> ObservePlayerLeft(this InputSession session)
        {
            if (session is null)
                throw new ArgumentNullException(nameof(session));

            return new SessionEventObservable<InputPlayer>(
                session,
                static (s, h) => s.PlayerLeft += h,
                static (s, h) => s.PlayerLeft -= h
            );
        }

        public static Observable<(InputPlayer Player, InputDevice Device)> ObservePlayerDeviceLost(
            this InputSession session
        )
        {
            if (session is null)
                throw new ArgumentNullException(nameof(session));

            return new SessionDeviceEventObservable(
                session,
                static (s, h) => s.PlayerDeviceLost += h,
                static (s, h) => s.PlayerDeviceLost -= h
            );
        }

        public static Observable<(InputPlayer Player, InputDevice Device)> ObservePlayerDeviceRegained(
            this InputSession session
        )
        {
            if (session is null)
                throw new ArgumentNullException(nameof(session));

            return new SessionDeviceEventObservable(
                session,
                static (s, h) => s.PlayerDeviceRegained += h,
                static (s, h) => s.PlayerDeviceRegained -= h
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

        private abstract class SessionSubscription<T> : IDisposable
        {
            private InputSession? _session;
            private Action? _onDisposing;
            private Observer<T>? _observer;

            protected SessionSubscription(InputSession session, Observer<T> observer)
            {
                _session = session;
                _observer = observer;
            }

            public void Dispose()
            {
                var session = Interlocked.Exchange(ref _session, null);
                if (session is null)
                    return;

                UnsubscribeSource();

                var onDisposing = Interlocked.Exchange(ref _onDisposing, null);
                if (onDisposing is not null)
                    session.Disposing -= onDisposing;

                Interlocked.Exchange(ref _observer, null);
            }

            protected void AttachLifecycle()
            {
                var session = _session;
                if (session is null)
                    return;

                var onDisposing = new Action(HandleDisposing);
                _onDisposing = onDisposing;
                session.Disposing += onDisposing;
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

        private sealed class ButtonIsActiveObservable : Observable<bool>
        {
            private readonly InputButton _button;
            private readonly bool _replayCurrent;

            public ButtonIsActiveObservable(InputButton button, bool replayCurrent)
            {
                _button = button;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<bool> observer)
            {
                var service = _button.Service!;
                if (service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(service, _button, _replayCurrent, observer);
            }

            private sealed class Subscription : ServiceSubscription<bool>
            {
                private readonly InputButton _button;
                private InputService? _service;
                private Action? _onAfterUpdate;
                private Action<bool>? _onSuppressedChanged;
                private Action? _onStateEvent;
                private bool _lastValue;

                public Subscription(
                    InputService service,
                    InputButton button,
                    bool replayCurrent,
                    Observer<bool> observer
                )
                    : base(service, observer)
                {
                    _service = service;
                    _button = button;
                    _lastValue = button.IsActive;

                    _onAfterUpdate = CheckAndEmit;
                    _onSuppressedChanged = _ => CheckAndEmit();
                    _onStateEvent = CheckAndEmit;

                    InputSystem.onAfterUpdate += _onAfterUpdate;
                    service.IsSuppressedChanged += _onSuppressedChanged;
                    service.ActiveMapsChanged += _onStateEvent;
                    service.Adjustments.Changed += _onStateEvent;
                    AttachLifecycle();

                    if (replayCurrent)
                    {
                        try
                        {
                            observer.OnNext(_lastValue);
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
                    var onAfterUpdate = Interlocked.Exchange(ref _onAfterUpdate, null);
                    if (onAfterUpdate is not null)
                        InputSystem.onAfterUpdate -= onAfterUpdate;

                    var service = Interlocked.Exchange(ref _service, null);
                    var onSuppressed = Interlocked.Exchange(ref _onSuppressedChanged, null);
                    var onState = Interlocked.Exchange(ref _onStateEvent, null);
                    if (service is not null)
                    {
                        if (onSuppressed is not null)
                            service.IsSuppressedChanged -= onSuppressed;
                        if (onState is not null)
                        {
                            service.ActiveMapsChanged -= onState;
                            service.Adjustments.Changed -= onState;
                        }
                    }
                }

                private void CheckAndEmit()
                {
                    var service = _service;
                    if (service is null || service.IsDisposed)
                        return;

                    var current = _button.IsActive;
                    if (current == _lastValue)
                        return;

                    _lastValue = current;
                    Emit(current);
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

        private sealed class ServiceEventObservable<TSource, TValue> : Observable<TValue>
            where TSource : class
        {
            private readonly TSource _source;
            private readonly Func<TSource, InputService> _getService;
            private readonly Action<TSource, Action<TValue>> _subscribe;
            private readonly Action<TSource, Action<TValue>> _unsubscribe;

            public ServiceEventObservable(
                TSource source,
                Func<TSource, InputService> getService,
                Action<TSource, Action<TValue>> subscribe,
                Action<TSource, Action<TValue>> unsubscribe
            )
            {
                _source = source;
                _getService = getService;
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

                return new Subscription(service, _source, observer, _subscribe, _unsubscribe);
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

        private sealed class ServiceProjectedStateObservable<TSource, TValue> : Observable<TValue>
            where TSource : class
        {
            private readonly TSource _source;
            private readonly bool _replayCurrent;
            private readonly Func<TSource, InputService> _getService;
            private readonly Func<TSource, TValue> _getCurrent;
            private readonly Action<TSource, Action> _subscribe;
            private readonly Action<TSource, Action> _unsubscribe;
            private readonly IEqualityComparer<TValue> _comparer;

            public ServiceProjectedStateObservable(
                TSource source,
                bool replayCurrent,
                Func<TSource, InputService> getService,
                Func<TSource, TValue> getCurrent,
                Action<TSource, Action> subscribe,
                Action<TSource, Action> unsubscribe,
                IEqualityComparer<TValue> comparer
            )
            {
                _source = source;
                _replayCurrent = replayCurrent;
                _getService = getService;
                _getCurrent = getCurrent;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
                _comparer = comparer;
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
                    _unsubscribe,
                    _comparer
                );
            }

            private sealed class Subscription : ServiceSubscription<TValue>
            {
                private readonly Func<TSource, TValue> _getCurrent;
                private readonly Action<TSource, Action> _unsubscribe;
                private readonly IEqualityComparer<TValue> _comparer;
                private TSource? _source;
                private Action? _onChanged;
                private TValue _lastValue;

                public Subscription(
                    InputService service,
                    TSource source,
                    Observer<TValue> observer,
                    bool replayCurrent,
                    Func<TSource, TValue> getCurrent,
                    Action<TSource, Action> subscribe,
                    Action<TSource, Action> unsubscribe,
                    IEqualityComparer<TValue> comparer
                )
                    : base(service, observer)
                {
                    _source = source;
                    _getCurrent = getCurrent;
                    _unsubscribe = unsubscribe;
                    _comparer = comparer;
                    _lastValue = getCurrent(source);
                    _onChanged = HandleChanged;
                    subscribe(source, _onChanged);
                    AttachLifecycle();

                    if (replayCurrent)
                    {
                        try
                        {
                            observer.OnNext(_lastValue);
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

                private void HandleChanged()
                {
                    var source = _source;
                    if (source is null)
                        return;

                    var current = _getCurrent(source);
                    if (_comparer.Equals(_lastValue, current))
                        return;

                    _lastValue = current;
                    Emit(current);
                }
            }
        }

        private sealed class DeviceLostStateObservable : Observable<bool>
        {
            private readonly InputDevices _devices;
            private readonly bool _replayCurrent;

            public DeviceLostStateObservable(InputDevices devices, bool replayCurrent)
            {
                _devices = devices;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<bool> observer)
            {
                var service = _devices.Service;
                if (service.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(service, _devices, _replayCurrent, observer);
            }

            private sealed class Subscription : ServiceSubscription<bool>
            {
                private InputDevices? _devices;
                private Action<InputDevice>? _onDeviceEvent;
                private Action? _onAssignedChanged;
                private bool _lastValue;

                public Subscription(
                    InputService service,
                    InputDevices devices,
                    bool replayCurrent,
                    Observer<bool> observer
                )
                    : base(service, observer)
                {
                    _devices = devices;
                    _lastValue = devices.HasLostDevice;
                    _onDeviceEvent = _ => CheckAndEmit();
                    _onAssignedChanged = CheckAndEmit;

                    devices.DeviceLost += _onDeviceEvent;
                    devices.DeviceRegained += _onDeviceEvent;
                    devices.AssignedDevicesChanged += _onAssignedChanged;
                    AttachLifecycle();

                    if (replayCurrent)
                    {
                        try
                        {
                            observer.OnNext(_lastValue);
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
                    var devices = Interlocked.Exchange(ref _devices, null);
                    var onDevice = Interlocked.Exchange(ref _onDeviceEvent, null);
                    var onAssigned = Interlocked.Exchange(ref _onAssignedChanged, null);
                    if (devices is not null)
                    {
                        if (onDevice is not null)
                        {
                            devices.DeviceLost -= onDevice;
                            devices.DeviceRegained -= onDevice;
                        }

                        if (onAssigned is not null)
                            devices.AssignedDevicesChanged -= onAssigned;
                    }
                }

                private void CheckAndEmit()
                {
                    var devices = _devices;
                    if (devices is null)
                        return;

                    var current = devices.HasLostDevice;
                    if (current == _lastValue)
                        return;

                    _lastValue = current;
                    Emit(current);
                }
            }
        }

        private sealed class SessionEventObservable<TValue> : Observable<TValue>
        {
            private readonly InputSession _session;
            private readonly Action<InputSession, Action<TValue>> _subscribe;
            private readonly Action<InputSession, Action<TValue>> _unsubscribe;

            public SessionEventObservable(
                InputSession session,
                Action<InputSession, Action<TValue>> subscribe,
                Action<InputSession, Action<TValue>> unsubscribe
            )
            {
                _session = session;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
            }

            protected override IDisposable SubscribeCore(Observer<TValue> observer)
            {
                if (_session.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(_session, observer, _subscribe, _unsubscribe);
            }

            private sealed class Subscription : SessionSubscription<TValue>
            {
                private readonly Action<InputSession, Action<TValue>> _unsubscribe;
                private InputSession? _session;
                private Action<TValue>? _handler;

                public Subscription(
                    InputSession session,
                    Observer<TValue> observer,
                    Action<InputSession, Action<TValue>> subscribe,
                    Action<InputSession, Action<TValue>> unsubscribe
                )
                    : base(session, observer)
                {
                    _session = session;
                    _unsubscribe = unsubscribe;
                    _handler = Emit;
                    subscribe(session, _handler);
                    AttachLifecycle();
                }

                protected override void UnsubscribeSource()
                {
                    var session = Interlocked.Exchange(ref _session, null);
                    var handler = Interlocked.Exchange(ref _handler, null);
                    if (session is not null && handler is not null)
                        _unsubscribe(session, handler);
                }
            }
        }

        private sealed class SessionDeviceEventObservable : Observable<(InputPlayer Player, InputDevice Device)>
        {
            private readonly InputSession _session;
            private readonly Action<InputSession, Action<InputPlayer, InputDevice>> _subscribe;
            private readonly Action<InputSession, Action<InputPlayer, InputDevice>> _unsubscribe;

            public SessionDeviceEventObservable(
                InputSession session,
                Action<InputSession, Action<InputPlayer, InputDevice>> subscribe,
                Action<InputSession, Action<InputPlayer, InputDevice>> unsubscribe
            )
            {
                _session = session;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
            }

            protected override IDisposable SubscribeCore(Observer<(InputPlayer Player, InputDevice Device)> observer)
            {
                if (_session.IsDisposed)
                {
                    observer.OnCompleted();
                    return NoOpDisposable.Instance;
                }

                return new Subscription(_session, observer, _subscribe, _unsubscribe);
            }

            private sealed class Subscription : SessionSubscription<(InputPlayer Player, InputDevice Device)>
            {
                private readonly Action<InputSession, Action<InputPlayer, InputDevice>> _unsubscribe;
                private InputSession? _session;
                private Action<InputPlayer, InputDevice>? _handler;

                public Subscription(
                    InputSession session,
                    Observer<(InputPlayer Player, InputDevice Device)> observer,
                    Action<InputSession, Action<InputPlayer, InputDevice>> subscribe,
                    Action<InputSession, Action<InputPlayer, InputDevice>> unsubscribe
                )
                    : base(session, observer)
                {
                    _session = session;
                    _unsubscribe = unsubscribe;
                    _handler = HandleEmit;
                    subscribe(session, _handler);
                    AttachLifecycle();
                }

                protected override void UnsubscribeSource()
                {
                    var session = Interlocked.Exchange(ref _session, null);
                    var handler = Interlocked.Exchange(ref _handler, null);
                    if (session is not null && handler is not null)
                        _unsubscribe(session, handler);
                }

                private void HandleEmit(InputPlayer player, InputDevice device)
                {
                    Emit((player, device));
                }
            }
        }
    }
}
