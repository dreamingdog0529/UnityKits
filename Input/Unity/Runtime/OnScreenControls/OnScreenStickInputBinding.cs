using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.OnScreenControls
{
    public sealed class OnScreenStickInputBinding : IDisposable
    {
        public const string DefaultControlPath = "<Gamepad>/leftStick";

        private readonly string _layoutName;
        private readonly Action<Vector2> _onValueChanged;
        private bool _disposed;

        public OnScreenStickInputBinding(OnScreenStickElement stick, string controlPath = DefaultControlPath)
        {
            if (stick is null)
            {
                throw new ArgumentNullException(nameof(stick));
            }

            var acquired = OnScreenDevicePool.AcquireVector2Control(controlPath);
            Stick = stick;
            ControlPath = controlPath;
            _layoutName = acquired.LayoutName;
            Device = acquired.Device;
            Control = acquired.Control;
            _onValueChanged = SendValue;

            try
            {
                Stick.ValueChanged += _onValueChanged;

                if (Stick.Value != Vector2.zero)
                {
                    SendValue(Stick.Value);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public OnScreenStickElement Stick { get; }

        public string ControlPath { get; }

        public InputDevice Device { get; }

        public InputControl<Vector2> Control { get; }

        public bool IsDisposed => _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Stick.ValueChanged -= _onValueChanged;

            try
            {
                if (Device.added)
                {
                    InputSystem.QueueDeltaStateEvent(Control, Vector2.zero);
                }
            }
            finally
            {
                OnScreenDevicePool.Release(_layoutName, Device);
            }
        }

        private void SendValue(Vector2 value)
        {
            if (_disposed || !Device.added)
            {
                return;
            }

            InputSystem.QueueDeltaStateEvent(Control, value);
        }
    }
}
