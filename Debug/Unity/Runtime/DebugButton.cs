using System;

namespace UnityKits.Debug
{
    public sealed class DebugButton : DebugControl, IDebugInvokable
    {
        private readonly Action _onInvoke;

        public DebugButton(string id, Action onInvoke, string? label = null, Func<bool>? isInteractable = null)
            : base(id, DebugControlKind.Button, label, isInteractable)
        {
            _onInvoke = onInvoke ?? throw new ArgumentNullException(nameof(onInvoke));
        }

        public DebugControlResult Invoke()
        {
            if (!TryEvaluateInteractable(out var isInteractable, out var failure))
                return failure;
            if (!isInteractable)
                return CreateNotInteractableResult();

            try
            {
                _onInvoke();
                return DebugControlResult.Ok;
            }
            catch (Exception exception)
            {
                return DebugControlResult.Fail(DebugControlError.OperationFailed, exception.Message, exception);
            }
        }
    }
}
