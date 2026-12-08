using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace UnityKits.Input.OnScreenControls.R3.Tests
{
    public sealed class OnScreenStickR3ExtensionsTests : InputTestFixture
    {
        private GameObject? _hostObject;
        private PanelSettings? _panelSettings;
        private UIDocument? _uiDocument;

        [UnitySetUp]
        public IEnumerator UnitySetUp()
        {
            _hostObject = new GameObject("OnScreenStickR3TestsHost");
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _uiDocument = _hostObject.AddComponent<UIDocument>();
            _uiDocument.panelSettings = _panelSettings;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator UnityTearDown()
        {
            OnScreenDevicePool.ResetStaticState();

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
        public IEnumerator ObserveValue_ReplaysCurrentAndDetachesOnDispose()
        {
            var stick = CreateStick();
            yield return null;

            var withReplay = new List<Vector2>();
            var withoutReplay = new List<Vector2>();

            var sub1 = stick.ObserveValue(replayCurrent: true).Subscribe(withReplay.Add);
            var sub2 = stick.ObserveValue(replayCurrent: false).Subscribe(withoutReplay.Add);

            Assert.AreEqual(1, withReplay.Count);
            Assert.AreEqual(Vector2.zero, withReplay[0]);
            Assert.AreEqual(0, withoutReplay.Count);

            SendPointerDown(stick, 1, new Vector2(150f, 150f));
            SendPointerMove(stick, 1, new Vector2(200f, 150f));

            Assert.AreEqual(2, withReplay.Count);
            Assert.AreEqual(1f, withReplay[1].x, 1e-3f);
            Assert.AreEqual(1, withoutReplay.Count);
            Assert.AreEqual(1f, withoutReplay[0].x, 1e-3f);

            sub1.Dispose();
            sub2.Dispose();

            // 購読解除後の変化は通知されない
            SendPointerUp(stick, 1, new Vector2(200f, 150f));

            Assert.AreEqual(2, withReplay.Count);
            Assert.AreEqual(1, withoutReplay.Count);
        }

        [UnityTest]
        public IEnumerator ObserveIsPressed_ReplaysCurrentAndTracksTransitions()
        {
            var stick = CreateStick();
            yield return null;

            var withReplay = new List<bool>();
            var withoutReplay = new List<bool>();

            using var sub1 = stick.ObserveIsPressed(replayCurrent: true).Subscribe(withReplay.Add);
            using var sub2 = stick.ObserveIsPressed(replayCurrent: false).Subscribe(withoutReplay.Add);

            CollectionAssert.AreEqual(new[] { false }, withReplay);
            Assert.AreEqual(0, withoutReplay.Count);

            SendPointerDown(stick, 1, new Vector2(150f, 150f));
            SendPointerUp(stick, 1, new Vector2(150f, 150f));

            CollectionAssert.AreEqual(new[] { false, true, false }, withReplay);
            CollectionAssert.AreEqual(new[] { true, false }, withoutReplay);
        }

        [Test]
        public void NullStick_ThrowsArgumentNullException()
        {
            OnScreenStickElement? stick = null;

            Assert.Throws<ArgumentNullException>(() => stick!.ObserveValue());
            Assert.Throws<ArgumentNullException>(() => stick!.ObserveIsPressed());
        }

        [UnityTest]
        public IEnumerator CoexistenceWithR3_DeliversValuesToBothR3AndInputAction()
        {
            var stick = CreateStick();
            yield return null;

            var r3Values = new List<Vector2>();
            using var r3Sub = stick.ObserveValue(replayCurrent: false).Subscribe(r3Values.Add);
            using var binding = stick.BindToInputSystem();

            var moveAction = new InputAction("Move", InputActionType.Value, binding: "<Gamepad>/leftStick");
            moveAction.Enable();

            try
            {
                SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
                SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
                InputSystem.Update();

                Assert.That(r3Values, Has.Count.EqualTo(1));
                Assert.That(r3Values[0].x, Is.EqualTo(1f).Within(1e-3f));
                Assert.That(moveAction.ReadValue<Vector2>().x, Is.EqualTo(1f).Within(1e-3f));

                SendPointerUp(stick, pointerId: 1, position: new Vector2(200f, 150f));
                InputSystem.Update();

                Assert.That(r3Values, Has.Count.EqualTo(2));
                Assert.That(r3Values[1], Is.EqualTo(Vector2.zero));
                Assert.That(moveAction.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));
            }
            finally
            {
                moveAction.Disable();
                moveAction.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator ReplayCurrent_WhenInitialOnNextThrows_DoesNotLeakSubscription()
        {
            var stick = CreateStick();
            yield return null;

            var previousHandler = ObservableSystem.GetUnhandledExceptionHandler();
            ObservableSystem.RegisterUnhandledExceptionHandler(static ex => throw ex);

            try
            {
                var valueObserver = new ThrowingObserver<Vector2>();
                Assert.Throws<InvalidOperationException>(() =>
                    stick.ObserveValue(replayCurrent: true).Subscribe(valueObserver)
                );

                var pressedObserver = new ThrowingObserver<bool>();
                Assert.Throws<InvalidOperationException>(() =>
                    stick.ObserveIsPressed(replayCurrent: true).Subscribe(pressedObserver)
                );

                SendPointerDown(stick, 1, new Vector2(150f, 150f));
                SendPointerMove(stick, 1, new Vector2(200f, 150f));
                SendPointerUp(stick, 1, new Vector2(200f, 150f));

                Assert.That(valueObserver.CallCount, Is.EqualTo(1));
                Assert.That(pressedObserver.CallCount, Is.EqualTo(1));
            }
            finally
            {
                ObservableSystem.RegisterUnhandledExceptionHandler(previousHandler);
            }
        }

        [UnityTest]
        public IEnumerator DoubleDispose_IsIdempotent()
        {
            var stick = CreateStick();
            yield return null;

            var values = new List<Vector2>();
            var sub = stick.ObserveValue(replayCurrent: false).Subscribe(values.Add);
            sub.Dispose();
            sub.Dispose();

            SendPointerDown(stick, 1, new Vector2(150f, 150f));
            SendPointerMove(stick, 1, new Vector2(200f, 150f));

            Assert.That(values, Is.Empty);
        }

        private OnScreenStickElement CreateStick()
        {
            var root = _uiDocument!.rootVisualElement;
            root.Clear();

            var stick = new OnScreenStickElement
            {
                Mode = OnScreenStickMode.Fixed,
                MovementRange = 50f,
                DeadZone = 0f,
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

        private sealed class ThrowingObserver<T> : Observer<T>
        {
            public int CallCount { get; private set; }

            protected override void OnNextCore(T value)
            {
                CallCount++;
                throw new InvalidOperationException("boom");
            }

            protected override void OnErrorResumeCore(Exception error) => throw error;

            protected override void OnCompletedCore(Result result) { }
        }
    }
}
