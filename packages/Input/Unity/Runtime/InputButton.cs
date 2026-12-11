using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public readonly struct InputButton : IEquatable<InputButton>
    {
        private readonly InputAction? _action;
        private readonly ActionState? _actionState;

        internal InputButton(InputAction action, ActionState actionState)
        {
            _action = action;
            _actionState = actionState;
        }

        internal InputAction? Action => _action;

        internal ActionState? State => _actionState;

        internal InputService? Service => _actionState?.Service;

        public bool IsValid => _action is not null;

        public string Name => _action?.name ?? string.Empty;

        public bool IsEnabled => _action is not null && _action.enabled;

        public bool IsPressed
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var action = _action;
                if (action is null || !action.enabled)
                    return false;

                var state = _actionState!;
                if (IsTriggerRole(state.Role))
                    return state.TriggerPressed;

                return action.IsPressed();
            }
        }

        public bool IsActive
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var action = _action;
                if (action is null || !action.enabled)
                    return false;

                var state = _actionState!;
                return state.ButtonMode == ButtonActivationMode.Toggle ? state.ToggleActive : IsPressed;
            }
        }

        public void ResetToggle()
        {
            _actionState?.ResetToggle();
        }

        public bool WasPressedThisFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var action = _action;
                if (action is null || !action.enabled)
                    return false;

                var state = _actionState!;
                var mapState = state.MapState;
                var currentStep = mapState.Service.CurrentUpdateStep;
                if (mapState.ActivatedAtStep == currentStep)
                    return false;

                if (IsTriggerRole(state.Role))
                    return state.TriggerPressedAtStep == currentStep;

                return action.WasPressedThisFrame();
            }
        }

        public bool WasReleasedThisFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var action = _action;
                if (action is null || !action.enabled)
                    return false;

                var state = _actionState!;
                var mapState = state.MapState;
                var currentStep = mapState.Service.CurrentUpdateStep;
                if (mapState.ActivatedAtStep == currentStep)
                    return false;

                if (IsTriggerRole(state.Role))
                    return state.TriggerReleasedAtStep == currentStep;

                return action.WasReleasedThisFrame();
            }
        }

        public bool WasPerformedThisFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var action = _action;
                if (action is null || !action.enabled)
                    return false;

                var state = _actionState!;
                var mapState = state.MapState;
                var currentStep = mapState.Service.CurrentUpdateStep;
                if (mapState.ActivatedAtStep == currentStep)
                    return false;

                if (IsTriggerRole(state.Role))
                    return state.TriggerPressedAtStep == currentStep;

                return action.WasPerformedThisFrame();
            }
        }

        public IDisposable OnStarted(Action handler, CancellationToken cancellationToken = default)
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            EnsureValid();
            return _actionState!.Service.Subscribe(
                _action!,
                InputService.SubscriptionPhase.Started,
                _ => handler(),
                cancellationToken
            );
        }

        public IDisposable OnPerformed(Action handler, CancellationToken cancellationToken = default)
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            EnsureValid();
            return _actionState!.Service.Subscribe(
                _action!,
                InputService.SubscriptionPhase.Performed,
                _ => handler(),
                cancellationToken
            );
        }

        public IDisposable OnCanceled(Action handler, CancellationToken cancellationToken = default)
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            EnsureValid();
            return _actionState!.Service.Subscribe(
                _action!,
                InputService.SubscriptionPhase.Canceled,
                _ => handler(),
                cancellationToken
            );
        }

        public IDisposable OnStarted(
            Action<InputAction.CallbackContext> handler,
            CancellationToken cancellationToken = default
        )
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            EnsureValid();
            return _actionState!.Service.Subscribe(
                _action!,
                InputService.SubscriptionPhase.Started,
                handler,
                cancellationToken
            );
        }

        public IDisposable OnPerformed(
            Action<InputAction.CallbackContext> handler,
            CancellationToken cancellationToken = default
        )
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            EnsureValid();
            return _actionState!.Service.Subscribe(
                _action!,
                InputService.SubscriptionPhase.Performed,
                handler,
                cancellationToken
            );
        }

        public IDisposable OnCanceled(
            Action<InputAction.CallbackContext> handler,
            CancellationToken cancellationToken = default
        )
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            EnsureValid();
            return _actionState!.Service.Subscribe(
                _action!,
                InputService.SubscriptionPhase.Canceled,
                handler,
                cancellationToken
            );
        }

        public IDisposable BindBackRouter(
            BackInputRouter router,
            Action<Exception>? onError = null,
            CancellationToken cancellationToken = default
        )
        {
            if (router is null)
                throw new ArgumentNullException(nameof(router));

            EnsureValid();
            var service = _actionState!.Service;
            service.ThrowIfDisposed();

            if (cancellationToken.IsCancellationRequested)
                return NoOpDisposable.Instance;

            var cts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : new CancellationTokenSource();

            IDisposable? subscription = null;
            try
            {
                var token = cts.Token;
                subscription = OnPerformed(() => DispatchBack(router, onError, token), token);
                return new BackRouterBinding(service, subscription, cts, cancellationToken);
            }
            catch
            {
                try
                {
                    subscription?.Dispose();
                }
                finally
                {
                    cts.Dispose();
                }

                throw;
            }
        }

        public bool Equals(InputButton other)
        {
            return ReferenceEquals(_action, other._action) && ReferenceEquals(_actionState, other._actionState);
        }

        public override bool Equals(object? obj)
        {
            return obj is InputButton other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(_action, _actionState);
        }

        public static bool operator ==(InputButton left, InputButton right) => left.Equals(right);

        public static bool operator !=(InputButton left, InputButton right) => !left.Equals(right);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsTriggerRole(InputAdjustmentRole role) =>
            role == InputAdjustmentRole.LeftTrigger || role == InputAdjustmentRole.RightTrigger;

        private static async void DispatchBack(
            BackInputRouter router,
            Action<Exception>? onError,
            CancellationToken cancellationToken
        )
        {
            try
            {
                await router.DispatchAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // キャンセル時は静かに終了する
            }
            catch (Exception ex)
            {
                if (onError is not null)
                    onError(ex);
                else
                    UnityEngine.Debug.LogException(ex);
            }
        }

        private void EnsureValid()
        {
            if (_action is null || _actionState is null)
                throw new InvalidOperationException("未初期化の InputButton には購読できません。");
        }

        private sealed class BackRouterBinding : IDisposable
        {
            private readonly Action _onServiceDisposing;
            private InputService? _service;
            private IDisposable? _subscription;
            private CancellationTokenSource? _cts;
            private CancellationTokenRegistration _externalRegistration;
            private int _disposed;

            internal BackRouterBinding(
                InputService service,
                IDisposable subscription,
                CancellationTokenSource cts,
                CancellationToken externalToken
            )
            {
                _service = service;
                _subscription = subscription;
                _cts = cts;
                _onServiceDisposing = Dispose;

                service.Disposing += _onServiceDisposing;

                if (externalToken.CanBeCanceled)
                {
                    _externalRegistration = externalToken.Register(
                        static state => ((BackRouterBinding)state!).Dispose(),
                        this
                    );
                    if (Volatile.Read(ref _disposed) != 0)
                        _externalRegistration.Dispose();
                }

                if (service.IsDisposed || externalToken.IsCancellationRequested)
                    Dispose();
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;

                var service = Interlocked.Exchange(ref _service, null);
                var subscription = Interlocked.Exchange(ref _subscription, null);
                var cts = Interlocked.Exchange(ref _cts, null);

                try
                {
                    if (service is not null)
                        service.Disposing -= _onServiceDisposing;
                }
                finally
                {
                    try
                    {
                        _externalRegistration.Dispose();
                    }
                    finally
                    {
                        try
                        {
                            subscription?.Dispose();
                        }
                        finally
                        {
                            if (cts is not null)
                            {
                                try
                                {
                                    cts.Cancel();
                                }
                                finally
                                {
                                    cts.Dispose();
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
