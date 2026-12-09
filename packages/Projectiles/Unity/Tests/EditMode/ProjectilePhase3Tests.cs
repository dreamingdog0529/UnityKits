using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

namespace UnityKits.Projectiles.Tests
{
    [TestFixture]
    public sealed class ProjectilePhase3Tests
    {
        private const uint WallLayer = 1u << 0;
        private const uint EnemyLayer = 1u << 1;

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
        public void Beam_ZeroBounce_HitsSingleTargetAndProducesSegment()
        {
            var target = _testWorld.CreateStaticBox(new float3(0f, 0f, 10f), new float3(2f, 2f, 1f), WallLayer);

            ProjectileFactory.EnqueueBeam(
                _testWorld.EntityManager,
                new ProjectileBeamRequest
                {
                    Origin = float3.zero,
                    Direction = new float3(0f, 0f, 1f),
                    MaxDistance = 50f,
                    Radius = 0f,
                    CollisionFilter = CollisionFilter.Default,
                    RequestId = 101,
                }
            );

            _testWorld.Step(0.02f);

            var hits = _testWorld.GetHitEvents();
            var segments = _testWorld.GetBeamSegments();

            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].ProjectileEntity, Is.EqualTo(Entity.Null));
            Assert.That(hits[0].HitEntity, Is.EqualTo(target));
            Assert.That(hits[0].Outcome, Is.EqualTo(ProjectileHitOutcome.Impacted));
            Assert.That(hits[0].Distance, Is.EqualTo(9.5f).Within(0.05f));

            Assert.That(segments.Length, Is.EqualTo(1));
            Assert.That(segments[0].RequestId, Is.EqualTo(101));
            Assert.That(segments[0].SegmentIndex, Is.EqualTo(0));
            Assert.That(segments[0].DidHit, Is.EqualTo(1));
            Assert.That(segments[0].Start.z, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(segments[0].End.z, Is.EqualTo(9.5f).Within(0.05f));
        }

        [Test]
        public void Beam_MultiplePiercesAndBounce_ProducesMatchingEventsAndSegments()
        {
            var enemy1 = _testWorld.CreateStaticBox(new float3(0f, 0f, 2f), new float3(2f, 2f, 0.2f), EnemyLayer);
            var enemy2 = _testWorld.CreateStaticBox(new float3(0f, 0f, 4f), new float3(2f, 2f, 0.2f), EnemyLayer);
            var mirror = _testWorld.CreateStaticBox(new float3(0f, 0f, 6f), new float3(6f, 6f, 0.2f), WallLayer);

            ProjectileFactory.EnqueueBeam(
                _testWorld.EntityManager,
                new ProjectileBeamRequest
                {
                    Origin = float3.zero,
                    Direction = new float3(0f, 0f, 1f),
                    MaxDistance = 20f,
                    Radius = 0f,
                    MaxPierces = 2,
                    PierceLayerMask = EnemyLayer,
                    MaxBounces = 1,
                    BounceLayerMask = WallLayer,
                    CollisionFilter = CollisionFilter.Default,
                    RequestId = 202,
                }
            );

            // enemy1 貫通 -> enemy2 貫通 -> mirror 反射 -> 戻って enemy2 に着弾（貫通枠使い切り済み）
            _testWorld.Step(0.02f);

            var hits = _testWorld.GetHitEvents();
            var segments = _testWorld.GetBeamSegments();

            Assert.That(hits.Length, Is.EqualTo(4));
            Assert.That(hits[0].HitEntity, Is.EqualTo(enemy1));
            Assert.That(hits[0].Outcome, Is.EqualTo(ProjectileHitOutcome.Pierced));
            Assert.That(hits[1].HitEntity, Is.EqualTo(enemy2));
            Assert.That(hits[1].Outcome, Is.EqualTo(ProjectileHitOutcome.Pierced));
            Assert.That(hits[2].HitEntity, Is.EqualTo(mirror));
            Assert.That(hits[2].Outcome, Is.EqualTo(ProjectileHitOutcome.Bounced));
            Assert.That(hits[3].HitEntity, Is.EqualTo(enemy2));
            Assert.That(hits[3].Outcome, Is.EqualTo(ProjectileHitOutcome.Impacted));

            Assert.That(segments.Length, Is.EqualTo(4));
            for (var i = 0; i < segments.Length; i++)
            {
                Assert.That(segments[i].RequestId, Is.EqualTo(202));
                Assert.That(segments[i].SegmentIndex, Is.EqualTo(i));
                Assert.That(segments[i].DidHit, Is.EqualTo(1));
            }
        }

