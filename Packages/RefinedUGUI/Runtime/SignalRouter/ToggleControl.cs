#if REFINEDUGUI_SUPPORT_SIGNALROUTER
using UnityKits.SignalRouter.Adapter.Unity;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.RefinedUGUI.SignalRouter
{
    internal sealed class ToggleControl : ControlBase
    {
        private readonly RefinedToggle _target;
        private readonly string _label;

        internal ToggleControl(string id, RefinedToggle target, string label)
            : base(id)
        {
            _target = target;
            _label = label;
        }

        internal RefinedToggle Target => _target;

        public override ControlDescriptor Describe()
        {
            var interactable = _target.IsInteractableInHierarchy.CurrentValue && !_target.IsInputBlockedInHierarchy.CurrentValue;
            return new ControlDescriptor(Id, ControlKind.Toggle, ControlOperations.SetValue, interactable, FieldValue.Of(_target.IsOn.CurrentValue), _label);
        }

        public override bool TrySetValue(FieldValue value, out string error)
        {
            if (value.Kind != FieldValueKind.Boolean)
            {
                error = "Control '" + Id + "' requires a boolean value.";
                return false;
            }

            var requested = value.AsBoolean;
            _target.SetIsOn(requested);
            if (_target.IsOn.CurrentValue != requested)
            {
                error = "Control '" + Id + "' did not take the value: the selection group refused the change.";
                return false;
            }

            error = null;
            return true;
        }
    }
}
#endif
