namespace UnityKits.Input
{
    public readonly record struct OuterBoostSettings
    {
        public const float DefaultExtraSensitivity = 0.0f;
        public const float DefaultRampUpDelaySeconds = 0.0f;
        public const float DefaultRampUpDurationSeconds = 0.0f;

        public static OuterBoostSettings None { get; } = new(0f, 0f, 0f, 0f);

        public OuterBoostSettings(
            float extraSensitivityX = DefaultExtraSensitivity,
            float extraSensitivityY = DefaultExtraSensitivity,
            float rampUpDelaySeconds = DefaultRampUpDelaySeconds,
            float rampUpDurationSeconds = DefaultRampUpDurationSeconds
        )
        {
            ExtraSensitivityX = InputAdjustmentMath.ValidateAndClamp(
                extraSensitivityX,
                InputAdjustmentMath.MinOuterBoostSensitivity,
                InputAdjustmentMath.MaxOuterBoostSensitivity,
                nameof(extraSensitivityX)
            );
            ExtraSensitivityY = InputAdjustmentMath.ValidateAndClamp(
                extraSensitivityY,
                InputAdjustmentMath.MinOuterBoostSensitivity,
                InputAdjustmentMath.MaxOuterBoostSensitivity,
                nameof(extraSensitivityY)
            );
            RampUpDelaySeconds = InputAdjustmentMath.ValidateAndClamp(
                rampUpDelaySeconds,
                InputAdjustmentMath.MinOuterBoostTimeSeconds,
                InputAdjustmentMath.MaxOuterBoostTimeSeconds,
                nameof(rampUpDelaySeconds)
            );
            RampUpDurationSeconds = InputAdjustmentMath.ValidateAndClamp(
                rampUpDurationSeconds,
                InputAdjustmentMath.MinOuterBoostTimeSeconds,
                InputAdjustmentMath.MaxOuterBoostTimeSeconds,
                nameof(rampUpDurationSeconds)
            );
        }

        public float ExtraSensitivityX { get; init; }

        public float ExtraSensitivityY { get; init; }

        public float RampUpDelaySeconds { get; init; }

        public float RampUpDurationSeconds { get; init; }

        public bool IsEnabled => ExtraSensitivityX > 0f || ExtraSensitivityY > 0f;

        public OuterBoostSettings Normalized() =>
            new(ExtraSensitivityX, ExtraSensitivityY, RampUpDelaySeconds, RampUpDurationSeconds);
    }
}
