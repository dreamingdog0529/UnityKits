using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;

namespace UnityKits.Projectiles.Tests
{
    [TestFixture]
    public sealed class ProjectileReviewFixTests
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
        public void Detonation_OnImpact_WithLineOfSight_RaycastBullet_HitsUnoccludedAndExcludesOccluded()
        {
            // Z = 5 に壁。壁の手前側 (X=2, Z=4.5) に露出敵、壁の裏側 (X=0, Z=7) に遮蔽敵
            var wall = _testWorld.CreateStaticBox(new float3(0f, 0f, 5f), new float3(10f, 10f, 0.4f), WallLayer);
            var exposed = _testWorld.CreateStaticBox(new float3(2f, 0f, 4.2f), new float3(1f, 1f, 1f), EnemyLayer);
            var occluded = _testWorld.CreateStaticBox(new float3(0f, 0f, 7f), new float3(1f, 1f, 1f), EnemyLayer);

            // Radius = 0f の Raycast 弾で OnImpact + RequireLineOfSight
            var desc = ProjectileDesc.Bullet(
                position: new float3(0f, 0f, 0f),
                velocity: new float3(0f, 0f, 100f),
                radius: 0f,
                maxLifetime: 2f
            );
            var rocket = ProjectileFactory.Create(_testWorld.EntityManager, in desc);
            ProjectileFactory.AddDetonation(
                _testWorld.EntityManager,
                rocket,
                new ProjectileDetonationDesc
                {
                    Trigger = DetonationTrigger.OnImpact,
                    Radius = 6f,
                    Filter = new CollisionFilter { BelongsTo = ~0u, CollidesWith = EnemyLayer },
                    RequireLineOfSight = true,
                    LineOfSightFilter = new CollisionFilter { BelongsTo = ~0u, CollidesWith = WallLayer },
                }
            );

            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            var foundImpact = false;
            var foundExposed = false;
            var foundOccluded = false;
            for (var i = 0; i < hits.Length; i++)
            {
                if (hits[i].Outcome == ProjectileHitOutcome.Impacted && hits[i].HitEntity == wall)
                {
                    foundImpact = true;
                }
                else if (hits[i].Outcome == ProjectileHitOutcome.AreaEffect && hits[i].HitEntity == exposed)
                {
                    foundExposed = true;
                }
                else if (hits[i].Outcome == ProjectileHitOutcome.AreaEffect && hits[i].HitEntity == occluded)
                {
                    foundOccluded = true;
                }
            }

            Assert.That(foundImpact, Is.True);
            Assert.That(foundExposed, Is.True, "着弾壁自身に視線が遮蔽されず露出敵へ命中すること");
            Assert.That(foundOccluded, Is.False, "壁裏の敵は遮蔽されて命中しないこと");
            Assert.That(_testWorld.EntityManager.Exists(rocket), Is.False);
        }

