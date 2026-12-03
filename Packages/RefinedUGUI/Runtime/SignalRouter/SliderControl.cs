#if REFINEDUGUI_SUPPORT_SIGNALROUTER
using System;
using UnityKits.SignalRouter.Adapter.Unity;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.RefinedUGUI.SignalRouter
{
    internal sealed class SliderControl : ControlBase
    {
        private readonly RefinedSlider _target;
        private readonly string _label;

        internal SliderControl(string id, RefinedSlider target, string label)
            : base(id)
        {
            _target = target;
            _label = label;
        }

        internal RefinedSlider Target => _target;

        public override ControlDescriptor Describe()
        {
            var interactable = _target.IsInteractableInHierarchy.CurrentValue && !_target.IsInputBlockedInHierarchy.CurrentValue;
            return new ControlDescriptor(Id, ControlKind.Slider, ControlOperations.SetValue, interactable, FieldValue.Of((double)_target.Value.CurrentValue), _label, CreateSpec());
        }

        public override bool TrySetValue(FieldValue value, out string error)
        {
            if (!CreateSpec().TryNormalize(value, out var normalized, out error))
            {
                return false;
            }

            var requested = (float)normalized.AsFloat;
            _target.SetValue(requested);
            if (_target.Value.CurrentValue != requested)
            {
                error = "Control '" + Id + "' did not take the value.";
                return false;
            }

            error = null;
            return true;
        }

        private SliderSpec CreateSpec()
        {
            var min = Math.Min(_target.MinValue, _target.MaxValue);
            var max = Math.Max(_target.MinValue, _target.MaxValue);
            return new SliderSpec(min, max, _target.WholeNumbers ? 1.0 : null);
        }
    }
}
#endif
