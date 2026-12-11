using System;
using System.Runtime.CompilerServices;
using System.Threading;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public readonly struct InputValue<T> : IEquatable<InputValue<T>>
        where T : struct
    {
        private readonly InputAction? _action;
        private readonly ActionState? _actionState;

        internal InputValue(InputAction action, ActionState actionState)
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T ReadRaw()
        {
            var action = _action;
            return action is not null ? action.ReadValue<T>() : default;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T Read()
        {
            var action = _action;
            return action is not null ? action.ReadValue<T>() : default;
        }

        public IDisposable OnStarted(Action<T> handler, CancellationToken cancellationToken = default)
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            EnsureValid();
            return _actionState!.Service.Subscribe(
                _action!,
                InputService.SubscriptionPhase.Started,
                ctx => handler(ctx.ReadValue<T>()),
                cancellationToken
            );
        }

        public IDisposable OnPerformed(Action<T> handler, CancellationToken cancellationToken = default)
        {
            if (handler is null)
                throw new ArgumentNullException(nameof(handler));

            EnsureValid();
            return _actionState!.Service.Subscribe(
                _action!,
                InputService.SubscriptionPhase.Performed,
                ctx => handler(ctx.ReadValue<T>()),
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

        public bool Equals(InputValue<T> other)
        {
            return ReferenceEquals(_action, other._action) && ReferenceEquals(_actionState, other._actionState);
        }

        public override bool Equals(object? obj)
        {
            return obj is InputValue<T> other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(_action, _actionState);
        }

        public static bool operator ==(InputValue<T> left, InputValue<T> right) => left.Equals(right);

        public static bool operator !=(InputValue<T> left, InputValue<T> right) => !left.Equals(right);

        private void EnsureValid()
        {
            if (_action is null || _actionState is null)
                throw new InvalidOperationException("未初期化の InputValue には購読できません。");
        }
    }
}
