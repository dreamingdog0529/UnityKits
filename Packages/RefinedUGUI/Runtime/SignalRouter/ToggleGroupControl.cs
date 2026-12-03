#if REFINEDUGUI_SUPPORT_SIGNALROUTER
using System;
using System.Collections.Generic;
using UnityKits.SignalRouter.Adapter.Unity;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.RefinedUGUI.SignalRouter
{
    internal sealed class ToggleGroupControl : ControlBase
    {
        private readonly RefinedToggleGroup _target;
        private readonly string _label;
        private readonly Func<RefinedToggle, string> _idOf;

        internal ToggleGroupControl(string id, RefinedToggleGroup target, string label, Func<RefinedToggle, string> idOf)
            : base(id)
        {
            _target = target;
            _label = label;
            _idOf = idOf;
        }

        internal RefinedToggleGroup Target => _target;

        public override ControlDescriptor Describe()
        {
            var options = new List<string>();
            foreach (var member in _target.Members)
            {
                var memberId = _idOf(member);
                if (memberId != null)
                {
                    options.Add(memberId);
                }
            }

            FieldValue? value = null;
            var selected = _target.SelectedToggle.CurrentValue;
            if (selected != null)
            {
                var selectedId = _idOf(selected);
                if (selectedId != null)
                {
                    value = FieldValue.Of(selectedId);
                }
            }

            return new ControlDescriptor(Id, ControlKind.Select, ControlOperations.SetValue, interactable: true, value, _label, new SelectSpec(options));
        }

        public override bool TrySetValue(FieldValue value, out string error)
        {
            if (value.Kind != FieldValueKind.String)
            {
                error = "Control '" + Id + "' requires a string option id.";
                return false;
            }

            var memberId = value.AsString;
            foreach (var member in _target.Members)
            {
                if (string.Equals(_idOf(member), memberId, StringComparison.Ordinal))
                {
                    _target.Select(member);
                    error = null;
                    return true;
                }
            }

            error = "Control '" + Id + "' has no member with id '" + memberId + "'.";
            return false;
        }
    }
}
#endif