        [Test]
        public void Beam_WithRadius_HitsOffsetTarget()
        {
            var target = _testWorld.CreateStaticBox(new float3(0.7f, 0f, 5f), new float3(0.4f, 2f, 0.4f), EnemyLayer);

            ProjectileFactory.EnqueueBeam(
                _testWorld.EntityManager,
                new ProjectileBeamRequest
                {
                    Origin = float3.zero,
                    Direction = new float3(0f, 0f, 1f),
                    MaxDistance = 15f,
                    Radius = 0.6f,
                    CollisionFilter = CollisionFilter.Default,
                    RequestId = 303,
                }
            );

            _testWorld.Step(0.02f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].HitEntity, Is.EqualTo(target));
        }

        [Test]
        public void Beam_PayloadEntity_IsReadableInSharedConsumptionSystem()
        {
            var consumptionGroup = _testWorld.World.GetExistingSystemManaged<ProjectileEventConsumptionSystemGroup>();
            consumptionGroup.AddSystemToUpdateList(_testWorld.World.GetOrCreateSystem<TestPayloadCaptureSystem>());

            var captureEntity = _testWorld.EntityManager.CreateEntity(typeof(TestPayloadCaptureSingleton));
            var payloadEntity = _testWorld.EntityManager.CreateEntity();
            _testWorld.EntityManager.AddComponentData(
                payloadEntity,
                new TestDamagePayload { Damage = 99.5f, Element = 7 }
            );

            var target = _testWorld.CreateStaticBox(new float3(0f, 0f, 8f), new float3(2f, 2f, 1f), EnemyLayer);

            ProjectileFactory.EnqueueBeam(
                _testWorld.EntityManager,
                new ProjectileBeamRequest
                {
                    Origin = float3.zero,
                    Direction = new float3(0f, 0f, 1f),
                    MaxDistance = 30f,
                    PayloadEntity = payloadEntity,
                    CollisionFilter = CollisionFilter.Default,
                    RequestId = 404,
                }
            );

            _testWorld.Step(0.02f);

            var capture = _testWorld.EntityManager.GetComponentData<TestPayloadCaptureSingleton>(captureEntity);
            Assert.That(capture.HitCount, Is.EqualTo(1));
            Assert.That(capture.LastDamage, Is.EqualTo(99.5f).Within(1e-4f));
            Assert.That(capture.LastElement, Is.EqualTo(7));
            Assert.That(capture.LastProjectileEntity, Is.EqualTo(Entity.Null));
            Assert.That(_testWorld.GetHitEvents()[0].HitEntity, Is.EqualTo(target));
        }

        [Test]
        public void Authoring_ToDesc_MapsFieldsCorrectly()
        {
            var go = new GameObject("TestProjectileAuthoring");
            try
            {
                var authoring = go.AddComponent<ProjectileAuthoring>();
                authoring.InitialSpeed = 55f;
                authoring.Gravity = new Vector3(0f, -9.81f, 0f);
                authoring.Radius = 0.25f;
                authoring.TargetRadius = 0.75f;
                authoring.RadiusGrowthRate = 0.5f;
                authoring.SyncTransformScale = true;
                authoring.MaxBounces = 3;
                authoring.BounceLayerMask = WallLayer;
                authoring.MaxPierces = 2;
                authoring.PierceLayerMask = EnemyLayer;
                authoring.Faction = 9u;
                authoring.PayloadId = 123;

                var desc = authoring.ToDesc(new float3(1f, 2f, 3f), new float3(0f, 0f, 1f));
                Assert.That(desc.Position, Is.EqualTo(new float3(1f, 2f, 3f)));
                Assert.That(desc.Velocity.z, Is.EqualTo(55f).Within(1e-4f));
                Assert.That(desc.Gravity.y, Is.EqualTo(-9.81f).Within(1e-4f));
                Assert.That(desc.Radius, Is.EqualTo(0.25f).Within(1e-4f));
                Assert.That(desc.TargetRadius, Is.EqualTo(0.75f).Within(1e-4f));
                Assert.That(desc.RadiusGrowthRate, Is.EqualTo(0.5f).Within(1e-4f));
                Assert.That(desc.SyncTransformScale, Is.True);
                Assert.That(desc.MaxBounces, Is.EqualTo(3));
                Assert.That(desc.BounceLayerMask, Is.EqualTo(WallLayer));
                Assert.That(desc.MaxPierces, Is.EqualTo(2));
                Assert.That(desc.PierceLayerMask, Is.EqualTo(EnemyLayer));
                Assert.That(desc.Faction, Is.EqualTo(9u));
                Assert.That(desc.PayloadId, Is.EqualTo(123));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
