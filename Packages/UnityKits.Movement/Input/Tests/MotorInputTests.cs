using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Input.Tests
{
    public sealed class MotorInputTests : InputTestFixture
    {
        private readonly List<GameObject> _created = new List<GameObject>();
        private Keyboard _keyboard;
        private CharacterMotor _motor;
        private InputActionAsset _asset;
        private KeyboardState _keyboardState;
        private double _nextEventStamp;
        private InputAction _crouchAction;
        private InputAction _dashAction;
        private InputActionReference _dashActionRef;
        private MotorInput _input;

        public override void Setup()
        {
            base.Setup();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _keyboardState = new KeyboardState();
        }

        // InputTestFixture の Press は使わない。このバッチ実行環境ではイベントが届かないことがあるため、キーの状態イベントを直接積む。時刻は単調増加に保つ。直前のイベント以下の時刻だと順序が逆転したとみなされて捨てられるため
        private void SetKey(Key key, bool pressed)
        {
            _keyboardState.Set(key, pressed);
            _nextEventStamp = System.Math.Max(_nextEventStamp + 0.01, UnityEngine.Time.realtimeSinceStartup);
            InputSystem.QueueStateEvent(_keyboard, _keyboardState, _nextEventStamp);
            InputSystem.Update();
        }

        public override void TearDown()
        {
            foreach (var obj in _created)
            {
                Object.Destroy(obj);
            }

            _created.Clear();
            if (_asset != null)
            {
                Object.Destroy(_asset);
                _asset = null;
            }

            base.TearDown();
        }

        private IEnumerator SetUpScene()
        {
            var floor = new GameObject("Floor");
            _created.Add(floor);
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            var floorCollider = floor.AddComponent<BoxCollider>();
            floorCollider.size = new Vector3(40f, 1f, 40f);

            _asset = ScriptableObject.CreateInstance<InputActionAsset>();
            var map = _asset.AddActionMap("gameplay");
            var move = map.AddAction("move", InputActionType.Value);
            move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            var jump = map.AddAction("jump", InputActionType.Button, "<Keyboard>/space");
            var crouch = map.AddAction("crouch", InputActionType.Button, "<Keyboard>/c");
            _crouchAction = crouch;
            _dashAction = map.AddAction("dash", InputActionType.Button, "<Keyboard>/g");
            _dashActionRef = InputActionReference.Create(_dashAction);

            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = new Vector3(0f, 1f, 0f);
            obj.SetActive(false);
            _motor = obj.AddComponent<CharacterMotor>();
            _input = obj.AddComponent<MotorInput>();
            _input.Motor = _motor;
            _input.MoveAction = InputActionReference.Create(move);
            _input.JumpAction = InputActionReference.Create(jump);
            _input.CrouchAction = InputActionReference.Create(crouch);
            obj.SetActive(true);

            for (var i = 0; i < 3; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(_motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Keyboard_MoveDrivesMotor()
        {
            yield return SetUpScene();
            var startZ = _motor.transform.position.z;

            SetKey(Key.W, true);
            for (var i = 0; i < 50; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            SetKey(Key.W, false);
            Assert.That(_motor.transform.position.z - startZ, Is.GreaterThan(1f));
        }

        [UnityTest]
        public IEnumerator Keyboard_SpaceJumps()
        {
            yield return SetUpScene();

            SetKey(Key.Space, true);
            yield return WaitUntil(() => !_motor.IsGrounded);
            SetKey(Key.Space, false);
            Assert.That(_motor.IsGrounded, Is.False);
        }

        [UnityTest]
        public IEnumerator Keyboard_CrouchToggles()
        {
            yield return SetUpScene();

            SetKey(Key.C, true);
            yield return WaitUntil(() => _motor.IsCrouching);
            SetKey(Key.C, false);
            Assert.That(_motor.IsCrouching, Is.True);

            yield return WaitUntil(() => !_crouchAction.IsPressed());

            // このバッチ実行環境では合成イベントがまれに届かないため、2回目の押下は届くまで上限付きで押し直す
            for (var attempt = 0; attempt < 5 && _motor.IsCrouching; attempt++)
            {
                yield return null;
                InputSystem.Update();
                SetKey(Key.C, true);
                yield return WaitUntil(() => !_motor.IsCrouching, 2f);
                if (_motor.IsCrouching)
                {
                    SetKey(Key.C, false);
                    yield return WaitUntil(() => !_crouchAction.IsPressed(), 2f);
                }
            }

            SetKey(Key.C, false);
            Assert.That(_motor.IsCrouching, Is.False);
        }

        [UnityTest]
        public IEnumerator MotorInputWithCrouchDisabled_DoesNothing()
        {
            yield return SetUpScene();

            _motor.Settings.Crouch.Enabled = false;
            var capsule = _motor.GetComponent<CapsuleCollider>();
            Assert.That(capsule.height, Is.EqualTo(2f).Within(0.01f));

            _input.ApplyCrouchPressed();
            _input.ApplyCrouchReleased();
            SetKey(Key.C, true);
            for (var i = 0; i < 10; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            SetKey(Key.C, false);
            for (var i = 0; i < 5; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(_motor.IsCrouching, Is.False);
            Assert.That(capsule.height, Is.EqualTo(2f).Within(0.01f));
            Assert.That(_motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
            Assert.That(_motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator BindAbility_InvokesStartedAndCanceled_AndStopsAfterDispose()
        {
            yield return SetUpScene();

            var ability = new RecordingAbility();
            Assert.That(_motor.AddAbility(ability), Is.True);
            using (_input.BindAbility<RecordingAbility>(_dashActionRef, a => a.RecordPress(), a => a.RecordRelease()))
            {
                for (var attempt = 0; attempt < 5 && ability.PressCount == 0; attempt++)
                {
                    SetKey(Key.G, true);
                    yield return WaitUntil(() => ability.PressCount > 0, 2f);
                    if (ability.PressCount == 0)
                    {
                        SetKey(Key.G, false);
                        yield return WaitUntil(() => !_dashAction.IsPressed(), 2f);
                    }
                }

                for (var attempt = 0; attempt < 5 && ability.ReleaseCount == 0; attempt++)
                {
                    var pressBefore = ability.PressCount;
                    SetKey(Key.G, false);
                    yield return WaitUntil(() => ability.ReleaseCount > 0, 2f);
                    if (ability.ReleaseCount == 0)
                    {
                        SetKey(Key.G, true);
                        yield return WaitUntil(() => ability.PressCount > pressBefore, 2f);
                    }
                }
            }

            var countAfterDispose = ability.PressCount;
            Assert.That(countAfterDispose, Is.GreaterThan(0));
            Assert.That(ability.ReleaseCount, Is.GreaterThan(0));

            SetKey(Key.G, true);
            yield return null;
            SetKey(Key.G, false);
            yield return null;
            Assert.That(ability.PressCount, Is.EqualTo(countAfterDispose));
        }

        [UnityTest]
        public IEnumerator BindAbility_DisabledAbility_IsNotInvoked()
        {
            yield return SetUpScene();

            var ability = new RecordingAbility { IsEnabled = false };
            Assert.That(_motor.AddAbility(ability), Is.True);
            using (_input.BindAbility<RecordingAbility>(_dashActionRef, a => a.RecordPress()))
            {
                SetKey(Key.G, true);
                yield return null;
                SetKey(Key.G, false);
                yield return null;
            }

            Assert.That(ability.PressCount, Is.EqualTo(0));
        }

        private sealed class RecordingAbility : MovementAbility
        {
            public int PressCount;

            public int ReleaseCount;

            public void RecordPress() => PressCount++;

            public void RecordRelease() => ReleaseCount++;
        }

        // 締め切りは実時間で取る。このバッチ実行環境ではフレームと物理ステップの進み方がばらばらで、どちらか一方の回数で待つと配送や適用を取りこぼすため
        private static IEnumerator WaitUntil(System.Func<bool> condition, float timeoutSeconds = 10f)
        {
            var deadline = UnityEngine.Time.realtimeSinceStartup + timeoutSeconds;
            while (!condition() && UnityEngine.Time.realtimeSinceStartup < deadline)
            {
                InputSystem.Update();
                yield return null;
            }
        }
    }
}
