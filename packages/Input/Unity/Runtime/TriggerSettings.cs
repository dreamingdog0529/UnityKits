namespace UnityKits.Input
{
    public readonly record struct TriggerSettings
    {
        public const float DefaultInnerDeadzone = 0.05f;
        public const float DefaultOuterDeadzone = 1.0f;
        public const float DefaultResponseCurve = 1.0f;
        public const float DefaultSensitivity = 1.0f;
        public const float DefaultPressThreshold = 0.15f;

        public static TriggerSettings Default { get; } =
            new(
                innerDeadzone: DefaultInnerDeadzone,
                outerDeadzone: DefaultOuterDeadzone,
                responseCurve: DefaultResponseCurve,
                sensitivity: DefaultSensitivity,
                invert: false,
                pressThreshold: DefaultPressThreshold
            );

        public TriggerSettings(
            float innerDeadzone = DefaultInnerDeadzone,
            float outerDeadzone = DefaultOuterDeadzone,
            float responseCurve = DefaultResponseCurve,
            float sensitivity = DefaultSensitivity,
            bool invert = false,
            float pressThreshold = DefaultPressThreshold
        )
        {
            var (inner, outer) = InputAdjustmentMath.ValidateAndClampDeadzonePair(
                innerDeadzone,
                outerDeadzone,
                nameof(innerDeadzone),
                nameof(outerDeadzone)
            );
            InnerDeadzone = inner;
            OuterDeadzone = outer;
            ResponseCurve = InputAdjustmentMath.ValidateAndClamp(
                responseCurve,
                InputAdjustmentMath.MinResponseCurve,
                InputAdjustmentMath.MaxResponseCurve,
                nameof(responseCurve)
            );
            Sensitivity = InputAdjustmentMath.ValidateAndClamp(
                sensitivity,
                InputAdjustmentMath.MinTriggerSensitivity,
                InputAdjustmentMath.MaxTriggerSensitivity,
                nameof(sensitivity)
            );
            Invert = invert;
            PressThreshold = InputAdjustmentMath.ValidateAndClamp(
                pressThreshold,
                InputAdjustmentMath.MinPressThreshold,
                InputAdjustmentMath.MaxPressThreshold,
                nameof(pressThreshold)
            );
        }

        public float InnerDeadzone { get; init; }

        public float OuterDeadzone { get; init; }

        public float ResponseCurve { get; init; }

        public float Sensitivity { get; init; }

        public bool Invert { get; init; }

        public float PressThreshold { get; init; }

        public TriggerSettings Normalized() =>
            new(InnerDeadzone, OuterDeadzone, ResponseCurve, Sensitivity, Invert, PressThreshold);

        public float Apply(float rawValue) =>
            InputAdjustmentMath.ApplyTrigger(
                rawValue,
                InnerDeadzone,
                OuterDeadzone,
                ResponseCurve,
                Sensitivity,
                Invert
            );
    }
}
