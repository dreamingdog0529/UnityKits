namespace UnityKits.DebugContracts
{
    public abstract class DialogControlBase : DebugControlBase
    {
        protected DialogControlBase(string id)
            : base(id) { }

        protected override DebugControlKind Kind => DebugControlKind.Dialog;

        protected override DebugControlOperations Operations => DebugControlOperations.Close;

        public sealed override DebugControlResult TryClose()
        {
            if (!Interactable)
                return NotInteractableResult();

            return OnClose();
        }

        protected abstract DebugControlResult OnClose();
    }
}
