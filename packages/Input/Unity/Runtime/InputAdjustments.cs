using System;
using Microsoft.Extensions.Logging;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed class InputAdjustments
    {
        private readonly InputService _service;

        internal InputAdjustments(
            InputService service,
            InputActionAsset asset,
            IInputAdjustmentStore? store,
            ILogger<InputService> logger
        )
        {
            _service = service;
            _ = asset;
            _ = store;
            _ = logger;
        }

        internal InputService Service => _service;

        public StickSettings LookStick { get; set; } = StickSettings.LookDefault;

        public StickSettings MoveStick { get; set; } = StickSettings.MoveDefault;

        public PointerSettings MouseLook { get; set; } = PointerSettings.Default;

        public TriggerSettings LeftTrigger { get; set; } = TriggerSettings.Default;

        public TriggerSettings RightTrigger { get; set; } = TriggerSettings.Default;

        public float GlobalAdsMultiplier { get; set; } = AimContextSettings.DefaultSensitivityMultiplier;

        public bool UsePerContextAimMultipliers { get; set; }

        public string? ActiveAimContext => null;

        public bool VibrationEnabled { get; set; } = true;

        public float VibrationScale { get; set; } = 1.0f;

        public bool HasUnsavedChanges => false;

        public event Action? Changed
        {
            add { }
            remove { }
        }

        public void Load() { }

        public void Save() { }

        public void ResetDefaults(bool clearStore = false) { }

        public InputAdjustmentSnapshot ExportSnapshot() => new();

        public void ApplySnapshot(InputAdjustmentSnapshot snapshot) { }

        internal void OnBeforeUpdateStep(ActionState state, uint currentStep, double currentTime) { }

        internal void ResetAllToggles() { }

        internal void DisposeInternal() { }
    }
}
