using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace UnityKits.Input.OnScreenControls.Tests
{
    public sealed class OnScreenStickMultiplayerTests : InputTestFixture
    {
        private const float StickSizePixels = 300f;
        private const float StickMovementRange = 50f;
        private const float StickDeadZone = 0f;
        private const float CenterX = 150f;
        private const float CenterY = 150f;
        private const float DragOffsetX = 50f;
        private const float TestStickThreshold = 0.1f;
        private const float TestPointerPixels = 12f;
        private const float TestCooldownSeconds = 0f;
        private const int TestPointerId = 1;
        private const int PrimaryButton = 0;
        private const int MoveButton = -1;
        private const int PressedButtonsMask = 1;
        private const int ReleasedButtonsMask = 0;

        private const string MinimalAssetJson =
            @"
            {
              ""name"": ""OnScreenMultiplayerTestInput"",
              ""maps"": [
                {
                  ""name"": ""Player"",
                  ""id"": ""11111111-2222-3333-4444-555555555501"",
                  ""actions"": [
                    { ""name"": ""Move"", ""type"": ""Value"", ""id"": ""11111111-2222-3333-4444-555555555502"", ""expectedControlType"": ""Vector2"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": true },
                    { ""name"": ""Jump"", ""type"": ""Button"", ""id"": ""11111111-2222-3333-4444-555555555503"", ""expectedControlType"": ""Button"", ""processors"": """", ""interactions"": """", ""initialStateCheck"": false }
                  ],
                  ""bindings"": [
                    { ""name"": """", ""id"": ""11111111-2222-3333-4444-555555555504"", ""path"": ""<Gamepad>/leftStick"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""Move"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""11111111-2222-3333-4444-555555555505"", ""path"": ""<Gamepad>/buttonSouth"", ""interactions"": """", ""processors"": """", ""groups"": ""Gamepad"", ""action"": ""Jump"", ""isComposite"": false, ""isPartOfComposite"": false }
                  ]
                }
              ],
              ""controlSchemes"": [
                { ""name"": ""Gamepad"", ""bindingGroup"": ""Gamepad"", ""devices"": [ { ""devicePath"": ""<Gamepad>"", ""isOptional"": false, ""isOR"": false } ] }
              ]
            }
            ";

        private GameObject? _hostObject;
        private PanelSettings? _panelSettings;
        private UIDocument? _uiDocument;

        [UnitySetUp]
        public IEnumerator UnitySetUp()
        {
            _hostObject = new GameObject("OnScreenStickMultiplayerTestsHost");
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _uiDocument = _hostObject.AddComponent<UIDocument>();
            _uiDocument.panelSettings = _panelSettings;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator UnityTearDown()
        {
            InputSession.ResetStaticState();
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
        public IEnumerator OnScreenVirtualDevice_HasOnScreenUsageAndIsExcludedFromSessionJoining()
        {
            var stick = CreateStick();
            yield return null;

            using var binding = stick.BindToInputSystem("<Gamepad>/leftStick");
            Assert.That(OnScreenDevicePool.IsOnScreenDevice(binding.Device), Is.True);
            Assert.That(binding.Device.usages, Contains.Item(OnScreenDevicePool.OnScreenDeviceUsage));

            var physicalGamepad = InputSystem.AddDevice<Gamepad>();
            Assert.That(OnScreenDevicePool.IsOnScreenDevice(physicalGamepad), Is.False);
            Assert.That(OnScreenDevicePool.IsOnScreenDevice(null), Is.False);

            var asset = InputActionAsset.FromJson(MinimalAssetJson);
            try
            {
                using var session = InputSession.FromTemplate(asset).Build();
                Assert.That(session.TryJoin(binding.Device, out _), Is.False);

                using (session.EnableJoining())
                {
                    if (binding.Device is Gamepad virtualGamepad)
                    {
                        PressGamepadSouth(virtualGamepad);
                        ReleaseGamepad(virtualGamepad);
                    }

                    Assert.That(session.PlayerCount, Is.EqualTo(0));

                    PressGamepadSouth(physicalGamepad);
                    Assert.That(session.PlayerCount, Is.EqualTo(1));
                    Assert.That(session.FindPlayerByDevice(physicalGamepad), Is.Not.Null);
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(asset);
            }
        }

        [UnityTest]
        public IEnumerator OnScreenStickInput_ResolvesActiveDeviceFamilyAsTouch()
        {
            var stick = CreateStick();
            yield return null;

            using var binding = stick.BindToInputSystem("<Gamepad>/leftStick");
            var asset = InputActionAsset.FromJson(MinimalAssetJson);
            try
            {
                using var service = InputService
                    .FromAsset(asset)
                    .WithDeviceSwitchThresholds(TestStickThreshold, TestPointerPixels, TestCooldownSeconds)
                    .WithInitialMap("Player")
                    .Build();

                SendPointerDown(stick, TestPointerId, new Vector2(CenterX, CenterY));
                SendPointerMove(stick, TestPointerId, new Vector2(CenterX + DragOffsetX, CenterY));
                InputSystem.Update();

                Assert.That(service.Devices.ActiveDevice, Is.SameAs(binding.Device));
                Assert.That(service.Devices.ActiveDeviceFamily, Is.EqualTo(InputDeviceFamily.Touch));

                SendPointerUp(stick, TestPointerId, new Vector2(CenterX + DragOffsetX, CenterY));
                InputSystem.Update();
            }
            finally
            {
                UnityEngine.Object.Destroy(asset);
            }
        }

        private static void PressGamepadSouth(Gamepad gamepad)
        {
            InputSystem.QueueStateEvent(gamepad, new GamepadState(GamepadButton.South));
            InputSystem.Update();
        }

        private static void ReleaseGamepad(Gamepad gamepad)
        {
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            InputSystem.Update();
        }

        private OnScreenStickElement CreateStick()
        {
            var root = _uiDocument!.rootVisualElement;
            root.Clear();

            var stick = new OnScreenStickElement
            {
                Mode = OnScreenStickMode.Fixed,
                MovementRange = StickMovementRange,
                DeadZone = StickDeadZone,
            };
            stick.style.position = Position.Absolute;
            stick.style.left = 0f;
            stick.style.top = 0f;
            stick.style.width = StickSizePixels;
            stick.style.height = StickSizePixels;
            root.Add(stick);
            return stick;
        }

        private static void SendPointerDown(VisualElement target, int pointerId, Vector2 position)
        {
            using var evt = PointerDownEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, position, PrimaryButton, PressedButtonsMask)
            );
            target.SendEvent(evt);
        }

        private static void SendPointerMove(VisualElement target, int pointerId, Vector2 position)
        {
            using var evt = PointerMoveEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, position, MoveButton, PressedButtonsMask)
            );
            target.SendEvent(evt);
        }

        private static void SendPointerUp(VisualElement target, int pointerId, Vector2 position)
        {
            using var evt = PointerUpEvent.GetPooled(
                new SyntheticPointerEvent(pointerId, position, position, PrimaryButton, ReleasedButtonsMask)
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
            public bool isPrimary => pointerId == TestPointerId;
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
