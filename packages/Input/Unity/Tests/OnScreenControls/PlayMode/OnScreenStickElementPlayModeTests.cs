using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace UnityKits.Input.OnScreenControls.Tests
{
    public sealed class OnScreenStickElementPlayModeTests
    {
        private GameObject? _hostObject;
        private PanelSettings? _panelSettings;
        private UIDocument? _uiDocument;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _hostObject = new GameObject("OnScreenStickPlayModeHost");
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _uiDocument = _hostObject.AddComponent<UIDocument>();
            _uiDocument.panelSettings = _panelSettings;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_hostObject != null)
            {
                UnityEngine.Object.Destroy(_hostObject);
                _hostObject = null;
            }

            if (_panelSettings != null)
            {
                UnityEngine.Object.Destroy(_panelSettings);
                _panelSettings = null;
            }

            _uiDocument = null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator PointerFlow_UpdatesValueEventsAndVisualTransforms()
        {
            var stick = CreateStick(OnScreenStickMode.Floating, movementRange: 50f, deadZone: 0f);
            yield return null;

            var valueEvents = new List<Vector2>();
            var pressedEvents = new List<bool>();
            stick.ValueChanged += valueEvents.Add;
            stick.PressedChanged += pressedEvents.Add;

            SendPointerDown(stick, pointerId: 1, position: new Vector2(100f, 150f));

            Assert.IsTrue(stick.IsPressed);
            Assert.IsTrue(stick.ClassListContains(OnScreenStickElement.PressedUssClassName));
            Assert.AreEqual(Vector2.zero, stick.Value);
            CollectionAssert.AreEqual(new[] { true }, pressedEvents);

            // 背景は固定原点 (150, 150) から押下位置 (100, 150) へ (-50, 0) 移動
            var bgTranslate = stick.BackgroundElement.style.translate.value;
            Assert.AreEqual(-50f, bgTranslate.x.value, 1e-2f);
            Assert.AreEqual(0f, bgTranslate.y.value, 1e-2f);

            // 上方向へ 25px（UI 座標では Y が減少）ドラッグ -> Value.y = +0.5
            SendPointerMove(stick, pointerId: 1, position: new Vector2(100f, 125f));

            Assert.AreEqual(0f, stick.Value.x, 1e-3f);
            Assert.AreEqual(0.5f, stick.Value.y, 1e-3f);
            Assert.AreEqual(1, valueEvents.Count);

            var handleTranslate = stick.HandleElement.style.translate.value;
            Assert.AreEqual(0f, handleTranslate.x.value, 1e-2f);
            Assert.AreEqual(-25f, handleTranslate.y.value, 1e-2f);

            SendPointerUp(stick, pointerId: 1, position: new Vector2(100f, 125f));

            Assert.IsFalse(stick.IsPressed);
            Assert.IsFalse(stick.ClassListContains(OnScreenStickElement.PressedUssClassName));
            Assert.AreEqual(Vector2.zero, stick.Value);
            CollectionAssert.AreEqual(new[] { true, false }, pressedEvents);
            Assert.AreEqual(Vector2.zero, valueEvents[^1]);

            Assert.AreEqual(0f, stick.BackgroundElement.style.translate.value.x.value, 1e-2f);
            Assert.AreEqual(0f, stick.HandleElement.style.translate.value.y.value, 1e-2f);
        }

        [UnityTest]
        public IEnumerator MultiTouch_IgnoresSecondaryPointerUntilPrimaryReleases()
        {
            var stick = CreateStick(OnScreenStickMode.Floating, movementRange: 50f, deadZone: 0f);
            yield return null;

            SendPointerDown(stick, pointerId: 1, position: new Vector2(120f, 150f));
            SendPointerMove(stick, pointerId: 1, position: new Vector2(170f, 150f));
            Assert.AreEqual(1f, stick.Value.x, 1e-3f);

            // 別ポインタの Down / Move / Up はすべて無視される
            SendPointerDown(stick, pointerId: 2, position: new Vector2(50f, 50f));
            SendPointerMove(stick, pointerId: 2, position: new Vector2(10f, 50f));
            SendPointerUp(stick, pointerId: 2, position: new Vector2(10f, 50f));

            Assert.IsTrue(stick.IsPressed);
            Assert.AreEqual(1f, stick.Value.x, 1e-3f);

            // 主ポインタの Up でのみ解除される
            SendPointerUp(stick, pointerId: 1, position: new Vector2(170f, 150f));
            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
        }

        [UnityTest]
        public IEnumerator Interruption_PointerCancel_ResetsStick()
        {
            var stick = CreateStick(OnScreenStickMode.Fixed, movementRange: 50f, deadZone: 0f);
            yield return null;

            SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
            SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
            Assert.AreEqual(1f, stick.Value.x, 1e-3f);

            SendPointerCancel(stick, pointerId: 1, position: new Vector2(200f, 150f));

            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
        }

        [UnityTest]
        public IEnumerator Interruption_PointerCaptureOut_ResetsStick()
        {
            var stick = CreateStick(OnScreenStickMode.Fixed, movementRange: 50f, deadZone: 0f);
            yield return null;

            SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
            SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
            Assert.IsTrue(stick.IsPressed);

            using (var evt = PointerCaptureOutEvent.GetPooled(stick, null, 1))
            {
                stick.SendEvent(evt);
            }

            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
        }

        [UnityTest]
        public IEnumerator Interruption_SetEnabledFalse_ResetsStick()
        {
            var stick = CreateStick(OnScreenStickMode.Fixed, movementRange: 50f, deadZone: 0f);
            yield return null;

            SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
            SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
            Assert.IsTrue(stick.IsPressed);

            stick.SetEnabled(false);

            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
        }

        [UnityTest]
        public IEnumerator Interruption_RemoveFromHierarchy_ResetsStick()
        {
            var stick = CreateStick(OnScreenStickMode.Fixed, movementRange: 50f, deadZone: 0f);
            yield return null;

            SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
            SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
            Assert.IsTrue(stick.IsPressed);

            stick.RemoveFromHierarchy();

            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
        }

        [UnityTest]
        public IEnumerator Interruption_ResetStick_ResetsStickAndNotifies()
        {
            var stick = CreateStick(OnScreenStickMode.Fixed, movementRange: 50f, deadZone: 0f);
            yield return null;

            SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
            SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));

            var notifiedZero = false;
            var notifiedReleased = false;
            stick.ValueChanged += v => notifiedZero = v == Vector2.zero;
            stick.PressedChanged += p => notifiedReleased = !p;

            stick.ResetStick();

            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
            Assert.IsTrue(notifiedZero);
            Assert.IsTrue(notifiedReleased);
        }

        [UnityTest]
        public IEnumerator ShowOnlyWhenPressed_TogglesHiddenClass()
        {
            var stick = CreateStick(OnScreenStickMode.Floating, movementRange: 50f, deadZone: 0f);
            stick.ShowOnlyWhenPressed = true;
            yield return null;

            Assert.IsTrue(stick.ClassListContains(OnScreenStickElement.HiddenUssClassName));

            SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
            Assert.IsFalse(stick.ClassListContains(OnScreenStickElement.HiddenUssClassName));

            SendPointerUp(stick, pointerId: 1, position: new Vector2(150f, 150f));
            Assert.IsTrue(stick.ClassListContains(OnScreenStickElement.HiddenUssClassName));
        }

        [UnityTest]
        public IEnumerator Interruption_DisplayNone_ResetsStick()
        {
            var stick = CreateStick(OnScreenStickMode.Fixed, movementRange: 50f, deadZone: 0f);
            yield return null;

            SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
            SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
            Assert.IsTrue(stick.IsPressed);

            stick.style.display = DisplayStyle.None;
            // UI Toolkit の解決スタイル更新と 16ms 監視の実行を待つ
            var deadline = Time.realtimeSinceStartup + 1f;
            while (stick.IsPressed && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
        }

        [UnityTest]
        public IEnumerator PressedChanged_WhenHandlerThrowsOnRelease_StillNotifiesValueChangedZero()
        {
            var stick = CreateStick(OnScreenStickMode.Fixed, movementRange: 50f, deadZone: 0f);
            yield return null;

            SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
            SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
            Assert.AreEqual(1f, stick.Value.x, 1e-3f);

            var valueEvents = new List<Vector2>();
            stick.ValueChanged += valueEvents.Add;
            stick.PressedChanged += pressed =>
            {
                if (!pressed)
                {
                    throw new InvalidOperationException("boom");
                }
            };

            Assert.Throws<InvalidOperationException>(() => stick.ResetStick());

            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
            Assert.AreEqual(1, valueEvents.Count);
            Assert.AreEqual(Vector2.zero, valueEvents[0]);
        }

        [UnityTest]
        public IEnumerator SettingsChanged_WhilePressed_ReclampsOriginAndUpdatesOutput()
        {
            var stick = CreateStick(OnScreenStickMode.Dynamic, movementRange: 50f, deadZone: 0f);
            stick.ClampOriginToBounds = false;
            yield return null;

            var valueEvents = new List<Vector2>();
            stick.ValueChanged += valueEvents.Add;

            // bounds (0..300) 内を押下して領域外 (380, 150) へドラッグすると未クランプ原点 (330, 150) に追従する
            SendPointerDown(stick, pointerId: 1, position: new Vector2(250f, 150f));
            Assert.IsTrue(stick.IsPressed);
            SendPointerMove(stick, pointerId: 1, position: new Vector2(380f, 150f));
            Assert.AreEqual(180f, stick.BackgroundElement.style.translate.value.x.value, 1e-2f);
            Assert.AreEqual(1f, stick.Value.x, 1e-3f);

            // 押下中に ClampOriginToBounds を有効化すると原点が (300, 150) へ再クランプされ背景位置が更新される
            stick.ClampOriginToBounds = true;
            Assert.AreEqual(150f, stick.BackgroundElement.style.translate.value.x.value, 1e-2f);
            Assert.AreEqual(1f, stick.Value.x, 1e-3f);

            // 押下中に MovementRange を変更すると現在ポインタ位置 (380, 150) と原点 (300, 150) から出力が再計算される
            stick.MovementRange = 160f;
            Assert.AreEqual(0.5f, stick.Value.x, 1e-3f);
            Assert.GreaterOrEqual(valueEvents.Count, 1);
            Assert.AreEqual(0.5f, valueEvents[^1].x, 1e-3f);

            // 押下中に Mode を Fixed へ切り替えると固定原点 (150, 150) へ戻って出力が再計算される
            stick.Mode = OnScreenStickMode.Fixed;
            Assert.AreEqual(0f, stick.BackgroundElement.style.translate.value.x.value, 1e-2f);
            Assert.AreEqual(1f, stick.Value.x, 1e-3f);

            SendPointerUp(stick, pointerId: 1, position: new Vector2(380f, 150f));
            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
        }

        [UnityTest]
        public IEnumerator PressedChanged_WhenResetStickCalledInsideHandler_DoesNotEmitStaleNonZeroValue()
        {
            var stick = CreateStick(OnScreenStickMode.Fixed, movementRange: 50f, deadZone: 0f);
            yield return null;

            var values = new List<Vector2>();
            stick.ValueChanged += values.Add;
            stick.PressedChanged += pressed =>
            {
                if (pressed)
                {
                    stick.ResetStick();
                }
            };

            SendPointerDown(stick, pointerId: 1, position: new Vector2(200f, 150f));

            Assert.IsFalse(stick.IsPressed);
            Assert.AreEqual(Vector2.zero, stick.Value);
            foreach (var v in values)
            {
                Assert.AreEqual(Vector2.zero, v);
            }
        }

        private OnScreenStickElement CreateStick(OnScreenStickMode mode, float movementRange, float deadZone)
        {
            var root = _uiDocument!.rootVisualElement;
            root.Clear();

            var stick = new OnScreenStickElement
            {
                Mode = mode,
                MovementRange = movementRange,
                DeadZone = deadZone,
            };
            stick.style.position = Position.Absolute;
            stick.style.left = 0f;
            stick.style.top = 0f;
            stick.style.width = 300f;
            stick.style.height = 300f;
            root.Add(stick);
            return stick;
        }

        private static void SendPointerDown(VisualElement target, int pointerId, Vector2 position)
        {
            using var evt = PointerDownEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, button: 0, pressedButtons: 1)
            );
            target.SendEvent(evt);
        }

        private static void SendPointerMove(VisualElement target, int pointerId, Vector2 position)
        {
            using var evt = PointerMoveEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, button: -1, pressedButtons: 1)
            );
            target.SendEvent(evt);
        }

        private static void SendPointerUp(VisualElement target, int pointerId, Vector2 position)
        {
            using var evt = PointerUpEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, button: 0, pressedButtons: 0)
            );
            target.SendEvent(evt);
        }

        private static void SendPointerCancel(VisualElement target, int pointerId, Vector2 position)
        {
            using var evt = PointerCancelEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, button: -1, pressedButtons: 0)
            );
            target.SendEvent(evt);
        }

        private sealed class SyntheticPointerEvent : IPointerEvent
        {
            public SyntheticPointerEvent(int pointerId, Vector2 position, int button, int pressedButtons)
            {
                this.pointerId = pointerId;
                this.position = position;
                localPosition = position;
                this.button = button;
                this.pressedButtons = pressedButtons;
            }

            public int pointerId { get; }
            public string pointerType => UnityEngine.UIElements.PointerType.touch;
            public bool isPrimary => pointerId == 1;
            public int button { get; }
            public int pressedButtons { get; }
            public Vector3 position { get; }
            public Vector3 localPosition { get; }
            public Vector3 deltaPosition => Vector3.zero;
            public float deltaTime => 0f;
            public int clickCount => 1;
            public float pressure => 1f;
            public float tangentialPressure => 0f;
            public float altitudeAngle => 0f;
            public float azimuthAngle => 0f;
            public float twist => 0f;
            public Vector2 tilt => Vector2.zero;
            public PenStatus penStatus => PenStatus.None;
            public Vector2 radius => Vector2.zero;
            public Vector2 radiusVariance => Vector2.zero;
            public EventModifiers modifiers => EventModifiers.None;
            public bool shiftKey => false;
            public bool ctrlKey => false;
            public bool commandKey => false;
            public bool altKey => false;
            public bool actionKey => false;
        }
    }
}
