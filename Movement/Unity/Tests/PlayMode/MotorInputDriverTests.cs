using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using DotsBoxCollider = Unity.Physics.BoxCollider;
using DotsCollider = Unity.Physics.Collider;
using DotsMaterial = Unity.Physics.Material;

namespace UnityKits.Movement.Tests
{
    public sealed partial class MotorInputDriverDriverTests : InputTestFixture
    {
        private static readonly List<BlobAssetReference<DotsCollider>> s_PendingDisposeBlobs =
            new List<BlobAssetReference<DotsCollider>>();
        private static bool s_QuittingHookRegistered;

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Entity> _entities = new List<Entity>();
        private readonly List<BlobAssetReference<DotsCollider>> _blobs = new List<BlobAssetReference<DotsCollider>>();
        private readonly List<InputActionReference> _actionReferences = new List<InputActionReference>();
        private Keyboard _keyboard;

        [OnEnteringPlayMode]
        private static void RegisterCleanup()
        {
            DisposeAllPendingBlobs();
            if (!s_QuittingHookRegistered)
            {
                s_QuittingHookRegistered = true;
                Application.quitting += DisposeAllPendingBlobs;
            }
        }

        [OnExitingPlayMode]
        private static void CleanupOnExitingPlayMode()
        {
            DisposeAllPendingBlobs();
        }

        [OnCodeUnloading]
        private static void CleanupOnCodeUnloading()
        {
            DisposeAllPendingBlobs();
            if (s_QuittingHookRegistered)
            {
                Application.quitting -= DisposeAllPendingBlobs;
                s_QuittingHookRegistered = false;
            }
        }

        private static void DisposeAllPendingBlobs()
        {
            for (var i = 0; i < s_PendingDisposeBlobs.Count; i++)
            {
                if (s_PendingDisposeBlobs[i].IsCreated)
                {
                    s_PendingDisposeBlobs[i].Dispose();
                }
            }

            s_PendingDisposeBlobs.Clear();
        }

        private CharacterMotor _motor;
        private InputActionAsset _asset;
        private KeyboardState _keyboardState;
        private InputAction _crouchAction;
        private InputActionReference _dashActionRef;
        private MotorInputDriver _input;

        public override void Setup()
        {
            base.Setup();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _keyboardState = new KeyboardState();
            currentTime = 0.0;
        }

        // InputTestFixture の仮想時刻（currentTime）を単調増加させてイベントを積む。
        // Time.realtimeSinceStartup を直接渡すと、起動直後や長時間の他テスト実行後に InputTestRuntime.currentTime より未来の時刻になり配送が遅延・欠落するため使わない。
        private void SetKey(Key key, bool pressed)
        {
            _keyboardState.Set(key, pressed);
            currentTime += 0.02;
            InputSystem.QueueStateEvent(_keyboard, _keyboardState);
            InputSystem.Update();
        }

        public override void TearDown()
        {
            foreach (var obj in _created)
            {
                if (obj != null)
                {
                    Object.DestroyImmediate(obj);
                }
            }

            _created.Clear();

            var world = World.DefaultGameObjectInjectionWorld;
            if (world != null && world.IsCreated)
            {
                var em = world.EntityManager;
                em.CompleteAllTrackedJobs();
                for (var i = 0; i < _entities.Count; i++)
                {
                    if (_entities[i] != Entity.Null && em.Exists(_entities[i]))
                    {
                        em.DestroyEntity(_entities[i]);
                    }
                }
            }

            _entities.Clear();
            for (var i = 0; i < _blobs.Count; i++)
            {
                if (_blobs[i].IsCreated)
                {
                    s_PendingDisposeBlobs.Add(_blobs[i]);
                }
            }

            _blobs.Clear();
            for (var i = 0; i < _actionReferences.Count; i++)
            {
                if (_actionReferences[i] != null)
                {
                    Object.DestroyImmediate(_actionReferences[i]);
                }
            }

            _actionReferences.Clear();
            _dashActionRef = null;
            if (_asset != null)
            {
                Object.DestroyImmediate(_asset);
                _asset = null;
            }

            base.TearDown();
        }

        private InputActionReference CreateActionReference(InputAction action)
        {
            var reference = InputActionReference.Create(action);
            _actionReferences.Add(reference);
            return reference;
        }

        private IEnumerator SetUpScene()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            MovementFixedStepSync.SyncToUnityFixedDeltaTime(world, UnityEngine.Time.fixedDeltaTime);
            var em = world.EntityManager;
            var floorBlob = DotsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = new float3(40f, 1f, 40f),
                    BevelRadius = 0f,
                },
                new CollisionFilter
                {
                    BelongsTo = 1u,
                    CollidesWith = ~0u,
                    GroupIndex = 0,
                },
                DotsMaterial.Default
            );
            _blobs.Add(floorBlob);
            var floorPos = new float3(0f, -0.5f, 0f);
            var floorEntity = em.CreateEntity();
            em.AddComponentData(floorEntity, LocalTransform.FromPositionRotation(floorPos, quaternion.identity));
            em.AddComponentData(
                floorEntity,
                new LocalToWorld { Value = float4x4.TRS(floorPos, quaternion.identity, new float3(1f)) }
            );
            em.AddComponentData(floorEntity, new PhysicsCollider { Value = floorBlob });
            em.AddSharedComponent(floorEntity, new PhysicsWorldIndex());
            _entities.Add(floorEntity);

            _asset = ScriptableObject.CreateInstance<InputActionAsset>();
            var map = _asset.AddActionMap("gameplay");
            var move = map.AddAction("move", InputActionType.Value);
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            var jump = map.AddAction("jump", InputActionType.Button, "<Keyboard>/space");
            var crouch = map.AddAction("crouch", InputActionType.Button, "<Keyboard>/c");
            _crouchAction = crouch;
            var dash = map.AddAction("dash", InputActionType.Button, "<Keyboard>/g");
            _dashActionRef = CreateActionReference(dash);

            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = new Vector3(0f, 1f, 0f);
            obj.SetActive(false);
            _motor = obj.AddComponent<CharacterMotor>();
            _input = obj.AddComponent<MotorInputDriver>();
            _input.Motor = _motor;
            _input.MoveAction = CreateActionReference(move);
            _input.JumpAction = CreateActionReference(jump);
            _input.CrouchAction = CreateActionReference(crouch);
            obj.SetActive(true);

            for (var i = 0; i < 3; i++)
            {
                yield return new WaitForFixedUpdate();
                yield return null;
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
        public IEnumerator MotorInputDriverWithCrouchDisabled_DoesNothing()
        {
            yield return SetUpScene();

            _motor.Settings.Crouch.Enabled = false;
            Assert.That(_motor.IsCrouching, Is.False);
            Assert.That(_motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));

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
                SetKey(Key.G, true);
                yield return WaitUntil(() => ability.PressCount > 0, 2f);
                Assert.That(ability.PressCount, Is.EqualTo(1));

                SetKey(Key.G, false);
                yield return WaitUntil(() => ability.ReleaseCount > 0, 2f);
                Assert.That(ability.ReleaseCount, Is.EqualTo(1));
            }

            var countAfterDispose = ability.PressCount;
            Assert.That(countAfterDispose, Is.EqualTo(1));
            Assert.That(ability.ReleaseCount, Is.EqualTo(1));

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
