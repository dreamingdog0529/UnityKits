using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Input.OnScreenControls.Tests
{
    public sealed class OnScreenStickStateTests
    {
        private static readonly Rect DefaultBounds = new(0f, 0f, 300f, 300f);
        private static readonly Vector2 DefaultFixedOrigin = new(150f, 150f);

        [Test]
        public void FixedMode_KeepsOriginAtFixedOriginAndOutputsOffset()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Fixed,
                MovementRange = 100f,
                DeadZone = 0f,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(new Vector2(200f, 150f), DefaultBounds, DefaultFixedOrigin);

            Assert.IsTrue(state.IsPressed);
            Assert.AreEqual(DefaultFixedOrigin, state.OriginLocal);
            Assert.AreEqual(0.5f, state.OutputValue.x, 1e-4f);
            Assert.AreEqual(0f, state.OutputValue.y, 1e-4f);
            Assert.AreEqual(50f, state.HandleOffsetLocal.x, 1e-4f);
            Assert.AreEqual(0f, state.HandleOffsetLocal.y, 1e-4f);

            state.End(DefaultFixedOrigin);

            Assert.IsFalse(state.IsPressed);
            Assert.AreEqual(Vector2.zero, state.OutputValue);
            Assert.AreEqual(Vector2.zero, state.HandleOffsetLocal);
            Assert.AreEqual(DefaultFixedOrigin, state.OriginLocal);
        }

        [Test]
        public void FloatingMode_MovesOriginToPressPointAndHoldsUntilRelease()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Floating,
                MovementRange = 50f,
                DeadZone = 0f,
            };
            var state = new OnScreenStickState(settings);

            var pressPoint = new Vector2(80f, 120f);
            state.Begin(pressPoint, DefaultBounds, DefaultFixedOrigin);

            Assert.IsTrue(state.IsPressed);
            Assert.AreEqual(pressPoint, state.OriginLocal);
            Assert.AreEqual(Vector2.zero, state.OutputValue);

            state.Move(new Vector2(180f, 120f), DefaultBounds);

            Assert.AreEqual(pressPoint, state.OriginLocal);
            Assert.AreEqual(1f, state.OutputValue.x, 1e-4f);
            Assert.AreEqual(0f, state.OutputValue.y, 1e-4f);
            Assert.AreEqual(50f, state.HandleOffsetLocal.x, 1e-4f);
            Assert.AreEqual(0f, state.HandleOffsetLocal.y, 1e-4f);

            state.End(DefaultFixedOrigin);
            Assert.AreEqual(DefaultFixedOrigin, state.OriginLocal);
        }

        [Test]
        public void DynamicMode_FollowsExcessDragAndMaintainsUnitMagnitude()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Dynamic,
                MovementRange = 50f,
                DeadZone = 0f,
                ClampOriginToBounds = true,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(new Vector2(100f, 100f), DefaultBounds, DefaultFixedOrigin);
            state.Move(new Vector2(200f, 100f), DefaultBounds);

            Assert.AreEqual(150f, state.OriginLocal.x, 1e-4f);
            Assert.AreEqual(100f, state.OriginLocal.y, 1e-4f);
            Assert.AreEqual(1f, state.OutputValue.magnitude, 1e-4f);
            Assert.AreEqual(1f, state.OutputValue.x, 1e-4f);
            Assert.AreEqual(50f, state.HandleOffsetLocal.x, 1e-4f);
        }

        [Test]
        public void ClampOriginToBounds_KeepsOriginInsideBoundsWhenEnabled()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Dynamic,
                MovementRange = 50f,
                DeadZone = 0f,
                ClampOriginToBounds = true,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(new Vector2(280f, 280f), DefaultBounds, DefaultFixedOrigin);
            state.Move(new Vector2(450f, 450f), DefaultBounds);

            Assert.LessOrEqual(state.OriginLocal.x, DefaultBounds.xMax);
            Assert.LessOrEqual(state.OriginLocal.y, DefaultBounds.yMax);
            Assert.GreaterOrEqual(state.OriginLocal.x, DefaultBounds.xMin);
            Assert.GreaterOrEqual(state.OriginLocal.y, DefaultBounds.yMin);
            Assert.LessOrEqual(state.OutputValue.magnitude, 1f + 1e-4f);
        }

        [Test]
        public void ClampOriginToBounds_AllowsOriginOutsideBoundsWhenDisabled()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Dynamic,
                MovementRange = 50f,
                DeadZone = 0f,
                ClampOriginToBounds = false,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(new Vector2(280f, 150f), DefaultBounds, DefaultFixedOrigin);
            state.Move(new Vector2(400f, 150f), DefaultBounds);

            Assert.AreEqual(350f, state.OriginLocal.x, 1e-4f);
            Assert.AreEqual(150f, state.OriginLocal.y, 1e-4f);
        }

        [Test]
        public void YAxisFlip_MapsUiUpToPositiveGameYAndHandleOffsetUp()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Fixed,
                MovementRange = 100f,
                DeadZone = 0f,
            };
            var state = new OnScreenStickState(settings);

            // UI 座標で上方向（Y 減少）にドラッグ
            state.Begin(DefaultFixedOrigin, DefaultBounds, DefaultFixedOrigin);
            state.Move(new Vector2(150f, 100f), DefaultBounds);

            Assert.AreEqual(0f, state.OutputValue.x, 1e-4f);
            Assert.AreEqual(0.5f, state.OutputValue.y, 1e-4f);
            Assert.AreEqual(0f, state.HandleOffsetLocal.x, 1e-4f);
            Assert.AreEqual(-50f, state.HandleOffsetLocal.y, 1e-4f);
        }

        [Test]
        public void DeadZone_WithRemap_MapsContinuouslyFromZeroToOne()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Fixed,
                MovementRange = 100f,
                DeadZone = 0.2f,
                RemapDeadZone = true,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(DefaultFixedOrigin, DefaultBounds, DefaultFixedOrigin);

            // デッドゾーン未満 -> 0
            state.Move(new Vector2(165f, 150f), DefaultBounds);
            Assert.AreEqual(Vector2.zero, state.OutputValue);
            Assert.AreEqual(Vector2.zero, state.HandleOffsetLocal);

            // raw = 0.6 -> (0.6 - 0.2) / (1.0 - 0.2) = 0.5
            state.Move(new Vector2(210f, 150f), DefaultBounds);
            Assert.AreEqual(0.5f, state.OutputValue.x, 1e-4f);

            // raw = 1.0 -> 1.0
            state.Move(new Vector2(250f, 150f), DefaultBounds);
            Assert.AreEqual(1f, state.OutputValue.x, 1e-4f);
        }

        [Test]
        public void DeadZone_WithoutRemap_UsesSimpleCutoff()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Fixed,
                MovementRange = 100f,
                DeadZone = 0.2f,
                RemapDeadZone = false,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(DefaultFixedOrigin, DefaultBounds, DefaultFixedOrigin);

            state.Move(new Vector2(169f, 150f), DefaultBounds);
            Assert.AreEqual(Vector2.zero, state.OutputValue);

            state.Move(new Vector2(210f, 150f), DefaultBounds);
            Assert.AreEqual(0.6f, state.OutputValue.x, 1e-4f);
        }

        [Test]
        public void AxisRestriction_LimitsHorizontalAndVerticalOutput()
        {
            var horizontalSettings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Fixed,
                Axis = OnScreenStickAxis.Horizontal,
                MovementRange = 100f,
                DeadZone = 0f,
            };
            var horizontal = new OnScreenStickState(horizontalSettings);
            horizontal.Begin(DefaultFixedOrigin, DefaultBounds, DefaultFixedOrigin);
            horizontal.Move(new Vector2(200f, 80f), DefaultBounds);

            Assert.AreEqual(0.5f, horizontal.OutputValue.x, 1e-4f);
            Assert.AreEqual(0f, horizontal.OutputValue.y, 1e-4f);
            Assert.AreEqual(0f, horizontal.HandleOffsetLocal.y, 1e-4f);

            var verticalSettings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Fixed,
                Axis = OnScreenStickAxis.Vertical,
                MovementRange = 100f,
                DeadZone = 0f,
            };
            var vertical = new OnScreenStickState(verticalSettings);
            vertical.Begin(DefaultFixedOrigin, DefaultBounds, DefaultFixedOrigin);
            vertical.Move(new Vector2(220f, 100f), DefaultBounds);

            Assert.AreEqual(0f, vertical.OutputValue.x, 1e-4f);
            Assert.AreEqual(0.5f, vertical.OutputValue.y, 1e-4f);
            Assert.AreEqual(0f, vertical.HandleOffsetLocal.x, 1e-4f);
        }

        [Test]
        public void SensitivityAndResponseExponent_ApplyCurveAndClampToUnitLength()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Fixed,
                MovementRange = 100f,
                DeadZone = 0f,
                ResponseExponent = 2f,
                Sensitivity = 2f,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(DefaultFixedOrigin, DefaultBounds, DefaultFixedOrigin);

            // raw = 0.5 -> pow(0.5, 2) = 0.25 -> * 2 = 0.5
            state.Move(new Vector2(200f, 150f), DefaultBounds);
            Assert.AreEqual(0.5f, state.OutputValue.x, 1e-4f);

            // raw = 0.8 -> pow(0.8, 2) = 0.64 -> * 2 = 1.28 -> clamped to 1.0
            state.Move(new Vector2(230f, 150f), DefaultBounds);
            Assert.AreEqual(1f, state.OutputValue.x, 1e-4f);
            Assert.LessOrEqual(state.OutputValue.magnitude, 1f + 1e-4f);
        }

        [Test]
        public void MoveWhenNotPressed_DoesNothing()
        {
            var state = new OnScreenStickState();
            state.SetOrigin(DefaultFixedOrigin);

            state.Move(new Vector2(200f, 150f), DefaultBounds);

            Assert.IsFalse(state.IsPressed);
            Assert.AreEqual(Vector2.zero, state.OutputValue);
            Assert.AreEqual(Vector2.zero, state.HandleOffsetLocal);
        }

        [Test]
        public void DynamicMode_WithHorizontalAxis_DoesNotDriftOriginVertically()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Dynamic,
                Axis = OnScreenStickAxis.Horizontal,
                MovementRange = 50f,
                DeadZone = 0f,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(DefaultFixedOrigin, DefaultBounds, DefaultFixedOrigin);
            state.Move(new Vector2(220f, 30f), DefaultBounds);

            Assert.AreEqual(170f, state.OriginLocal.x, 1e-4f);
            Assert.AreEqual(DefaultFixedOrigin.y, state.OriginLocal.y, 1e-4f);
            Assert.AreEqual(1f, state.OutputValue.x, 1e-4f);
            Assert.AreEqual(0f, state.OutputValue.y, 1e-4f);
        }

        [Test]
        public void NonFiniteInputs_AreIgnoredSafely()
        {
            var settings = new OnScreenStickSettings
            {
                Mode = OnScreenStickMode.Fixed,
                MovementRange = 50f,
                DeadZone = 0f,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(new Vector2(float.NaN, 150f), DefaultBounds, DefaultFixedOrigin);
            Assert.IsTrue(state.IsPressed);
            Assert.AreEqual(Vector2.zero, state.OutputValue);

            state.Begin(DefaultFixedOrigin, DefaultBounds, DefaultFixedOrigin);
            state.Move(new Vector2(float.PositiveInfinity, 150f), DefaultBounds);
            Assert.AreEqual(Vector2.zero, state.OutputValue);
        }

        [TestCase(OnScreenStickMode.Fixed)]
        [TestCase(OnScreenStickMode.Floating)]
        [TestCase(OnScreenStickMode.Dynamic)]
        public void ExtremeFiniteCoordinates_NeverProduceNaNOrInfinity(OnScreenStickMode mode)
        {
            var settings = new OnScreenStickSettings
            {
                Mode = mode,
                MovementRange = 50f,
                DeadZone = 0.1f,
                ClampOriginToBounds = true,
            };
            var state = new OnScreenStickState(settings);

            state.Begin(DefaultFixedOrigin, DefaultBounds, DefaultFixedOrigin);
            state.Move(new Vector2(1e20f, 1e20f), DefaultBounds);

            Assert.IsFalse(float.IsNaN(state.OutputValue.x));
            Assert.IsFalse(float.IsNaN(state.OutputValue.y));
            Assert.IsFalse(float.IsInfinity(state.OutputValue.x));
            Assert.IsFalse(float.IsInfinity(state.OutputValue.y));
            Assert.IsFalse(float.IsNaN(state.HandleOffsetLocal.x));
            Assert.IsFalse(float.IsNaN(state.HandleOffsetLocal.y));
            Assert.IsFalse(float.IsNaN(state.OriginLocal.x));
            Assert.IsFalse(float.IsNaN(state.OriginLocal.y));
            Assert.AreEqual(1f, state.OutputValue.magnitude, 1e-4f);
            Assert.Greater(state.OutputValue.x, 0f);
            Assert.Less(state.OutputValue.y, 0f);

            // MovementRange = 1f の場合は raw.sqrMagnitude も +Infinity にオーバーフローするが NaN にならないこと
            settings.MovementRange = OnScreenStickSettings.MinMovementRange;
            state.Move(new Vector2(1e20f, -1e20f), DefaultBounds);

            Assert.IsFalse(float.IsNaN(state.OutputValue.x));
            Assert.IsFalse(float.IsNaN(state.OutputValue.y));
            Assert.IsFalse(float.IsInfinity(state.OutputValue.x));
            Assert.IsFalse(float.IsInfinity(state.OutputValue.y));
            Assert.AreEqual(1f, state.OutputValue.magnitude, 1e-4f);
            Assert.Greater(state.OutputValue.x, 0f);
            Assert.Greater(state.OutputValue.y, 0f);
        }
    }
}
