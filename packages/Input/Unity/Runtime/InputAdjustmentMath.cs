using System;
using System.Runtime.CompilerServices;

namespace UnityKits.Input
{
    internal static class InputAdjustmentMath
    {
        internal const float MinDeadzoneGap = 0.01f;
        internal const float MinInnerDeadzone = 0.0f;
        internal const float MaxInnerDeadzone = 0.95f;
        internal const float MaxOuterDeadzone = 1.0f;
        internal const float MinResponseCurve = 0.25f;
        internal const float MaxResponseCurve = 5.0f;
        internal const float MinStickSensitivity = 0.05f;
        internal const float MaxStickSensitivity = 20.0f;
        internal const float MinPointerSensitivity = 0.01f;
        internal const float MaxPointerSensitivity = 20.0f;
        internal const float MinTriggerSensitivity = 0.05f;
        internal const float MaxTriggerSensitivity = 10.0f;
        internal const float MinPressThreshold = 0.01f;
        internal const float MaxPressThreshold = 0.99f;
        internal const float MinAimMultiplier = 0.05f;
        internal const float MaxAimMultiplier = 5.0f;
        internal const float MinOuterBoostSensitivity = 0.0f;
        internal const float MaxOuterBoostSensitivity = 20.0f;
        internal const float MinOuterBoostTimeSeconds = 0.0f;
        internal const float MaxOuterBoostTimeSeconds = 2.0f;
        internal const float MinVibrationScale = 0.0f;
        internal const float MaxVibrationScale = 1.0f;
        private const float ZeroEpsilon = 1e-6f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float ValidateAndClamp(float value, float min, float max, string paramName)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(paramName, value, "NaN または Infinity は指定できません。");

            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }

        internal static (float Inner, float Outer) ValidateAndClampDeadzonePair(
            float inner,
            float outer,
            string innerParamName,
            string outerParamName
        )
        {
            var clampedInner = ValidateAndClamp(inner, MinInnerDeadzone, MaxInnerDeadzone, innerParamName);
            var minOuter = MathF.Min(MaxOuterDeadzone, clampedInner + MinDeadzoneGap);
            var clampedOuter = ValidateAndClamp(outer, minOuter, MaxOuterDeadzone, outerParamName);
            return (clampedInner, clampedOuter);
        }

        internal static (float X, float Y) ApplyStick(
            float rawX,
            float rawY,
            float innerDeadzone,
            float outerDeadzone,
            DeadzoneShape shape,
            float responseCurve,
            float sensitivityX,
            float sensitivityY,
            bool invertX,
            bool invertY,
            float aimMultiplier,
            float extraBoostFactor,
            float outerBoostExtraX,
            float outerBoostExtraY
        )
        {
            float nx;
            float ny;

            if (shape == DeadzoneShape.Radial)
            {
                var mag = MathF.Sqrt(rawX * rawX + rawY * rawY);
                if (mag <= innerDeadzone || mag <= ZeroEpsilon)
                    return (0f, 0f);

                var span = MathF.Max(MinDeadzoneGap, outerDeadzone - innerDeadzone);
                var normalized = MathF.Min(1f, (mag - innerDeadzone) / span);
                var curved = ApplyResponseCurve(normalized, responseCurve);
                var scale = curved / mag;
                nx = rawX * scale;
                ny = rawY * scale;
            }
            else
            {
                nx = ApplyAxisDeadzoneAndCurve(rawX, innerDeadzone, outerDeadzone, responseCurve);
                ny = ApplyAxisDeadzoneAndCurve(rawY, innerDeadzone, outerDeadzone, responseCurve);
            }

            if (invertX)
                nx = -nx;
            if (invertY)
                ny = -ny;

            var effectiveSensX = (sensitivityX + outerBoostExtraX * extraBoostFactor) * aimMultiplier;
            var effectiveSensY = (sensitivityY + outerBoostExtraY * extraBoostFactor) * aimMultiplier;

            return (nx * effectiveSensX, ny * effectiveSensY);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static (float X, float Y) ApplyPointer(
            float rawX,
            float rawY,
            float sensitivityX,
            float sensitivityY,
            bool invertX,
            bool invertY,
            float aimMultiplier
        )
        {
            var x = (invertX ? -rawX : rawX) * sensitivityX * aimMultiplier;
            var y = (invertY ? -rawY : rawY) * sensitivityY * aimMultiplier;
            return (x, y);
        }

        internal static float ApplyTrigger(
            float rawValue,
            float innerDeadzone,
            float outerDeadzone,
            float responseCurve,
            float sensitivity,
            bool invert
        )
        {
            var clamped = MathF.Max(0f, MathF.Min(1f, rawValue));
            if (invert)
                clamped = 1f - clamped;

            if (clamped <= innerDeadzone)
                return 0f;

            var span = MathF.Max(MinDeadzoneGap, outerDeadzone - innerDeadzone);
            var normalized = MathF.Min(1f, (clamped - innerDeadzone) / span);
            var curved = ApplyResponseCurve(normalized, responseCurve);
            return curved * sensitivity;
        }

        internal static bool IsAtOuterThreshold(float rawX, float rawY, float outerDeadzone, DeadzoneShape shape)
        {
            if (shape == DeadzoneShape.Radial)
            {
                var magSq = rawX * rawX + rawY * rawY;
                return magSq >= outerDeadzone * outerDeadzone;
            }

            return MathF.Abs(rawX) >= outerDeadzone || MathF.Abs(rawY) >= outerDeadzone;
        }

        internal static float ComputeOuterBoostFactor(
            float elapsedAtOuterSeconds,
            float rampUpDelaySeconds,
            float rampUpDurationSeconds
        )
        {
            if (elapsedAtOuterSeconds < rampUpDelaySeconds)
                return 0f;

            if (rampUpDurationSeconds <= ZeroEpsilon)
                return 1f;

            var t = (elapsedAtOuterSeconds - rampUpDelaySeconds) / rampUpDurationSeconds;
            return MathF.Max(0f, MathF.Min(1f, t));
        }

        private static float ApplyAxisDeadzoneAndCurve(
            float value,
            float innerDeadzone,
            float outerDeadzone,
            float responseCurve
        )
        {
            var abs = MathF.Abs(value);
            if (abs <= innerDeadzone)
                return 0f;

            var span = MathF.Max(MinDeadzoneGap, outerDeadzone - innerDeadzone);
            var normalized = MathF.Min(1f, (abs - innerDeadzone) / span);
            var curved = ApplyResponseCurve(normalized, responseCurve);
            return value < 0f ? -curved : curved;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ApplyResponseCurve(float normalized, float responseCurve)
        {
            if (MathF.Abs(responseCurve - 1f) <= ZeroEpsilon)
                return normalized;

            return MathF.Pow(normalized, responseCurve);
        }
    }
}
