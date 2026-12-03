#if REFINEDUGUI_SUPPORT_SIGNALROUTER
using UnityKits.SignalRouter.Adapter.Unity;

namespace UnityKits.RefinedUGUI.SignalRouter
{
    internal sealed class PressableControl : ControlBase
    {
        private readonly Pressable _target;
        private readonly string _label;

        internal PressableControl(string id, Pressable target, string label)
            : base(id)
        {
            _target = target;
            _label = label;
        }

        internal Pressable Target => _target;

        internal bool AcceptsInput => _target.IsInteractableInHierarchy.CurrentValue && !_target.IsInputBlockedInHierarchy.CurrentValue;

        public override ControlDescriptor Describe()
        {
            return new ControlDescriptor(Id, ControlKind.Button, ControlOperations.Invoke, AcceptsInput, label: _label);
        }

        public override bool TryInvoke(out string error)
        {
            if (!AcceptsInput)
            {
                error = "Control '" + Id + "' is not interactable.";
                return false;
            }

            _target.PerformClick();
            error = null;
            return true;
        }
    }
}
#endif
