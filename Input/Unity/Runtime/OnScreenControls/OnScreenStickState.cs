using UnityEngine;

namespace UnityKits.Input.OnScreenControls
{
    public sealed class OnScreenStickState
    {
        public OnScreenStickState(OnScreenStickSettings? settings = null)
        {
            Settings = settings ?? new OnScreenStickSettings();
        }

        public OnScreenStickSettings Settings { get; }

        public Vector2 OutputValue { get; private set; }

        public Vector2 OriginLocal { get; private set; }

        public Vector2 HandleOffsetLocal { get; private set; }

        public bool IsPressed { get; private set; }

        public void SetOrigin(Vector2 originLocal)
        {
            if (!IsFinite(originLocal))
            {
                return;
            }

            OriginLocal = originLocal;
        }

        public void Begin(Vector2 pointerLocal, Rect bounds, Vector2 fixedOrigin)
        {
            var safeFixedOrigin = IsFinite(fixedOrigin) ? fixedOrigin : Vector2.zero;
            var safePointer = IsFinite(pointerLocal) ? pointerLocal : safeFixedOrigin;

            IsPressed = true;
            OriginLocal =
                Settings.Mode == OnScreenStickMode.Fixed
                    ? safeFixedOrigin
                    : ClampToBounds(safePointer, bounds, Settings.ClampOriginToBounds);

            Evaluate(safePointer, bounds);
        }

        public void Move(Vector2 pointerLocal, Rect bounds)
        {
            if (!IsPressed || !IsFinite(pointerLocal))
            {
                return;
            }

            Evaluate(pointerLocal, bounds);
        }

        public void End(Vector2 fixedOrigin)
        {
            IsPressed = false;
            OutputValue = Vector2.zero;
            HandleOffsetLocal = Vector2.zero;
            OriginLocal = IsFinite(fixedOrigin) ? fixedOrigin : Vector2.zero;
        }

        private void Evaluate(Vector2 pointerLocal, Rect bounds)
        {
            var range = Settings.MovementRange;
            var axis = Settings.Axis;
            var deltaUi = ApplyAxis(pointerLocal - OriginLocal, axis);

            if (Settings.Mode == OnScreenStickMode.Dynamic)
            {
                var sqrDistance = deltaUi.sqrMagnitude;
                if (sqrDistance > range * range)
                {
                    var distance = Mathf.Sqrt(sqrDistance);
                    var excess = deltaUi * ((distance - range) / distance);
                    OriginLocal = ClampToBounds(OriginLocal + excess, bounds, Settings.ClampOriginToBounds);
                    deltaUi = ApplyAxis(pointerLocal - OriginLocal, axis);
                }
            }

            // UI Toolkit は下方向が +Y、ゲーム入力は上方向が +Y のため Y 軸を反転する。
            var raw = new Vector2(deltaUi.x / range, -deltaUi.y / range);

            var rawSqrMagnitude = raw.sqrMagnitude;
            var deadZone = Settings.DeadZone;

            if (rawSqrMagnitude <= deadZone * deadZone || rawSqrMagnitude <= 0f)
            {
                OutputValue = Vector2.zero;
                HandleOffsetLocal = Vector2.zero;
                return;
            }

            var rawMagnitude = Mathf.Sqrt(rawSqrMagnitude);
            var direction = raw / rawMagnitude;
            var clampedMagnitude = Mathf.Min(rawMagnitude, 1f);
            var adjustedMagnitude = Settings.RemapDeadZone
                ? (clampedMagnitude - deadZone) / (1f - deadZone)
                : clampedMagnitude;

            var responseExponent = Settings.ResponseExponent;
            var curvedMagnitude =
                responseExponent == 1f ? adjustedMagnitude : Mathf.Pow(adjustedMagnitude, responseExponent);
            var finalMagnitude = Mathf.Clamp01(curvedMagnitude * Settings.Sensitivity);

            OutputValue = direction * finalMagnitude;
            HandleOffsetLocal = new Vector2(OutputValue.x * range, -OutputValue.y * range);
        }

        private static Vector2 ApplyAxis(Vector2 value, OnScreenStickAxis axis)
        {
            return axis switch
            {
                OnScreenStickAxis.Horizontal => new Vector2(value.x, 0f),
                OnScreenStickAxis.Vertical => new Vector2(0f, value.y),
                _ => value,
            };
        }

        private static Vector2 ClampToBounds(Vector2 point, Rect bounds, bool clampOriginToBounds)
        {
            if (
                !clampOriginToBounds
                || bounds.width <= 0f
                || bounds.height <= 0f
                || !IsFinite(bounds.position)
                || !IsFinite(bounds.size)
            )
            {
                return point;
            }

            return new Vector2(
                Mathf.Clamp(point.x, bounds.xMin, bounds.xMax),
                Mathf.Clamp(point.y, bounds.yMin, bounds.yMax)
            );
        }

        private static bool IsFinite(Vector2 value)
        {
            return !float.IsNaN(value.x)
                && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y)
                && !float.IsInfinity(value.y);
        }
    }
}
