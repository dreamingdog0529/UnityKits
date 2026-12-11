using System.Collections.Generic;

namespace UnityKits.Input
{
    public sealed record InputAdjustmentSnapshot
    {
        public StickSettings LookStick { get; init; } = StickSettings.LookDefault;

        public StickSettings MoveStick { get; init; } = StickSettings.MoveDefault;

        public PointerSettings MouseLook { get; init; } = PointerSettings.Default;

        public TriggerSettings LeftTrigger { get; init; } = TriggerSettings.Default;

        public TriggerSettings RightTrigger { get; init; } = TriggerSettings.Default;

        public float GlobalAdsMultiplier { get; init; } = AimContextSettings.DefaultSensitivityMultiplier;

        public bool UsePerContextAimMultipliers { get; init; }

        public IReadOnlyDictionary<string, AimContextSettings> AimContexts { get; init; } =
            new Dictionary<string, AimContextSettings>();

        public IReadOnlyDictionary<string, ButtonActivationMode> ButtonModes { get; init; } =
            new Dictionary<string, ButtonActivationMode>();

        public bool VibrationEnabled { get; init; } = true;

        public float VibrationScale { get; init; } = 1.0f;
    }
}
