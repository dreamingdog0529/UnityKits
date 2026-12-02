namespace UnityKits.DebugContracts
{
    public abstract class ButtonControlBase : DebugControlBase
    {
        protected ButtonControlBase(string id)
            : base(id) { }

        protected override DebugControlKind Kind => DebugControlKind.Button;

        protected override DebugControlOperations Operations => DebugControlOperations.Invoke;

        public sealed override DebugControlResult TryInvoke()
        {
            if (!Interactable)
                return NotInteractableResult();

            return OnInvoke();
        }

        protected abstract DebugControlResult OnInvoke();
    }
}
