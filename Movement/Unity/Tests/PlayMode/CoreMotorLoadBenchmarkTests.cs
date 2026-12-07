using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using Unity.CharacterController;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.PerformanceTesting;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;
using UnityEngine.Profiling;

namespace UnityKits.Movement.Tests
{
    public sealed class CoreMotorLoadBenchmarkTests
    {
        private const float FixedDt = 0.02f;
        private const int WarmupSteps = 10;
        private const int MeasuredSteps = 30;

        private World _world;
        private readonly List<BlobAssetReference<Collider>> _ownedColliders = new List<BlobAssetReference<Collider>>();
        private BlobAssetReference<MotorSettingsBlob> _crowdSettingsBlob;
        private double _elapsedTime;

        [SetUp]
        public void SetUp()
        {
            _world = new World("MovementCrowdBenchmarkWorld");
            _world.GetOrCreateSystem<BuildPhysicsWorld>();
            _world.GetOrCreateSystem<StoreKinematicCharacterBodyPropertiesSystem>();
            _world.GetOrCreateSystem<MovementPrepareAndCrouchSystem>();
            _world.GetOrCreateSystem<MovementCharacterPhysicsUpdateSystem>();
            _world.EntityManager.CreateSingleton(PhysicsStep.Default);

            var settings = MotorSettingsBlob.CreateDefault();
            settings.CollisionLayers = ~0u;
            _crowdSettingsBlob = MotorSettingsBlob.CreateBlob(in settings, Allocator.Persistent);
            _elapsedTime = 0d;
        }

        [TearDown]
        public void TearDown()
        {
            _world?.Dispose();
            _world = null;
            if (_crowdSettingsBlob.IsCreated)
            {
                _crowdSettingsBlob.Dispose();
            }

            for (var i = 0; i < _ownedColliders.Count; i++)
            {
                if (_ownedColliders[i].IsCreated)
                {
                    _ownedColliders[i].Dispose();
                }
            }

            _ownedColliders.Clear();
        }

        private void CreateStaticSlab(float3 center, float3 size)
        {
            var blob = BoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = size,
                    BevelRadius = 0f,
                }
            );
            _ownedColliders.Add(blob);

