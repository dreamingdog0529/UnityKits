using UnityEngine;

namespace UnityKits.Input
{
    public readonly record struct PointerSettings
    {
        public const float DefaultSensitivity = 1.0f;

        public static PointerSettings Default { get; } = new(DefaultSensitivity, DefaultSensitivity, false, false);

        public PointerSettings(
            float sensitivityX = DefaultSensitivity,
            float sensitivityY = DefaultSensitivity,
            bool invertX = false,
            bool invertY = false
        )
        {
            SensitivityX = InputAdjustmentMath.ValidateAndClamp(
                sensitivityX,
                InputAdjustmentMath.MinPointerSensitivity,
                InputAdjustmentMath.MaxPointerSensitivity,
                nameof(sensitivityX)
            );
            SensitivityY = InputAdjustmentMath.ValidateAndClamp(
                sensitivityY,
                InputAdjustmentMath.MinPointerSensitivity,
                InputAdjustmentMath.MaxPointerSensitivity,
                nameof(sensitivityY)
            );
            InvertX = invertX;
            InvertY = invertY;
        }

        public float SensitivityX { get; init; }

        public float SensitivityY { get; init; }

        public bool InvertX { get; init; }

        public bool InvertY { get; init; }

        public PointerSettings Normalized() => new(SensitivityX, SensitivityY, InvertX, InvertY);

        public Vector2 Apply(Vector2 rawInput, float aimMultiplier = 1.0f)
        {
            var (x, y) = InputAdjustmentMath.ApplyPointer(
                rawInput.x,
                rawInput.y,
                SensitivityX,
                SensitivityY,
                InvertX,
                InvertY,
                aimMultiplier
            );
            return new Vector2(x, y);
        }
    }
}
