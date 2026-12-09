using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace UnityKits.Projectiles.Tests
{
    [TestFixture]
    public sealed class ProjectilePhase2Tests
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
        public void SingleStep_MultipleBouncesBetweenParallelWalls()
        {
            var wallPosZ = _testWorld.CreateStaticBox(new float3(0f, 0f, 2f), new float3(10f, 10f, 0.2f), WallLayer);
            var wallNegZ = _testWorld.CreateStaticBox(new float3(0f, 0f, -2f), new float3(10f, 10f, 0.2f), WallLayer);

            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 100f), radius: 0f, maxLifetime: 5f);
            desc.MaxBounces = 2;
            desc.BounceLayerMask = WallLayer;
            desc.Restitution = 1f;
            desc.BounceDamping = 0f;
            var bullet = ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            // 100m/s * 0.1s = 10m: +Z(1.9m) で反射1 -> -Z(-1.9m) で反射2 -> +Z(1.9m) で着弾
            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(3));
            Assert.That(hits[0].HitEntity, Is.EqualTo(wallPosZ));
            Assert.That(hits[0].Outcome, Is.EqualTo(ProjectileHitOutcome.Bounced));
            Assert.That(hits[0].BounceIndex, Is.EqualTo(1));
            Assert.That(hits[1].HitEntity, Is.EqualTo(wallNegZ));
            Assert.That(hits[1].Outcome, Is.EqualTo(ProjectileHitOutcome.Bounced));
            Assert.That(hits[1].BounceIndex, Is.EqualTo(2));
            Assert.That(hits[2].HitEntity, Is.EqualTo(wallPosZ));
            Assert.That(hits[2].Outcome, Is.EqualTo(ProjectileHitOutcome.Impacted));
            Assert.That(_testWorld.EntityManager.Exists(bullet), Is.False);
        }

        [Test]
        public void SingleStep_MultiplePiercesWithSpeedRetention_AndNoDoubleHit()
        {
            var enemy1 = _testWorld.CreateStaticBox(new float3(0f, 0f, 2f), new float3(2f, 2f, 0.4f), EnemyLayer);
            var enemy2 = _testWorld.CreateStaticBox(new float3(0f, 0f, 4f), new float3(2f, 2f, 0.4f), EnemyLayer);
            var enemy3 = _testWorld.CreateStaticBox(new float3(0f, 0f, 6f), new float3(2f, 2f, 0.4f), EnemyLayer);

            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 100f), radius: 0f, maxLifetime: 5f);
            desc.MaxPierces = 2;
            desc.PierceLayerMask = EnemyLayer;
            desc.PierceSpeedRetention = 0.8f;
            var bullet = ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(3));
            Assert.That(hits[0].HitEntity, Is.EqualTo(enemy1));
            Assert.That(hits[0].Outcome, Is.EqualTo(ProjectileHitOutcome.Pierced));
            Assert.That(hits[0].PierceIndex, Is.EqualTo(1));
            Assert.That(hits[1].HitEntity, Is.EqualTo(enemy2));
            Assert.That(hits[1].Outcome, Is.EqualTo(ProjectileHitOutcome.Pierced));
            Assert.That(hits[1].PierceIndex, Is.EqualTo(2));
            Assert.That(hits[1].IncomingVelocity.z, Is.EqualTo(80f).Within(1e-3f));
            Assert.That(hits[2].HitEntity, Is.EqualTo(enemy3));
            Assert.That(hits[2].Outcome, Is.EqualTo(ProjectileHitOutcome.Impacted));
            Assert.That(hits[2].IncomingVelocity.z, Is.EqualTo(64f).Within(1e-3f));
            Assert.That(_testWorld.EntityManager.Exists(bullet), Is.False);
        }

        [Test]
        public void CompositeLayers_PiercesEnemyAndBouncesOffWall()
        {
            var enemy = _testWorld.CreateStaticBox(new float3(0f, 0f, 2f), new float3(2f, 2f, 0.2f), EnemyLayer);
            var wall = _testWorld.CreateStaticBox(new float3(0f, 0f, 4f), new float3(10f, 10f, 0.2f), WallLayer);

            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 100f), radius: 0f, maxLifetime: 5f);
            desc.MaxPierces = 1;
            desc.PierceLayerMask = EnemyLayer;
            desc.PierceSpeedRetention = 1f;
            desc.MaxBounces = 1;
            desc.BounceLayerMask = WallLayer;
            desc.Restitution = 1f;
            ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            // 敵を貫通(Pierced) -> 壁で反射(Bounced, 履歴クリア) -> 戻ってきて同じ敵に着弾(Impacted)
            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(3));
            Assert.That(hits[0].HitEntity, Is.EqualTo(enemy));
            Assert.That(hits[0].Outcome, Is.EqualTo(ProjectileHitOutcome.Pierced));
            Assert.That(hits[1].HitEntity, Is.EqualTo(wall));
            Assert.That(hits[1].Outcome, Is.EqualTo(ProjectileHitOutcome.Bounced));
            Assert.That(hits[2].HitEntity, Is.EqualTo(enemy));
            Assert.That(hits[2].Outcome, Is.EqualTo(ProjectileHitOutcome.Impacted));
        }

        [Test]
        public void GrowingRadius_HitsOffsetTargetAfterExpansion_AndSyncsScale()
        {
            // X = 1.0, Z = 8.0 に配置。初期半径 0.1 では当たらないが、半径 0.8 まで拡大すると当たる
            var target = _testWorld.CreateStaticBox(new float3(1.0f, 0f, 8f), new float3(0.6f, 2f, 0.6f), EnemyLayer);

            var desc = ProjectileDesc.Bullet(float3.zero, new float3(0f, 0f, 10f), radius: 0.1f, maxLifetime: 5f);
            desc.TargetRadius = 0.8f;
            desc.RadiusGrowthRate = 1.0f;
            desc.SyncTransformScale = true;
            var bullet = ProjectileFactory.Create(_testWorld.EntityManager, in desc);

            // 0.7s 進めると半径 0.8（Scale 1.6）、Z=7.0 へ到達
            for (var i = 0; i < 7; i++)
            {
                _testWorld.Step(0.1f);
            }

            Assert.That(_testWorld.EntityManager.Exists(bullet), Is.True);
            var shape = _testWorld.EntityManager.GetComponentData<ProjectileShape>(bullet);
            var lt = _testWorld.EntityManager.GetComponentData<LocalTransform>(bullet);
            Assert.That(shape.Radius, Is.EqualTo(0.8f).Within(1e-3f));
            Assert.That(lt.Scale, Is.EqualTo(1.6f).Within(1e-3f));

            // 次の 0.1s で Z=8.0 付近を通過し、拡大した半径 0.8 で X=1.0 の箱(X=[0.7, 1.3])に命中
            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].HitEntity, Is.EqualTo(target));
            Assert.That(_testWorld.EntityManager.Exists(bullet), Is.False);
        }

        [Test]
        public void HomingMissile_TurnsTowardsTargetAndHits()
        {
            var target = _testWorld.CreateStaticBox(new float3(5f, 0f, 6f), new float3(1.5f, 1.5f, 1.5f), EnemyLayer);

            var desc = ProjectileDesc.HomingMissile(
                position: float3.zero,
                initialVelocity: new float3(0f, 0f, 15f),
                maxSpeed: 20f,
                radius: 0.2f,
                maxLifetime: 5f
            );
            var missile = ProjectileFactory.Create(_testWorld.EntityManager, in desc);
            ProjectileFactory.AddHoming(
                _testWorld.EntityManager,
                missile,
                new ProjectileHomingDesc
                {
                    TargetEntity = target,
                    TurnRateRadians = math.radians(360f),
                    ActivationDelay = 0f,
                    MaxLockAngleRadians = math.radians(150f),
                    LoseTargetBehavior = HomingLostBehavior.ContinueStraight,
                }
            );

            var hitTarget = false;
            for (var i = 0; i < 40; i++)
            {
                _testWorld.Step(0.05f);
                var hits = _testWorld.GetHitEvents();
                if (hits.Length > 0)
                {
                    Assert.That(hits[0].HitEntity, Is.EqualTo(target));
                    hitTarget = true;
                    break;
                }
            }

            Assert.That(hitTarget, Is.True);
            Assert.That(_testWorld.EntityManager.Exists(missile), Is.False);
        }

        [Test]
        public void HomingMissile_WhenTargetDestroyed_TransitionsCleanlyWithoutException()
        {
            var target = _testWorld.CreateStaticBox(new float3(5f, 0f, 10f), new float3(1f, 1f, 1f), EnemyLayer);

            var desc = ProjectileDesc.HomingMissile(
                position: float3.zero,
                initialVelocity: new float3(0f, 0f, 10f),
                maxSpeed: 10f,
                radius: 0.1f,
                maxLifetime: 5f
            );
            var missile = ProjectileFactory.Create(_testWorld.EntityManager, in desc);
            ProjectileFactory.AddHoming(
                _testWorld.EntityManager,
                missile,
                new ProjectileHomingDesc
                {
                    TargetEntity = target,
                    TurnRateRadians = math.radians(180f),
                    ActivationDelay = 0f,
                    MaxLockAngleRadians = math.radians(180f),
                    LoseTargetBehavior = HomingLostBehavior.ContinueStraight,
                }
            );

            _testWorld.Step(0.05f);
            Assert.That(_testWorld.EntityManager.IsComponentEnabled<ProjectileHoming>(missile), Is.True);

            // ターゲットを途中破棄
            _testWorld.EntityManager.DestroyEntity(target);
            _testWorld.Step(0.05f);

            Assert.That(_testWorld.EntityManager.Exists(missile), Is.True);
            Assert.That(_testWorld.EntityManager.IsComponentEnabled<ProjectileHoming>(missile), Is.False);
        }

        [Test]
        public void GrenadeDetonation_OnExpire_ExcludesOccludedTargetWithLineOfSight()
        {
            // 原点で起爆。exposed は +X 方向 3m、wall は -X 方向 2m、occluded は -X 方向 4m（壁の裏）
            var exposed = _testWorld.CreateStaticBox(new float3(3f, 0f, 0f), new float3(1f, 1f, 1f), EnemyLayer);
            var wall = _testWorld.CreateStaticBox(new float3(-2f, 0f, 0f), new float3(0.4f, 4f, 4f), WallLayer);
            var occluded = _testWorld.CreateStaticBox(new float3(-4f, 0f, 0f), new float3(1f, 1f, 1f), EnemyLayer);

            var desc = ProjectileDesc.Grenade(
                position: float3.zero,
                velocity: float3.zero,
                gravity: float3.zero,
                radius: 0.15f,
                fuseSeconds: 0.05f
            );
            var grenade = ProjectileFactory.Create(_testWorld.EntityManager, in desc);
            ProjectileFactory.AddDetonation(
                _testWorld.EntityManager,
                grenade,
                new ProjectileDetonationDesc
                {
                    Trigger = DetonationTrigger.OnExpire,
                    Radius = 6f,
                    Filter = new CollisionFilter { BelongsTo = ~0u, CollidesWith = EnemyLayer },
                    RequireLineOfSight = true,
                    LineOfSightFilter = new CollisionFilter { BelongsTo = ~0u, CollidesWith = WallLayer },
                }
            );

            _testWorld.Step(0.1f);

            var hits = _testWorld.GetHitEvents();
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].HitEntity, Is.EqualTo(exposed));
            Assert.That(hits[0].HitEntity, Is.Not.EqualTo(occluded));
            Assert.That(hits[0].HitEntity, Is.Not.EqualTo(wall));
            Assert.That(hits[0].Outcome, Is.EqualTo(ProjectileHitOutcome.AreaEffect));
            Assert.That(_testWorld.EntityManager.Exists(grenade), Is.False);
        }
    }
}
