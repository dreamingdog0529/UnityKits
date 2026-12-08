using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public readonly struct InputButton
    {
        private readonly InputAction? _action;
        private readonly MapState? _mapState;

        internal InputButton(InputAction action, MapState mapState)
        {
            _action = action;
            _mapState = mapState;
        }

        internal InputService? Service => _mapState?.Service;

        public bool IsValid => _action is not null;

        public string Name => _action?.name ?? string.Empty;

        public bool IsEnabled => _action is not null && _action.enabled;

        public bool IsPressed
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var action = _action;
                return action is not null && action.IsPressed();
            }
        }

        public bool WasPressedThisFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var action = _action;
                if (action is null)
                    return false;

                var mapState = _mapState!;
                return mapState.ActivatedAtStep != mapState.Service.CurrentUpdateStep && action.WasPressedThisFrame();
            }
        }

        public bool WasReleasedThisFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var action = _action;
                if (action is null)
                    return false;

                var mapState = _mapState!;
                return mapState.ActivatedAtStep != mapState.Service.CurrentUpdateStep && action.WasReleasedThisFrame();
            }
        }

        public bool WasPerformedThisFrame
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var action = _action;
                if (action is null)
                    return false;

                var mapState = _mapState!;
                return mapState.ActivatedAtStep != mapState.Service.CurrentUpdateStep && action.WasPerformedThisFrame();
            }
        }

        public IDisposable OnStarted(Action handler, CancellationToken cancellationToken = default)
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            EnsureValid();
            return _mapState!.Service.Subscribe(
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
            return _mapState!.Service.Subscribe(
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
            return _mapState!.Service.Subscribe(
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
            return _mapState!.Service.Subscribe(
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
            return _mapState!.Service.Subscribe(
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
            return _mapState!.Service.Subscribe(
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
            _mapState!.Service.ThrowIfDisposed();

            if (cancellationToken.IsCancellationRequested)
                return NoOpDisposable.Instance;

            var cts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : new CancellationTokenSource();

            try
            {
                var token = cts.Token;
                var subscription = OnPerformed(() => DispatchBack(router, onError, token), token);
                return new BackRouterBinding(subscription, cts);
            }
            catch
            {
                cts.Dispose();
                throw;
            }
        }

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
            if (_action is null || _mapState is null)
                throw new InvalidOperationException("未初期化の InputButton には購読できません。");
        }

        private sealed class BackRouterBinding : IDisposable
        {
            private IDisposable? _subscription;
            private CancellationTokenSource? _cts;

            internal BackRouterBinding(IDisposable subscription, CancellationTokenSource cts)
            {
                _subscription = subscription;
                _cts = cts;
            }

            public void Dispose()
            {
                var subscription = Interlocked.Exchange(ref _subscription, null);
                var cts = Interlocked.Exchange(ref _cts, null);

                subscription?.Dispose();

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
