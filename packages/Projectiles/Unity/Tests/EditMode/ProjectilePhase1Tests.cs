using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace UnityKits.Projectiles.Tests
{
    public struct TestDamagePayload : IComponentData
    {
        public float Damage;
        public int Element;
    }

    public struct TestPayloadCaptureSingleton : IComponentData
    {
        public int HitCount;
        public float LastDamage;
        public int LastElement;
        public Entity LastProjectileEntity;
    }

    [UpdateInGroup(typeof(ProjectileEventConsumptionSystemGroup))]
    public partial struct TestPayloadCaptureSystem : ISystem
    {
        private ComponentLookup<TestDamagePayload> _payloadLookup;

        public void OnCreate(ref SystemState state)
        {
            _payloadLookup = state.GetComponentLookup<TestDamagePayload>(true);
            state.RequireForUpdate<ProjectileEventSingleton>();
            state.RequireForUpdate<TestPayloadCaptureSingleton>();
        }

        public void OnUpdate(ref SystemState state)
        {
            _payloadLookup.Update(ref state);
            var hits = SystemAPI.GetSingletonBuffer<ProjectileHitEvent>(true);
            var captureEntity = SystemAPI.GetSingletonEntity<TestPayloadCaptureSingleton>();
            var capture = state.EntityManager.GetComponentData<TestPayloadCaptureSingleton>(captureEntity);

            for (var i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                var source = hit.ProjectileEntity != Entity.Null ? hit.ProjectileEntity : hit.PayloadEntity;
                if (_payloadLookup.TryGetComponent(source, out var payload))
                {
                    capture.HitCount++;
                    capture.LastDamage = payload.Damage;
                    capture.LastElement = payload.Element;
                    capture.LastProjectileEntity = hit.ProjectileEntity;
                }
            }

            state.EntityManager.SetComponentData(captureEntity, capture);
        }
    }

    [TestFixture]
    public sealed class ProjectilePhase1Tests
    {
        private ProjectileTestWorld _testWorld;

        [SetUp]
        public void SetUp()
        {
            _testWorld = new ProjectileTestWorld();
        }

        [TearDown]
        public void TearDown()
        {
            _testWorld?.Dispose();
            _testWorld = null;
        }

        [Test]
        public void HighSpeedBullet_DoesNotTunnelThroughThinWall()
        {
            var wall = _testWorld.CreateStaticBox(new float3(0f, 0f, 5f), new float3(10f, 10f, 0.05f));

            var desc = ProjectileDesc.Bullet(
                position: new float3(0f, 0f, 0f),
                velocity: new float3(0f, 0f, 500f),
                radius: 0f,
                maxLifetime: 2f
            );
            var bullet = ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            _testWorld.Step(0.05f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].HitEntity, Is.EqualTo(wall));
            Assert.That(hits[0].Outcome, Is.EqualTo(ProjectileHitOutcome.Impacted));
            Assert.That(hits[0].Position.z, Is.EqualTo(4.975f).Within(0.05f));
            Assert.That(_testWorld.EntityManager.Exists(bullet), Is.False);
        }

        [Test]
        public void StraightAndParabolicMotion_AppliesGravityAndDrag()
        {
            var desc = ProjectileDesc.Bullet(
                position: new float3(0f, 10f, 0f),
                velocity: new float3(0f, 0f, 20f),
                radius: 0f,
                maxLifetime: 5f
            );
            desc.Gravity = new float3(0f, -10f, 0f);
            desc.Drag = 0.5f;
            var projectile = ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            _testWorld.Step(0.1f);

            var lt = _testWorld.EntityManager.GetComponentData<LocalTransform>(projectile);
            var motion = _testWorld.EntityManager.GetComponentData<ProjectileMotion>(projectile);

            // newVel = (vel + g*dt) * (1 - drag*dt) = (0, -1, 20) * 0.95 = (0, -0.95, 19)
            Assert.That(motion.Velocity.y, Is.EqualTo(-0.95f).Within(1e-4f));
            Assert.That(motion.Velocity.z, Is.EqualTo(19f).Within(1e-4f));
            Assert.That(lt.Position.y, Is.EqualTo(10f - 0.095f).Within(1e-4f));
            Assert.That(lt.Position.z, Is.EqualTo(1.9f).Within(1e-4f));
        }

        [Test]
        public void LifetimeAndDistanceExpiration_DestroyProjectilesWithCorrectReason()
        {
            var timeDesc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 10f), maxLifetime: 0.15f);
            var distDesc = ProjectileDesc.Bullet(new float3(5f, 0f, 0f), new float3(0f, 0f, 100f), maxLifetime: 10f);
            distDesc.MaxDistance = 5f;

            var timeBullet = ProjectileFactory.Create(_testWorld.EntityManager, in timeDesc);
            var distBullet = ProjectileFactory.Create(_testWorld.EntityManager, in distDesc);

            _testWorld.Step(0.1f);

            // distBullet は 10m 進もうとして 5m で距離寿命切れ
            Assert.That(_testWorld.EntityManager.Exists(distBullet), Is.False);
            Assert.That(_testWorld.EntityManager.Exists(timeBullet), Is.True);

            var expired1 = _testWorld.GetExpiredEvents();
            Assert.That(expired1.Length, Is.EqualTo(1));
            Assert.That(expired1[0].ProjectileEntity, Is.EqualTo(distBullet));
            Assert.That(expired1[0].Reason, Is.EqualTo(ProjectileExpireReason.DistanceExpired));

            _testWorld.Step(0.1f);

            // timeBullet は 0.2s >= 0.15s で時間寿命切れ
            Assert.That(_testWorld.EntityManager.Exists(timeBullet), Is.False);
            var expired2 = _testWorld.GetExpiredEvents();
            Assert.That(expired2.Length, Is.EqualTo(1));
            Assert.That(expired2[0].ProjectileEntity, Is.EqualTo(timeBullet));
            Assert.That(expired2[0].Reason, Is.EqualTo(ProjectileExpireReason.LifetimeExpired));
        }

        [Test]
        public void OwnerIsIgnoredDuringIgnoreOwnerDuration()
        {
            var owner = _testWorld.CreateStaticBox(new float3(0f, 0f, 1f), new float3(2f, 2f, 1f));
            var target = _testWorld.CreateStaticBox(new float3(0f, 0f, 6f), new float3(2f, 2f, 1f));

            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 100f), radius: 0.1f, maxLifetime: 2f);
            desc.Owner = owner;
            desc.IgnoreOwnerDuration = 0.2f;
            ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].HitEntity, Is.EqualTo(target));
        }

        [Test]
        public void CustomPayloadComponent_IsReadableInConsumptionGroupBeforeCleanup()
        {
            var consumptionGroup = _testWorld.World.GetExistingSystemManaged<ProjectileEventConsumptionSystemGroup>();
            consumptionGroup.AddSystemToUpdateList(_testWorld.World.GetOrCreateSystem<TestPayloadCaptureSystem>());

            var captureEntity = _testWorld.EntityManager.CreateEntity(typeof(TestPayloadCaptureSingleton));
            var wall = _testWorld.CreateStaticBox(new float3(0f, 0f, 3f), new float3(4f, 4f, 0.5f));

            using var ecb = new EntityCommandBuffer(Allocator.Temp);
            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 60f), radius: 0.05f, maxLifetime: 2f);
            var bullet = ProjectileFactory.Create(ecb, in desc);
            ecb.AddComponent(bullet, new TestDamagePayload { Damage = 42.5f, Element = 3 });
            ecb.Playback(_testWorld.EntityManager);

            _testWorld.Step(0.1f);

            var capture = _testWorld.EntityManager.GetComponentData<TestPayloadCaptureSingleton>(captureEntity);
            Assert.That(capture.HitCount, Is.EqualTo(1));
            Assert.That(capture.LastDamage, Is.EqualTo(42.5f).Within(1e-4f));
            Assert.That(capture.LastElement, Is.EqualTo(3));
            Assert.That(capture.LastProjectileEntity, Is.Not.EqualTo(Entity.Null));
            Assert.That(_testWorld.EntityManager.Exists(capture.LastProjectileEntity), Is.False);
            Assert.That(_testWorld.GetHitEvents()[0].HitEntity, Is.EqualTo(wall));
        }

        [Test]
        public void TimeScalePause_StopsProjectileMovement()
        {
            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 50f), maxLifetime: 2f);
            var bullet = ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            _testWorld.EntityManager.SetComponentData(
                _testWorld.SingletonEntity,
                new ProjectileTimeScale { Scale = 1f, Paused = 1 }
            );

            _testWorld.Step(0.1f);

            var lt = _testWorld.EntityManager.GetComponentData<LocalTransform>(bullet);
            Assert.That(lt.Position.z, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(_testWorld.EntityManager.Exists(bullet), Is.True);
        }
    }
}
