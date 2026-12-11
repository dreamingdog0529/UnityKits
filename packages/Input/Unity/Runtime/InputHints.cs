using System;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed class InputHints
    {
        private readonly InputService _service;

        internal InputHints(InputService service, InputActionAsset asset, IInputHintFormatter? formatter)
        {
            _service = service;
            _ = asset;
            _ = formatter;
        }

        internal InputService Service => _service;

        public InputDeviceFamily? ForcedDeviceFamily { get; set; }

        public InputDeviceFamily EffectiveDeviceFamily => ForcedDeviceFamily ?? _service.Devices.ActiveDeviceFamily;

        public event Action? Changed
        {
            add { }
            remove { }
        }

        public InputHint GetHint(InputButton button) => InputHint.Unbound;

        public InputHint GetHint<T>(InputValue<T> value)
            where T : struct => InputHint.Unbound;

        public InputHint GetHint(InputAction action) => InputHint.Unbound;

        public InputHint GetHint(string mapName, string actionName) => InputHint.Unbound;

        public InputHint GetHintForSlot(InputAction action, int bindingIndex, InputDeviceFamily? deviceFamily = null) =>
            InputHint.Unbound;

        public InputHint GetHintForScheme(
            InputAction action,
            string controlScheme,
            InputDeviceFamily? deviceFamily = null
        ) => InputHint.Unbound;

        internal void DisposeInternal() { }
    }
}
