using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Debug;
using UnityKits.Movement;
using UnityKits.Projectiles.Debug;
using UnityKits.Projectiles.Time;
using UnityKits.Time;
using DotsBoxCollider = Unity.Physics.BoxCollider;
using DotsCollider = Unity.Physics.Collider;
using DotsMaterial = Unity.Physics.Material;

namespace UnityKits.Projectiles.Tests
{
    public struct PlayModeHitCaptureSingleton : IComponentData
    {
        public Entity WatchProjectile;
        public Entity HitEntity;
        public byte HitFound;
    }

    [UpdateInGroup(typeof(ProjectileEventConsumptionSystemGroup))]
    public partial struct PlayModeHitCaptureSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<PlayModeHitCaptureSingleton>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var captureEntity = SystemAPI.GetSingletonEntity<PlayModeHitCaptureSingleton>();
            var capture = state.EntityManager.GetComponentData<PlayModeHitCaptureSingleton>(captureEntity);
            if (capture.HitFound != 0)
            {
                return;
            }

            var hits = SystemAPI.GetSingletonBuffer<ProjectileHitEvent>(true);
            for (var i = 0; i < hits.Length; i++)
            {
                if (hits[i].ProjectileEntity == capture.WatchProjectile)
                {
                    capture.HitEntity = hits[i].HitEntity;
                    capture.HitFound = 1;
                    state.EntityManager.SetComponentData(captureEntity, capture);
                    return;
                }
            }
        }
    }

    [TestFixture]
    public sealed class ProjectilePlayModeTests
    {
        private readonly List<GameObject> _gameObjects = new List<GameObject>();
        private readonly List<Entity> _entities = new List<Entity>();
        private readonly List<BlobAssetReference<DotsCollider>> _blobs = new List<BlobAssetReference<DotsCollider>>();
        private readonly List<BlobAssetReference<MotorSettingsBlob>> _motorBlobs =
            new List<BlobAssetReference<MotorSettingsBlob>>();

        [TearDown]
        public void TearDown()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world != null && world.IsCreated)
            {
                world.EntityManager.CompleteAllTrackedJobs();
            }

            for (var i = 0; i < _gameObjects.Count; i++)
            {
                if (_gameObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_gameObjects[i]);
                }
            }

            _gameObjects.Clear();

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

                using var projQuery = em.CreateEntityQuery(ComponentType.ReadOnly<ProjectileTag>());
                if (!projQuery.IsEmpty)
                {
                    em.DestroyEntity(projQuery);
                }

                using var captureQuery = em.CreateEntityQuery(ComponentType.ReadOnly<PlayModeHitCaptureSingleton>());
                if (!captureQuery.IsEmpty)
                {
                    em.DestroyEntity(captureQuery);
                }

                if (ProjectileFactory.TryGetSingletonEntity(em, out var singleton))
                {
                    em.SetComponentData(singleton, ProjectileTimeScale.Default);
                    em.GetBuffer<ProjectileHitEvent>(singleton).Clear();
                    em.GetBuffer<ProjectileExpiredEvent>(singleton).Clear();
                    em.GetBuffer<ProjectileBeamSegment>(singleton).Clear();
                    em.GetBuffer<ProjectileBeamRequest>(singleton).Clear();
                }
            }

            _entities.Clear();

            for (var i = 0; i < _blobs.Count; i++)
            {
                if (_blobs[i].IsCreated)
                {
                    _blobs[i].Dispose();
                }
            }

            _blobs.Clear();

            for (var i = 0; i < _motorBlobs.Count; i++)
            {
                if (_motorBlobs[i].IsCreated)
                {
                    _motorBlobs[i].Dispose();
                }
            }

            _motorBlobs.Clear();
        }

        [UnityTest]
        public IEnumerator DefaultWorld_BulletHitsStaticColliderAndCleansUp()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var em = world.EntityManager;

            var blob = DotsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = new float3(6f, 6f, 0.5f),
                    BevelRadius = 0f,
                },
                CollisionFilter.Default,
                DotsMaterial.Default
            );
            _blobs.Add(blob);

            var wall = em.CreateEntity();
            var wallPos = new float3(0f, 50f, 6f);
            em.AddComponentData(wall, LocalTransform.FromPosition(wallPos));
            em.AddComponentData(wall, new LocalToWorld { Value = float4x4.Translate(wallPos) });
            em.AddComponentData(wall, new PhysicsCollider { Value = blob });
            em.AddSharedComponent(wall, new PhysicsWorldIndex());
            _entities.Add(wall);

            var desc = ProjectileDesc.Bullet(
                position: new float3(0f, 50f, 0f),
                velocity: new float3(0f, 0f, 60f),
                radius: 0.05f,
                maxLifetime: 3f
            );
            var bullet = ProjectileFactory.Create(em, in desc);

            var captureEntity = em.CreateEntity();
            em.AddComponentData(
                captureEntity,
                new PlayModeHitCaptureSingleton
                {
                    WatchProjectile = bullet,
                    HitEntity = Entity.Null,
                    HitFound = 0,
                }
            );
            _entities.Add(captureEntity);

            for (var step = 0; step < 30; step++)
            {
                yield return new WaitForFixedUpdate();
                var capture = em.GetComponentData<PlayModeHitCaptureSingleton>(captureEntity);
                if (capture.HitFound != 0)
                {
                    break;
                }
            }

            // EndFixedStepSimulationEntityCommandBufferSystem の再生を待つ
            yield return null;

            var finalCapture = em.GetComponentData<PlayModeHitCaptureSingleton>(captureEntity);
            Assert.That(finalCapture.HitFound, Is.EqualTo(1));
            Assert.That(finalCapture.HitEntity, Is.EqualTo(wall));
            Assert.That(em.Exists(bullet), Is.False);
        }

        [UnityTest]
        public IEnumerator Interop_HitsMovementCharacterMotor_AndResolvesGameObject()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var em = world.EntityManager;

            var motorObj = new GameObject("TargetCharacterMotor");
            motorObj.transform.position = new Vector3(0f, 100f, 6f);
            var motor = motorObj.AddComponent<CharacterMotor>();
            motor.Settings.Gravity = 0f;
            _gameObjects.Add(motorObj);

            // CharacterMotor の Presence Entity 生成と BuildPhysicsWorld を待つ
            yield return new WaitForFixedUpdate();
            yield return null;
            yield return new WaitForFixedUpdate();
            yield return null;

            var desc = ProjectileDesc.Bullet(
                position: new float3(0f, 101f, 0f),
                velocity: new float3(0f, 0f, 60f),
                radius: 0.1f,
                maxLifetime: 3f
            );
            var bullet = ProjectileFactory.Create(em, in desc);

            var captureEntity = em.CreateEntity();
            em.AddComponentData(
                captureEntity,
                new PlayModeHitCaptureSingleton
                {
                    WatchProjectile = bullet,
                    HitEntity = Entity.Null,
                    HitFound = 0,
                }
            );
            _entities.Add(captureEntity);

            for (var step = 0; step < 30; step++)
            {
                yield return new WaitForFixedUpdate();
                var capture = em.GetComponentData<PlayModeHitCaptureSingleton>(captureEntity);
                if (capture.HitFound != 0)
                {
                    break;
                }
            }

            yield return null;

            var finalCapture = em.GetComponentData<PlayModeHitCaptureSingleton>(captureEntity);
            Assert.That(finalCapture.HitFound, Is.EqualTo(1));
            Assert.That(finalCapture.HitEntity, Is.Not.EqualTo(Entity.Null));
            Assert.That(em.HasComponent<PhysicsCollider>(finalCapture.HitEntity), Is.True);
            var hitTransform = em.GetComponentData<LocalTransform>(finalCapture.HitEntity);
            Assert.That(math.distance(hitTransform.Position, (float3)motorObj.transform.position), Is.LessThan(0.5f));
            Assert.That(em.Exists(bullet), Is.False);
        }

        [Test]
        public void Interop_HitsMovementMotorEntityFactoryCharacter_AndResolvesGameObject()
        {
            var targetObj = new GameObject("MotorEntityTarget");
            _gameObjects.Add(targetObj);

            var settings = MotorSettingsBlob.CreateDefault();
            settings.Gravity = 0f;
            var settingsBlob = MotorSettingsBlob.CreateBlob(in settings, Allocator.Persistent);
            _motorBlobs.Add(settingsBlob);

            using var world = new World("MotorInteropTestWorld");
            var em = world.EntityManager;
            var simGroup = world.GetOrCreateSystemManaged<SimulationSystemGroup>();
            var fixedGroup = world.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            var physicsGroup = world.GetOrCreateSystemManaged<PhysicsSystemGroup>();
            var physicsInitGroup = world.GetOrCreateSystemManaged<PhysicsInitializeGroup>();
            var afterPhysicsGroup = world.GetOrCreateSystemManaged<AfterPhysicsSystemGroup>();
            var projectileGroup = world.GetOrCreateSystemManaged<ProjectileSystemGroup>();
            var consumptionGroup = world.GetOrCreateSystemManaged<ProjectileEventConsumptionSystemGroup>();
            var endFixedEcb = world.GetOrCreateSystemManaged<EndFixedStepSimulationEntityCommandBufferSystem>();

            simGroup.AddSystemToUpdateList(fixedGroup);
            fixedGroup.AddSystemToUpdateList(physicsGroup);
            fixedGroup.AddSystemToUpdateList(afterPhysicsGroup);
            fixedGroup.AddSystemToUpdateList(endFixedEcb);
            physicsGroup.AddSystemToUpdateList(physicsInitGroup);
            physicsInitGroup.AddSystemToUpdateList(world.GetOrCreateSystem<BuildPhysicsWorld>());
            afterPhysicsGroup.AddSystemToUpdateList(projectileGroup);
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileBeginStepSystem>());
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileShapeAndHomingSystem>());
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileStepAndSweepSystem>());
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileBeamResolveSystem>());
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileDetonationAndFlushSystem>());
            projectileGroup.AddSystemToUpdateList(consumptionGroup);
            projectileGroup.AddSystemToUpdateList(world.GetOrCreateSystem<ProjectileCleanupSystem>());
            projectileGroup.SortSystems();

            var singleton = ProjectileFactory.EnsureSingleton(em);

            var shape = MotorShapeMeta.CreateCapsule(0.5f, 2.0f, 1.25f);
            var character = MotorEntityFactory.CreateCharacter(
                em,
                new float3(0f, 150f, 6f),
                0f,
                in shape,
                settingsBlob,
                simulateDynamicBody: false
            );
            em.AddComponentData(character, new MovementGameObjectRef { Value = targetObj });

            var desc = ProjectileDesc.Bullet(
                position: new float3(0f, 151f, 0f),
                velocity: new float3(0f, 0f, 100f),
                radius: 0.1f,
                maxLifetime: 3f
            );
            var bullet = ProjectileFactory.Create(em, in desc);

            world.SetTime(new Unity.Core.TimeData(0.1, 0.1f));
            world.GetExistingSystem<BuildPhysicsWorld>().Update(world.Unmanaged);
            projectileGroup.Update();
            endFixedEcb.Update();
            em.CompleteAllTrackedJobs();

            var hits = em.GetBuffer<ProjectileHitEvent>(singleton);
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].HitEntity, Is.EqualTo(character));
            Assert.That(em.HasComponent<MovementGameObjectRef>(hits[0].HitEntity), Is.True);
            Assert.That(
                em.GetComponentData<MovementGameObjectRef>(hits[0].HitEntity).Value.Value,
                Is.EqualTo(targetObj)
            );
            Assert.That(em.Exists(bullet), Is.False);
        }

        [Test]
        public void TimeAdapter_SyncsScaleAndPauseToProjectileTimeScale()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var em = world.EntityManager;
            var singleton = ProjectileFactory.EnsureSingleton(em);

            var channel = new TestTimeChannel();
            using (channel.BindProjectilesTime(world))
            {
                channel.Scale = 0.25f;
                var ts = em.GetComponentData<ProjectileTimeScale>(singleton);
                Assert.That(ts.Scale, Is.EqualTo(0.25f).Within(1e-5f));
                Assert.That(ts.IsPaused, Is.False);

                channel.Pause();
                ts = em.GetComponentData<ProjectileTimeScale>(singleton);
                Assert.That(ts.IsPaused, Is.True);

                channel.Resume();
                ts = em.GetComponentData<ProjectileTimeScale>(singleton);
                Assert.That(ts.IsPaused, Is.False);
            }

            // Dispose 後は同期されない
            channel.Scale = 2.0f;
            var afterDispose = em.GetComponentData<ProjectileTimeScale>(singleton);
            Assert.That(afterDispose.Scale, Is.EqualTo(0.25f).Within(1e-5f));
        }

        [Test]
        public void DebugAdapter_CapturesSnapshotAndExecutesControls()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var em = world.EntityManager;
            var singleton = ProjectileFactory.EnsureSingleton(em);

            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 10f), maxLifetime: 5f);
            ProjectileFactory.Create(em, in desc);
            ProjectileFactory.Create(em, in desc);

            var hub = new DebugHub();
            using (hub.BindProjectilesDebug(world))
            {
                var section = hub.CaptureSection("projectiles");
                Assert.That(section, Is.Not.Null);
                Assert.That(section.Data.HasValue, Is.True);
                Assert.That(section.Data.Value.GetProperty("activeProjectiles").GetInt32(), Is.EqualTo(2));
                Assert.That(section.Data.Value.GetProperty("worldCreated").GetBoolean(), Is.True);

                var scaleResult = hub.SetValue("projectiles.timeScale", 0.5);
                Assert.That(scaleResult.IsSuccess, Is.True);
                Assert.That(em.GetComponentData<ProjectileTimeScale>(singleton).Scale, Is.EqualTo(0.5f).Within(1e-4f));

                var pauseResult = hub.SetValue("projectiles.paused", true);
                Assert.That(pauseResult.IsSuccess, Is.True);
                Assert.That(em.GetComponentData<ProjectileTimeScale>(singleton).IsPaused, Is.True);

                var clearResult = hub.Invoke("projectiles.clearAll");
                Assert.That(clearResult.IsSuccess, Is.True);

                var afterClear = hub.CaptureSection("projectiles");
                Assert.That(afterClear.Data.Value.GetProperty("activeProjectiles").GetInt32(), Is.EqualTo(0));
            }
        }

        [Test]
        public void DebugAdapter_ReadOnlyCapture_DoesNotCreateSingletonInEmptyWorld()
        {
            using var emptyWorld = new World("EmptyDebugCheckWorld");
            var hub = new DebugHub();
            using (hub.BindProjectilesDebug(emptyWorld))
            {
                var section = hub.CaptureSection("projectiles");
                Assert.That(section, Is.Not.Null);
                Assert.That(section.Data.HasValue, Is.True);
                Assert.That(section.Data.Value.GetProperty("worldCreated").GetBoolean(), Is.True);
                Assert.That(section.Data.Value.GetProperty("activeProjectiles").GetInt32(), Is.EqualTo(0));
                Assert.That(section.Data.Value.GetProperty("timeScale").GetDouble(), Is.EqualTo(1.0).Within(1e-5));
                Assert.That(section.Data.Value.GetProperty("paused").GetBoolean(), Is.False);
                Assert.That(
                    ProjectileFactory.TryGetSingletonEntity(emptyWorld.EntityManager, out _),
                    Is.False,
                    "読み取り専用スナップショットでシングルトンが副作用生成されないこと"
                );
            }
        }

        private sealed class TestTimeChannel : TimeChannel
        {
            public TestTimeChannel()
                : base("projectiles-test", "projectiles-test", null) { }
        }
    }
}