            var em = _world.EntityManager;
            var entity = em.CreateEntity();
            em.AddComponentData(entity, LocalTransform.FromPosition(center));
            em.AddComponentData(entity, new LocalToWorld { Value = float4x4.Translate(center) });
            em.AddComponentData(entity, new PhysicsCollider { Value = blob });
            em.AddSharedComponent(entity, new PhysicsWorldIndex());
        }

        private void BuildSteppedArena(float span)
        {
            // Wide stepped floor spanning [-span, +span] on both X and Z with periodic 0.20m step-ups
            CreateStaticSlab(new float3(0f, -0.5f, 0f), new float3(span * 2.5f, 1f, span * 2.5f));
            for (var x = -span; x < span; x += 12f)
            {
                CreateStaticSlab(new float3(x + 4f, 0.1f, 0f), new float3(4f, 0.2f, span * 2.4f));
                CreateStaticSlab(new float3(x + 8f, 0.2f, 0f), new float3(4f, 0.4f, span * 2.4f));
            }
        }

        private void StepOnce()
        {
            _elapsedTime += FixedDt;
            _world.SetTime(new TimeData(_elapsedTime, FixedDt));
            _world.GetExistingSystem<BuildPhysicsWorld>().Update(_world.Unmanaged);
            _world.GetExistingSystem<StoreKinematicCharacterBodyPropertiesSystem>().Update(_world.Unmanaged);
            _world.GetExistingSystem<MovementPrepareAndCrouchSystem>().Update(_world.Unmanaged);
            _world.GetExistingSystem<MovementCharacterPhysicsUpdateSystem>().Update(_world.Unmanaged);
            _world.EntityManager.CompleteAllTrackedJobs();
        }

        [Test, Performance]
        [TestCase(1000)]
        [TestCase(5000)]
        [TestCase(10000)]
        public void CrowdLoadBenchmark_MixedThreeShapes_MeasuresStepTimeAndZeroAllocation(int characterCount)
        {
            var gridSide = (int)math.ceil(math.sqrt(characterCount));
            const float spacing = 2.0f;
            var halfSpan = gridSide * spacing * 0.5f + 10f;
            BuildSteppedArena(halfSpan);

            var capsuleShape = MotorShapeMeta.CreateCapsule(0.5f, 2.0f, 1.25f, crouchEnabled: false);
            var sphereShape = MotorShapeMeta.CreateSphere(0.5f);
            var boxShape = MotorShapeMeta.CreateBox(new float3(1.0f, 2.0f, 1.0f), 1.25f, 0.01f, crouchEnabled: false);

            var em = _world.EntityManager;
            var entities = new NativeArray<Entity>(characterCount, Allocator.Temp);
            var startX = new NativeArray<float>(characterCount, Allocator.Temp);
            var sampleMs = new double[MeasuredSteps];

            try
            {
                var cacheCountBefore = MotorColliderCache.CachedCount;
                for (var i = 0; i < characterCount; i++)
                {
                    var gx = i % gridSide;
                    var gz = i / gridSide;
                    var x = (gx - gridSide * 0.5f) * spacing;
                    var z = (gz - gridSide * 0.5f) * spacing;
                    var shape = (i % 3) switch
                    {
                        1 => sphereShape,
                        2 => boxShape,
                        _ => capsuleShape,
                    };
                    var y = shape.StandingFeetOffsetY + 0.45f;
                    var entity = MotorEntityFactory.CreateCrowdCharacter(
                        em,
                        new float3(x, y, z),
                        90f,
                        in shape,
                        _crowdSettingsBlob
                    );
                    em.SetComponentData(entity, new MotorInput { DesiredDirection = new float3(1f, 0f, 0f) });
                    entities[i] = entity;
                    startX[i] = x;
                }

                var newBlobsCreated = MotorColliderCache.CachedCount - cacheCountBefore;

                // Warmup (includes Burst JIT on first call and initial grounding)
                for (var i = 0; i < WarmupSteps; i++)
                {
                    StepOnce();
                }

                var stepGroup = new SampleGroup($"StepTime_{characterCount}Chars", SampleUnit.Millisecond);
                GC.Collect();
                var monoBefore = Profiler.GetMonoUsedSizeLong();
                var sw = new Stopwatch();

                for (var i = 0; i < MeasuredSteps; i++)
                {
                    sw.Restart();
                    StepOnce();
                    sw.Stop();
                    sampleMs[i] = sw.Elapsed.TotalMilliseconds;
                }

                var monoAfter = Profiler.GetMonoUsedSizeLong();
                var allocPerStep = (double)(monoAfter - monoBefore) / MeasuredSteps;

                for (var i = 0; i < MeasuredSteps; i++)
                {
                    Measure.Custom(stepGroup, sampleMs[i]);
                }

                Array.Sort(sampleMs);
                var sum = 0d;
                for (var i = 0; i < sampleMs.Length; i++)
                {
                    sum += sampleMs[i];
                }

                var meanMs = sum / sampleMs.Length;
                var p95Ms = sampleMs[(int)math.min(sampleMs.Length - 1, math.floor(sampleMs.Length * 0.95))];
                var usPerChar = (meanMs * 1000.0) / characterCount;

                var movedCount = 0;
                var totalAdvance = 0d;
                for (var i = 0; i < characterCount; i++)
                {
                    var dx = em.GetComponentData<LocalTransform>(entities[i]).Position.x - startX[i];
                    totalAdvance += dx;
                    if (dx > 1.0f)
                    {
                        movedCount++;
                    }
                }

                var avgAdvance = totalAdvance / characterCount;
                TestContext.Out.WriteLine(
                    $"[CrowdBenchmark n={characterCount}] mean={meanMs:F2}ms/step, p95={p95Ms:F2}ms/step, perChar={usPerChar:F2}us, "
                        + $"alloc={allocPerStep:F4}B/step, moved={movedCount}/{characterCount} (avgDx={avgAdvance:F2}m), "
                        + $"newCachedBlobs={newBlobsCreated}, totalCachedBlobs={MotorColliderCache.CachedCount}"
                );

                Assert.That(
                    movedCount,
                    Is.EqualTo(characterCount),
                    "All crowd characters must advance across the stepped arena."
                );
                Assert.That(
                    allocPerStep,
                    Is.LessThan(1.0),
                    $"Expected 0 managed allocation per step, got {allocPerStep:F4} bytes."
                );
                Assert.That(
                    newBlobsCreated,
                    Is.LessThanOrEqualTo(3),
                    "Flyweight collider cache must share blobs across all characters."
                );
            }
            finally
            {
                entities.Dispose();
                startX.Dispose();
            }
        }
    }
}
