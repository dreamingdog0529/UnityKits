using UnityEngine;

namespace UnityKits.Input
{
    public readonly record struct StickSettings
    {
        public const float MinDeadzoneGap = InputAdjustmentMath.MinDeadzoneGap;
        public const float DefaultLookInnerDeadzone = 0.08f;
        public const float DefaultMoveInnerDeadzone = 0.10f;
        public const float DefaultOuterDeadzone = 0.98f;
        public const float DefaultSensitivity = 1.0f;

        public const float CurveLinear = 1.0f;
        public const float CurveLight = 1.4f;
        public const float CurveClassic = 1.8f;
        public const float CurveMedium = 2.2f;
        public const float CurveSmooth = 2.6f;
        public const float CurveHeavy = 3.0f;
        public const float CurveExtreme = 3.5f;

        public static StickSettings LookDefault { get; } =
            new(
                innerDeadzone: DefaultLookInnerDeadzone,
                outerDeadzone: DefaultOuterDeadzone,
                deadzoneShape: DeadzoneShape.Radial,
                responseCurve: CurveClassic,
                sensitivityX: DefaultSensitivity,
                sensitivityY: DefaultSensitivity,
                invertX: false,
                invertY: false,
                outerBoost: OuterBoostSettings.None
            );

        public static StickSettings MoveDefault { get; } =
            new(
                innerDeadzone: DefaultMoveInnerDeadzone,
                outerDeadzone: DefaultOuterDeadzone,
                deadzoneShape: DeadzoneShape.Radial,
                responseCurve: CurveLinear,
                sensitivityX: DefaultSensitivity,
                sensitivityY: DefaultSensitivity,
                invertX: false,
                invertY: false,
                outerBoost: OuterBoostSettings.None
            );

        public StickSettings(
            float innerDeadzone = DefaultLookInnerDeadzone,
            float outerDeadzone = DefaultOuterDeadzone,
            DeadzoneShape deadzoneShape = DeadzoneShape.Radial,
            float responseCurve = CurveLinear,
            float sensitivityX = DefaultSensitivity,
            float sensitivityY = DefaultSensitivity,
            bool invertX = false,
            bool invertY = false,
            OuterBoostSettings outerBoost = default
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
            DeadzoneShape = deadzoneShape;
            ResponseCurve = InputAdjustmentMath.ValidateAndClamp(
                responseCurve,
                InputAdjustmentMath.MinResponseCurve,
                InputAdjustmentMath.MaxResponseCurve,
                nameof(responseCurve)
            );
            SensitivityX = InputAdjustmentMath.ValidateAndClamp(
                sensitivityX,
                InputAdjustmentMath.MinStickSensitivity,
                InputAdjustmentMath.MaxStickSensitivity,
                nameof(sensitivityX)
            );
            SensitivityY = InputAdjustmentMath.ValidateAndClamp(
                sensitivityY,
                InputAdjustmentMath.MinStickSensitivity,
                InputAdjustmentMath.MaxStickSensitivity,
                nameof(sensitivityY)
            );
            InvertX = invertX;
            InvertY = invertY;
            OuterBoost = outerBoost.Normalized();
        }

        public float InnerDeadzone { get; init; }

        public float OuterDeadzone { get; init; }

        public DeadzoneShape DeadzoneShape { get; init; }

        public float ResponseCurve { get; init; }

        public float SensitivityX { get; init; }

        public float SensitivityY { get; init; }

        public bool InvertX { get; init; }

        public bool InvertY { get; init; }

        public OuterBoostSettings OuterBoost { get; init; }

        public StickSettings Normalized() =>
            new(
                InnerDeadzone,
                OuterDeadzone,
                DeadzoneShape,
                ResponseCurve,
                SensitivityX,
                SensitivityY,
                InvertX,
                InvertY,
                OuterBoost
            );

        public Vector2 Apply(
            Vector2 rawInput,
            float aimMultiplier = 1.0f,
            float? responseCurveOverride = null,
            float outerBoostFactor = 0.0f
        )
        {
            var curve = responseCurveOverride ?? ResponseCurve;
            var (x, y) = InputAdjustmentMath.ApplyStick(
                rawInput.x,
                rawInput.y,
                InnerDeadzone,
                OuterDeadzone,
                DeadzoneShape,
                curve,
                SensitivityX,
                SensitivityY,
                InvertX,
                InvertY,
                aimMultiplier,
                outerBoostFactor,
                OuterBoost.ExtraSensitivityX,
                OuterBoost.ExtraSensitivityY
            );
            return new Vector2(x, y);
        }
    }
}
