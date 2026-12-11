namespace UnityKits.Input
{
    public readonly record struct AimContextSettings
    {
        public const float DefaultSensitivityMultiplier = 1.0f;

        public static AimContextSettings Default { get; } = new(DefaultSensitivityMultiplier, null);

        public AimContextSettings(
            float sensitivityMultiplier = DefaultSensitivityMultiplier,
            float? stickResponseCurveOverride = null
        )
        {
            SensitivityMultiplier = InputAdjustmentMath.ValidateAndClamp(
                sensitivityMultiplier,
                InputAdjustmentMath.MinAimMultiplier,
                InputAdjustmentMath.MaxAimMultiplier,
                nameof(sensitivityMultiplier)
            );
            StickResponseCurveOverride = stickResponseCurveOverride.HasValue
                ? InputAdjustmentMath.ValidateAndClamp(
                    stickResponseCurveOverride.Value,
                    InputAdjustmentMath.MinResponseCurve,
                    InputAdjustmentMath.MaxResponseCurve,
                    nameof(stickResponseCurveOverride)
                )
                : null;
        }

        public float SensitivityMultiplier { get; init; }

        public float? StickResponseCurveOverride { get; init; }

        public AimContextSettings Normalized() => new(SensitivityMultiplier, StickResponseCurveOverride);
    }
}
