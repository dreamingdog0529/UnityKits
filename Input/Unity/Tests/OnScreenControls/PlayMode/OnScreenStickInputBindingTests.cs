using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityKits.Input.OnScreenControls.R3;

namespace UnityKits.Input.OnScreenControls.Tests
{
    public sealed class OnScreenStickInputBindingTests : InputTestFixture
    {
        private GameObject? _hostObject;
        private PanelSettings? _panelSettings;
        private UIDocument? _uiDocument;

        [UnitySetUp]
        public IEnumerator UnitySetUp()
        {
            _hostObject = new GameObject("OnScreenStickInputBindingTestsHost");
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _uiDocument = _hostObject.AddComponent<UIDocument>();
            _uiDocument.panelSettings = _panelSettings;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator UnityTearDown()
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
        public IEnumerator PointerFlow_StreamsToVirtualGamepadAndInputAction()
        {
            var stick = CreateStick();
            yield return null;

            using var binding = stick.BindToInputSystem();
            var moveAction = new InputAction("Move", InputActionType.Value, binding: "<Gamepad>/leftStick");
            var performedValues = new List<Vector2>();
            var canceledCount = 0;
            moveAction.performed += ctx => performedValues.Add(ctx.ReadValue<Vector2>());
            moveAction.canceled += _ => canceledCount++;
            moveAction.Enable();

            try
            {
                Assert.That(binding.Device, Is.InstanceOf<Gamepad>());
                Assert.That(binding.Device.added, Is.True);
                Assert.That(moveAction.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));

                // 固定原点 (150, 150) から右方向へフル倒し (+50px) -> (1, 0)
                SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
                SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
                InputSystem.Update();

                Assert.That(binding.Control.ReadUnprocessedValue().x, Is.EqualTo(1f).Within(1e-3f));
                Assert.That(binding.Control.ReadUnprocessedValue().y, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(moveAction.ReadValue<Vector2>().x, Is.EqualTo(1f).Within(1e-3f));
                Assert.That(moveAction.ReadValue<Vector2>().y, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(performedValues, Has.Count.GreaterThanOrEqualTo(1));
                Assert.That(performedValues[^1].x, Is.EqualTo(1f).Within(1e-3f));

                // 上方向へ半分 (-25px -> +0.5Y)
                SendPointerMove(stick, pointerId: 1, position: new Vector2(150f, 125f));
                InputSystem.Update();

                Assert.That(binding.Control.ReadUnprocessedValue().x, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(binding.Control.ReadUnprocessedValue().y, Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(moveAction.ReadValue<Vector2>().y, Is.GreaterThan(0f));

                // 指を離すとニュートラルへ戻り canceled が発火する
                SendPointerUp(stick, pointerId: 1, position: new Vector2(150f, 125f));
                InputSystem.Update();

                Assert.That(binding.Control.ReadUnprocessedValue(), Is.EqualTo(Vector2.zero));
                Assert.That(moveAction.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));
                Assert.That(canceledCount, Is.GreaterThanOrEqualTo(1));
            }
            finally
            {
                moveAction.Disable();
                moveAction.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator MultipleSticks_ShareSingleVirtualGamepadAndReleaseOnLastDispose()
        {
            var leftStick = CreateStick(clearRoot: true, left: 0f);
            var rightStick = CreateStick(clearRoot: false, left: 400f);
            yield return null;

            var leftBinding = leftStick.BindToInputSystem("<Gamepad>/leftStick");
            var rightBinding = rightStick.BindToInputSystem("<Gamepad>/rightStick");

            var moveAction = new InputAction("Move", InputActionType.Value, binding: "<Gamepad>/leftStick");
            var lookAction = new InputAction("Look", InputActionType.Value, binding: "<Gamepad>/rightStick");
            moveAction.Enable();
            lookAction.Enable();

            try
            {
                Assert.That(ReferenceEquals(leftBinding.Device, rightBinding.Device), Is.True);
                Assert.That(InputSystem.devices.OfType<Gamepad>().Count(), Is.EqualTo(1));

                // 左スティックを右へ、右スティックを上へ同時に倒す
                SendPointerDown(leftStick, pointerId: 1, position: new Vector2(150f, 150f));
                SendPointerMove(leftStick, pointerId: 1, position: new Vector2(200f, 150f));
                SendPointerDown(
                    rightStick,
                    pointerId: 2,
                    position: new Vector2(550f, 150f),
                    localPosition: new Vector2(150f, 150f)
                );
                SendPointerMove(
                    rightStick,
                    pointerId: 2,
                    position: new Vector2(550f, 100f),
                    localPosition: new Vector2(150f, 100f)
                );
                InputSystem.Update();

                Assert.That(moveAction.ReadValue<Vector2>().x, Is.EqualTo(1f).Within(1e-3f));
                Assert.That(moveAction.ReadValue<Vector2>().y, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(lookAction.ReadValue<Vector2>().x, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(lookAction.ReadValue<Vector2>().y, Is.EqualTo(1f).Within(1e-3f));

                // 左のみ破棄しても共有デバイスは残り、左だけニュートラルへ戻る
                leftBinding.Dispose();
                InputSystem.Update();

                Assert.That(rightBinding.Device.added, Is.True);
                Assert.That(moveAction.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));
                Assert.That(lookAction.ReadValue<Vector2>().y, Is.EqualTo(1f).Within(1e-3f));

                // 右も破棄すると仮想デバイス自体が除去される
                var sharedDevice = rightBinding.Device;
                rightBinding.Dispose();
                InputSystem.Update();

                Assert.That(sharedDevice.added, Is.False);
                Assert.That(InputSystem.devices.OfType<Gamepad>().Count(), Is.EqualTo(0));
            }
            finally
            {
                leftBinding.Dispose();
                rightBinding.Dispose();
                moveAction.Disable();
                moveAction.Dispose();
                lookAction.Disable();
                lookAction.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator ResetDisableAndDispose_ClearActiveInputToZero()
        {
            var stick = CreateStick();
            yield return null;

            var binding = stick.BindToInputSystem();
            var moveAction = new InputAction("Move", InputActionType.Value, binding: "<Gamepad>/leftStick");
            moveAction.Enable();

            try
            {
                // ResetStick でゼロ復帰
                SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
                SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
                InputSystem.Update();
                Assert.That(moveAction.ReadValue<Vector2>().x, Is.EqualTo(1f).Within(1e-3f));

                stick.ResetStick();
                InputSystem.Update();
                Assert.That(moveAction.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));

                // SetEnabled(false) でゼロ復帰
                SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
                SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
                InputSystem.Update();
                Assert.That(moveAction.ReadValue<Vector2>().x, Is.EqualTo(1f).Within(1e-3f));

                stick.SetEnabled(false);
                InputSystem.Update();
                Assert.That(moveAction.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));

                // 有効化して再度倒した状態で Dispose してもゼロ復帰し、以降は通知されない
                stick.SetEnabled(true);
                SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
                SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
                InputSystem.Update();
                Assert.That(moveAction.ReadValue<Vector2>().x, Is.EqualTo(1f).Within(1e-3f));

                binding.Dispose();
                binding.Dispose();
                InputSystem.Update();

                Assert.That(binding.IsDisposed, Is.True);
                Assert.That(moveAction.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));

                SendPointerMove(stick, pointerId: 1, position: new Vector2(150f, 100f));
                InputSystem.Update();
                Assert.That(moveAction.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));
            }
            finally
            {
                binding.Dispose();
                moveAction.Disable();
                moveAction.Dispose();
            }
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
        public IEnumerator CustomLayoutPath_StreamsToJoystickDeviceAndAction()
        {
            var stick = CreateStick();
            yield return null;

            using var binding = stick.BindToInputSystem("<Joystick>/stick");
            var stickAction = new InputAction("Move", InputActionType.Value, binding: "<Joystick>/stick");
            stickAction.Enable();

            try
            {
                Assert.That(binding.Device, Is.InstanceOf<Joystick>());

                SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
                SendPointerMove(stick, pointerId: 1, position: new Vector2(150f, 100f));
                InputSystem.Update();

                Assert.That(stickAction.ReadValue<Vector2>().y, Is.EqualTo(1f).Within(1e-3f));
            }
            finally
            {
                stickAction.Disable();
                stickAction.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator ExternalDeviceRemoval_DoesNotThrowAndAllowsRebinding()
        {
            var stick = CreateStick();
            yield return null;

            var binding = stick.BindToInputSystem();
            var removedDevice = binding.Device;

            InputSystem.RemoveDevice(removedDevice);
            Assert.That(removedDevice.added, Is.False);

            // 外部削除後の操作や Dispose で例外が出ないこと
            Assert.DoesNotThrow(() =>
            {
                SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
                SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));
                SendPointerUp(stick, pointerId: 1, position: new Vector2(200f, 150f));
                binding.Dispose();
            });

            // 新規バインドで新しいデバイスが生成されて正常動作すること
            using var rebound = stick.BindToInputSystem();
            Assert.That(rebound.Device.added, Is.True);
            Assert.That(ReferenceEquals(rebound.Device, removedDevice), Is.False);
        }

        [UnityTest]
        public IEnumerator BindWhilePressed_SyncsCurrentValueImmediately()
        {
            var stick = CreateStick();
            yield return null;

            // 先にスティックを右へフル倒ししてからバインドする
            SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
            SendPointerMove(stick, pointerId: 1, position: new Vector2(200f, 150f));

            using var binding = stick.BindToInputSystem();
            var moveAction = new InputAction("Move", InputActionType.Value, binding: "<Gamepad>/leftStick");
            moveAction.Enable();

            try
            {
                InputSystem.Update();
                Assert.That(moveAction.ReadValue<Vector2>().x, Is.EqualTo(1f).Within(1e-3f));
                Assert.That(moveAction.ReadValue<Vector2>().y, Is.EqualTo(0f).Within(1e-3f));
            }
            finally
            {
                moveAction.Disable();
                moveAction.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator InputActionAsset_ReadsVirtualStickThroughActionMap()
        {
            var stick = CreateStick();
            yield return null;

            var asset = InputActionAsset.FromJson(
                @"
                {
                  ""name"": ""TestGameplay"",
                  ""maps"": [
                    {
                      ""name"": ""Player"",
                      ""actions"": [
                        { ""name"": ""Move"", ""type"": ""Value"", ""expectedControlType"": ""Vector2"" }
                      ],
                      ""bindings"": [
                        { ""path"": ""<Gamepad>/leftStick"", ""action"": ""Move"" }
                      ]
                    }
                  ]
                }
                "
            );

            var playerMap = asset.FindActionMap("Player", throwIfNotFound: true);
            var moveAction = playerMap.FindAction("Move", throwIfNotFound: true);
            playerMap.Enable();

            using var binding = stick.BindToInputSystem();
            try
            {
                SendPointerDown(stick, pointerId: 1, position: new Vector2(150f, 150f));
                SendPointerMove(stick, pointerId: 1, position: new Vector2(150f, 100f));
                InputSystem.Update();

                Assert.That(moveAction.ReadValue<Vector2>().x, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(moveAction.ReadValue<Vector2>().y, Is.EqualTo(1f).Within(1e-3f));

                playerMap.Disable();
                Assert.That(moveAction.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero));
            }
            finally
            {
                playerMap.Disable();
                UnityEngine.Object.Destroy(asset);
            }
        }

        [Test]
        public void InvalidArguments_ThrowAndDoNotLeakDevices()
        {
            var stick = new OnScreenStickElement();
            var initialDeviceCount = InputSystem.devices.Count;

            Assert.Throws<ArgumentNullException>(() => ((OnScreenStickElement)null!).BindToInputSystem());
            Assert.Throws<ArgumentException>(() => stick.BindToInputSystem(""));
            Assert.Throws<ArgumentException>(() => stick.BindToInputSystem("   "));
            Assert.Throws<ArgumentException>(() => stick.BindToInputSystem("leftStick"));
            Assert.Throws<ArgumentException>(() => stick.BindToInputSystem("<NonExistentLayout>/stick"));
            Assert.Throws<ArgumentException>(() => stick.BindToInputSystem("<Gamepad>/buttonSouth"));
            Assert.Throws<ArgumentException>(() => stick.BindToInputSystem("<Gamepad>/nonExistentControl"));

            Assert.That(InputSystem.devices.Count, Is.EqualTo(initialDeviceCount));
        }

        private OnScreenStickElement CreateStick(bool clearRoot = true, float left = 0f)
        {
            var root = _uiDocument!.rootVisualElement;
            if (clearRoot)
            {
                root.Clear();
            }

            var stick = new OnScreenStickElement
            {
                Mode = OnScreenStickMode.Fixed,
                MovementRange = 50f,
                DeadZone = 0f,
            };
            stick.style.position = Position.Absolute;
            stick.style.left = left;
            stick.style.top = 0f;
            stick.style.width = 300f;
            stick.style.height = 300f;
            root.Add(stick);
            return stick;
        }

        private static void SendPointerDown(
            VisualElement target,
            int pointerId,
            Vector2 position,
            Vector2? localPosition = null
        )
        {
            using var evt = PointerDownEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, localPosition ?? position, button: 0, pressedButtons: 1)
            );
            target.SendEvent(evt);
        }

        private static void SendPointerMove(
            VisualElement target,
            int pointerId,
            Vector2 position,
            Vector2? localPosition = null
        )
        {
            using var evt = PointerMoveEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, localPosition ?? position, button: -1, pressedButtons: 1)
            );
            target.SendEvent(evt);
        }

        private static void SendPointerUp(
            VisualElement target,
            int pointerId,
            Vector2 position,
            Vector2? localPosition = null
        )
        {
            using var evt = PointerUpEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, localPosition ?? position, button: 0, pressedButtons: 0)
            );
            target.SendEvent(evt);
        }

        private sealed class SyntheticPointerEvent : IPointerEvent
        {
            public SyntheticPointerEvent(
                int pointerId,
                Vector2 position,
                Vector2 localPosition,
                int button,
                int pressedButtons
            )
            {
                this.pointerId = pointerId;
                this.position = position;
                this.localPosition = localPosition;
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