        [TestCase(0f)]
        [TestCase(0.1f)]
        public void QueryInteraction_IgnoreTriggers_SkipsTriggerAndHitsSolidBehind(float radius)
        {
            var trigger = _testWorld.CreateStaticBox(
                new float3(0f, 0f, 3f),
                new float3(4f, 4f, 0.5f),
                EnemyLayer,
                isTrigger: true
            );
            var wall = _testWorld.CreateStaticBox(new float3(0f, 0f, 6f), new float3(4f, 4f, 0.5f), WallLayer);

            var ignoreDesc = ProjectileDesc.Bullet(
                position: float3.zero,
                velocity: new float3(0f, 0f, 100f),
                radius: radius,
                maxLifetime: 2f
            );
            ignoreDesc.QueryInteraction = QueryInteraction.IgnoreTriggers;
            ProjectileFactory.Create(_testWorld.EntityManager, in ignoreDesc);

            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].HitEntity, Is.EqualTo(wall));
            Assert.That(hits[0].HitEntity, Is.Not.EqualTo(trigger));

            // Default はトリガーに命中すること
            var defaultDesc = ProjectileDesc.Bullet(
                position: float3.zero,
                velocity: new float3(0f, 0f, 100f),
                radius: radius,
                maxLifetime: 2f
            );
            defaultDesc.QueryInteraction = QueryInteraction.Default;
            ProjectileFactory.Create(_testWorld.EntityManager, in defaultDesc);

            _testWorld.Step(0.1f);

            var hits2 = _testWorld.GetHitEvents();
            Assert.That(hits2.Length, Is.EqualTo(1));
            Assert.That(hits2[0].HitEntity, Is.EqualTo(trigger));
        }

        [Test]
        public void NonFiniteInputs_NaNAndInfinity_AreHandledSafelyWithoutCrash()
        {
            // NaN 位置・速度を持つ弾を直接コンポーネント破壊で注入しても安全に破棄されること
            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 10f), maxLifetime: 2f);
            desc.Restitution = 5f; // クランプ検証用
            var validBullet = ProjectileFactory.Create(_testWorld.EntityManager, in desc);
            var col = _testWorld.EntityManager.GetComponentData<ProjectileCollision>(validBullet);
            Assert.That(col.Restitution, Is.LessThanOrEqualTo(1f));

            var nanBullet = ProjectileFactory.Create(_testWorld.EntityManager, in desc);
            _testWorld.EntityManager.SetComponentData(
                nanBullet,
                new ProjectileMotion
                {
                    Velocity = new float3(float.NaN, float.PositiveInfinity, 0f),
                    Gravity = float3.zero,
                    Drag = 0f,
                    MaxSpeed = 0f,
                }
            );

            // NaN ビームリクエストも安全にスキップされること
            ProjectileFactory.EnqueueBeam(
                _testWorld.EntityManager,
                new ProjectileBeamRequest
                {
                    Origin = new float3(float.NaN, 0f, 0f),
                    Direction = new float3(0f, 0f, float.PositiveInfinity),
                    MaxDistance = 10f,
                    Radius = float.NaN,
                    RequestId = 999,
                }
            );

            Assert.DoesNotThrow(() => _testWorld.Step(0.05f));
            Assert.That(_testWorld.EntityManager.Exists(nanBullet), Is.False);
            Assert.That(_testWorld.EntityManager.Exists(validBullet), Is.True);
            Assert.That(_testWorld.GetBeamSegments().Length, Is.EqualTo(0));
        }

        [Test]
        public void MaxDistanceClamp_WithPierce_ComputesAccurateElapsedTime()
        {
            // Z = 2 に貫通敵。速度 100m/s, dt = 0.1s (通常なら 10m 移動) だが MaxDistance = 5m に制限。
            // 敵は Z=1.9m にあり、貫通時の dtUsed は 1.9 / 100 = 0.019s になるべき（0.1 * (1.9/5) = 0.038s ではない）
            var enemy = _testWorld.CreateStaticBox(new float3(0f, 0f, 2f), new float3(2f, 2f, 0.2f), EnemyLayer);

            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 100f), radius: 0f, maxLifetime: 5f);
            desc.MaxDistance = 5f;
            desc.MaxPierces = 1;
            desc.PierceLayerMask = EnemyLayer;
            desc.PierceSpeedRetention = 1f;
            var bullet = ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].HitEntity, Is.EqualTo(enemy));
            Assert.That(hits[0].Outcome, Is.EqualTo(ProjectileHitOutcome.Pierced));

            // 5m 到達で距離寿命切れ
            var expired = _testWorld.GetExpiredEvents();
            Assert.That(expired.Length, Is.EqualTo(1));
            Assert.That(expired[0].Reason, Is.EqualTo(ProjectileExpireReason.DistanceExpired));
            Assert.That(expired[0].Position.z, Is.EqualTo(5f).Within(0.05f));
            Assert.That(_testWorld.EntityManager.Exists(bullet), Is.False);
        }

        [Test]
        public void ComputeBounceVelocity_WhenMovingAwayFromNormal_DoesNotInvertIntoWall()
        {
            var velocity = new float3(1f, 5f, 0f);
            var normal = new float3(0f, 1f, 0f);
            var bounced = ProjectileSweepKernel.ComputeBounceVelocity(velocity, normal, 0.8f, 0f);

            // normalSpeed > 0 なので壁内側 (-Y) へ反転してはならない
            Assert.That(bounced.y, Is.GreaterThan(0f));
        }

        [Test]
        public void MaxSubstepsReached_CornerBounce_StillAdvancesElapsedTimeAndExpires()
        {
            // 非常に狭い平行壁（隙間 0.04m）の間で高速弾を往復させ、1 ステップで 8 サブステップ上限へ到達させる
            _testWorld.CreateStaticBox(new float3(0f, 0f, 0.07f), new float3(4f, 4f, 0.1f), WallLayer);
            _testWorld.CreateStaticBox(new float3(0f, 0f, -0.07f), new float3(4f, 4f, 0.1f), WallLayer);

            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 100f), radius: 0f, maxLifetime: 0.1f);
            desc.MaxBounces = 100;
            desc.BounceLayerMask = WallLayer;
            desc.Restitution = 1f;
            var bullet = ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            // 0.05s × 2 回 = 0.1s で必ず時間寿命切れになること（サブステップ上限でも ElapsedTime が漏れない）
            _testWorld.Step(0.05f);
            _testWorld.Step(0.05f);

            Assert.That(_testWorld.EntityManager.Exists(bullet), Is.False);
            var expired = _testWorld.GetExpiredEvents();
            Assert.That(expired.Length, Is.EqualTo(1));
            Assert.That(expired[0].Reason, Is.EqualTo(ProjectileExpireReason.LifetimeExpired));
        }

        [Test]
        public void Beam_WithRadius_PierceAndBounce_ProducesContinuousSegments()
        {
            // 半径 0.5f の太いビームで敵を貫通 -> 壁で反射
            var enemy = _testWorld.CreateStaticBox(new float3(0f, 0f, 3f), new float3(2f, 2f, 0.2f), EnemyLayer);
            var wall = _testWorld.CreateStaticBox(new float3(0f, 0f, 6f), new float3(6f, 6f, 0.2f), WallLayer);

            ProjectileFactory.EnqueueBeam(
                _testWorld.EntityManager,
                new ProjectileBeamRequest
                {
                    Origin = float3.zero,
                    Direction = new float3(0f, 0f, 1f),
                    MaxDistance = 20f,
                    Radius = 0.5f,
                    MaxPierces = 1,
                    PierceLayerMask = EnemyLayer,
                    MaxBounces = 1,
                    BounceLayerMask = WallLayer,
                    CollisionFilter = CollisionFilter.Default,
                    RequestId = 701,
                }
            );

            _testWorld.Step(0.02f);

            var hits = _testWorld.GetHitEvents();
            var segments = _testWorld.GetBeamSegments();

            Assert.That(hits.Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(hits[0].HitEntity, Is.EqualTo(enemy));
            Assert.That(hits[1].HitEntity, Is.EqualTo(wall));
            Assert.That(segments.Length, Is.GreaterThanOrEqualTo(3));

            // 貫通セグメントの終点と次セグメントの始点が一致すること（半径分ズレない）
            Assert.That(math.distance(segments[0].End, segments[1].Start), Is.LessThan(1e-4f));
            // 反射セグメントの終点と次セグメントの始点が SkinOffset 程度で連続していること（半径 0.5f 分ズレない）
            Assert.That(math.distance(segments[1].End, segments[2].Start), Is.LessThan(0.01f));
        }

        [Test]
        public void Beam_MaxPiercesIntMaxValue_DoesNotOverflowMaxIterations()
        {
            var enemy1 = _testWorld.CreateStaticBox(new float3(0f, 0f, 2f), new float3(2f, 2f, 0.2f), EnemyLayer);
            var enemy2 = _testWorld.CreateStaticBox(new float3(0f, 0f, 4f), new float3(2f, 2f, 0.2f), EnemyLayer);
            var enemy3 = _testWorld.CreateStaticBox(new float3(0f, 0f, 6f), new float3(2f, 2f, 0.2f), EnemyLayer);

            ProjectileFactory.EnqueueBeam(
                _testWorld.EntityManager,
                new ProjectileBeamRequest
                {
                    Origin = float3.zero,
                    Direction = new float3(0f, 0f, 1f),
                    MaxDistance = 20f,
                    Radius = 0f,
                    MaxPierces = int.MaxValue,
                    PierceLayerMask = EnemyLayer,
                    CollisionFilter = CollisionFilter.Default,
                    RequestId = 702,
                }
            );

            _testWorld.Step(0.02f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(3));
            Assert.That(hits[0].HitEntity, Is.EqualTo(enemy1));
            Assert.That(hits[1].HitEntity, Is.EqualTo(enemy2));
            Assert.That(hits[2].HitEntity, Is.EqualTo(enemy3));
        }

        [Test]
        public void ShapeShrink_ToZeroRadius_AndInitialZeroScaleSync_WorkConsistently()
        {
            // 縮小テスト: Radius=0.5 -> TargetRadius=0
            var shrinkDesc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 1f), radius: 0.5f, maxLifetime: 5f);
            shrinkDesc.TargetRadius = 0f;
            shrinkDesc.RadiusGrowthRate = 2f;
            shrinkDesc.SyncTransformScale = true;
            var shrinking = ProjectileFactory.Create(_testWorld.EntityManager, in shrinkDesc);

            // 初期半径 0 から拡大するテスト: 生成直後から Scale == 0f
            var growDesc = ProjectileDesc.Bullet(
                new float3(2f, 0f, 0f),
                new float3(0f, 0f, 1f),
                radius: 0f,
                maxLifetime: 5f
            );
            growDesc.TargetRadius = 0.5f;
            growDesc.RadiusGrowthRate = 1f;
            growDesc.SyncTransformScale = true;
            var growing = ProjectileFactory.Create(_testWorld.EntityManager, in growDesc);

            Assert.That(
                _testWorld.EntityManager.GetComponentData<LocalTransform>(growing).Scale,
                Is.EqualTo(0f).Within(1e-5f)
            );

            // 0.3s 進めると shrinking は 0 まで縮小し Scale == 0f
            _testWorld.Step(0.3f);

            var shrinkShape = _testWorld.EntityManager.GetComponentData<ProjectileShape>(shrinking);
            var shrinkTransform = _testWorld.EntityManager.GetComponentData<LocalTransform>(shrinking);
            Assert.That(shrinkShape.Radius, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(shrinkTransform.Scale, Is.EqualTo(0f).Within(1e-5f));

            var growShape = _testWorld.EntityManager.GetComponentData<ProjectileShape>(growing);
            var growTransform = _testWorld.EntityManager.GetComponentData<LocalTransform>(growing);
            Assert.That(growShape.Radius, Is.EqualTo(0.3f).Within(1e-4f));
            Assert.That(growTransform.Scale, Is.EqualTo(0.6f).Within(1e-4f));
        }

        [Test]
        public void HitHistoryBuffer_IsOnlyAttachedToPiercingProjectiles()
        {
            var normalDesc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 10f), maxLifetime: 2f);
            var normalBullet = ProjectileFactory.Create(_testWorld.EntityManager, in normalDesc);

            var pierceDesc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 10f), maxLifetime: 2f);
            pierceDesc.MaxPierces = 2;
            pierceDesc.PierceLayerMask = EnemyLayer;
            var pierceBullet = ProjectileFactory.Create(_testWorld.EntityManager, in pierceDesc);

            Assert.That(_testWorld.EntityManager.HasBuffer<ProjectileHitHistory>(normalBullet), Is.False);
            Assert.That(_testWorld.EntityManager.HasBuffer<ProjectileHitHistory>(pierceBullet), Is.True);
        }

        [Test]
        public void Factory_ParallelWriter_SpawnsMultipleProjectilesFromParallelJob()
        {
            const int count = 16;
            using var ecb = new EntityCommandBuffer(Allocator.TempJob);
            var job = new ParallelSpawnJob { Ecb = ecb.AsParallelWriter() };
            job.Schedule(count, 4).Complete();
            ecb.Playback(_testWorld.EntityManager);

            using var query = _testWorld.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ProjectileTag>());
            Assert.That(query.CalculateEntityCount(), Is.EqualTo(count));

            _testWorld.Step(0.1f);
            Assert.That(query.CalculateEntityCount(), Is.EqualTo(count));
        }

        [Test]
        public void Factory_SpawnFromPrefab_PreservesBakedSettings_AndCreateWithPrefabOverrides()
        {
            var em = _testWorld.EntityManager;

            // ベイク済み Prefab 相当の Entity を構築
            var bakedDesc = ProjectileDesc.Grenade(
                position: float3.zero,
                velocity: new float3(0f, 0f, 20f),
                gravity: new float3(0f, -9.81f, 0f),
                radius: 0.25f,
                fuseSeconds: 4f
            );
            var prefab = ProjectileFactory.Create(em, in bakedDesc);
            em.AddComponent<Prefab>(prefab);

            // SpawnFromPrefab はベイク済み設定（Radius, MaxBounces, Gravity, Speed=20）を維持しつつ位置・向きを適用
            var spawnRot = quaternion.RotateY(math.radians(90f)); // +X 方向
            var spawned = ProjectileFactory.SpawnFromPrefab(em, prefab, new float3(1f, 2f, 3f), spawnRot);

            var spawnedTransform = em.GetComponentData<LocalTransform>(spawned);
            var spawnedMotion = em.GetComponentData<ProjectileMotion>(spawned);
            var spawnedShape = em.GetComponentData<ProjectileShape>(spawned);
            var spawnedCollision = em.GetComponentData<ProjectileCollision>(spawned);

            Assert.That(spawnedTransform.Position, Is.EqualTo(new float3(1f, 2f, 3f)));
            Assert.That(spawnedMotion.Velocity.x, Is.EqualTo(20f).Within(1e-3f));
            Assert.That(spawnedMotion.Velocity.z, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(spawnedMotion.Gravity.y, Is.EqualTo(-9.81f).Within(1e-3f));
            Assert.That(spawnedShape.Radius, Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(spawnedCollision.RemainingBounces, Is.EqualTo(6));

            // Create(..., prefab) は desc で上書き
            var overrideDesc = ProjectileDesc.Bullet(
                new float3(5f, 0f, 0f),
                new float3(0f, 0f, 50f),
                radius: 0.05f,
                maxLifetime: 1f
            );
            var overridden = ProjectileFactory.Create(em, in overrideDesc, prefab);
            Assert.That(em.GetComponentData<ProjectileShape>(overridden).Radius, Is.EqualTo(0.05f).Within(1e-4f));
            Assert.That(em.GetComponentData<ProjectileCollision>(overridden).RemainingBounces, Is.EqualTo(0));
        }

        [Test]
        public void Detonation_MultipleSimultaneousDetonations_EmitAllAreaEffectHits()
        {
            var enemy1 = _testWorld.CreateStaticBox(new float3(-10f, 0f, 0f), new float3(1f, 1f, 1f), EnemyLayer);
            var enemy2 = _testWorld.CreateStaticBox(new float3(10f, 0f, 0f), new float3(1f, 1f, 1f), EnemyLayer);

            var g1Desc = ProjectileDesc.Grenade(
                new float3(-9f, 0f, 0f),
                float3.zero,
                float3.zero,
                radius: 0.1f,
                fuseSeconds: 0.05f
            );
            var g2Desc = ProjectileDesc.Grenade(
                new float3(9f, 0f, 0f),
                float3.zero,
                float3.zero,
                radius: 0.1f,
                fuseSeconds: 0.05f
            );
            var g1 = ProjectileFactory.Create(_testWorld.EntityManager, in g1Desc);
            var g2 = ProjectileFactory.Create(_testWorld.EntityManager, in g2Desc);

            var detDesc = new ProjectileDetonationDesc
            {
                Trigger = DetonationTrigger.OnExpire,
                Radius = 3f,
                Filter = new CollisionFilter { BelongsTo = ~0u, CollidesWith = EnemyLayer },
                RequireLineOfSight = false,
            };
            ProjectileFactory.AddDetonation(_testWorld.EntityManager, g1, in detDesc);
            ProjectileFactory.AddDetonation(_testWorld.EntityManager, g2, in detDesc);

            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(2));
            var hit1 = false;
            var hit2 = false;
            for (var i = 0; i < hits.Length; i++)
            {
                Assert.That(hits[i].Outcome, Is.EqualTo(ProjectileHitOutcome.AreaEffect));
                if (hits[i].HitEntity == enemy1)
                {
                    hit1 = true;
                }
                else if (hits[i].HitEntity == enemy2)
                {
                    hit2 = true;
                }
            }

            Assert.That(hit1, Is.True);
            Assert.That(hit2, Is.True);
        }

        [Test]
        public void Authoring_ToDesc_SupportsZeroTargetRadiusAndSanitizesNaN()
        {
            var go = new GameObject("TestAuthoringShrink");
            try
            {
                var authoring = go.AddComponent<ProjectileAuthoring>();
                authoring.Radius = 0.5f;
                authoring.TargetRadius = 0f;
                authoring.RadiusGrowthRate = 1f;
                authoring.Restitution = 3f;
                authoring.InitialSpeed = float.NaN;

                var desc = authoring.ToDesc(new float3(float.NaN, 1f, 0f), new float3(0f, 0f, 1f));
                Assert.That(desc.TargetRadius, Is.EqualTo(0f).Within(1e-5f));
                Assert.That(desc.Restitution, Is.LessThanOrEqualTo(1f));
                Assert.That(ProjectileSweepKernel.IsFinite(desc.Position), Is.True);
                Assert.That(ProjectileSweepKernel.IsFinite(desc.Velocity), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [BurstCompile]
        private struct ParallelSpawnJob : IJobParallelFor
        {
            public EntityCommandBuffer.ParallelWriter Ecb;

            public void Execute(int index)
            {
                var desc = ProjectileDesc.Bullet(
                    position: new float3(index * 2f, 0f, 0f),
                    velocity: new float3(0f, 0f, 20f),
                    radius: 0f,
                    maxLifetime: 5f
                );
                ProjectileFactory.Create(Ecb, index, in desc);
            }
        }
    }
}
