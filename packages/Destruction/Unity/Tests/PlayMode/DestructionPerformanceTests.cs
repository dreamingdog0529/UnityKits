using System;
using System.Diagnostics;
using NUnit.Framework;
using Unity.Burst;
using Unity.Mathematics;
using Unity.PerformanceTesting;

namespace UnityKits.Destruction.Tests.PlayMode
{
    [TestFixture]
    public sealed class DestructionPerformanceTests
    {
        private const float FixedDt = 1f / 60f;
        private const float FloorY = 0f;
        private const float FloorHalfExtentXZ = 200f;
        private const float FloorHalfExtentY = 0.5f;
        private const float ChunkSize = 1f;
        private const float ClusterSpacingPadding = 4f;
        private const float WarmupPositionX = 120f;
        private const int WarmupGridSide = 2;
        private const int WarmupSteps = 4;
        private const int MeasuredSteps = 20;
        private const int SecondWaveStepIndex = 5;
        private const float BlastStrainAmount = 60f;
        private const float BlastImpulseStrength = 6f;
        private const double MaxMeanStepTimeMs = 50.0;
        private const double P95Percentile = 0.95;

        [Test, Performance]
        [TestCase(3, 4)]
        [TestCase(4, 4)]
        [TestCase(5, 4)]
        public void SimultaneousMultiClusterDestruction_MeasuresStepTimeAndAllocations(int gridSide, int clusterCount)
        {
            var prevSyncBurst = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;

            try
            {
                using var testWorld = new DestructionPlayModeTestWorld($"DestructionPerf_{gridSide}x{clusterCount}");
                var em = testWorld.EntityManager;
                testWorld.CreateStaticFloor(FloorY, new float3(FloorHalfExtentXZ, FloorHalfExtentY, FloorHalfExtentXZ));

                RunWarmup(testWorld);

                var spacing = gridSide * ChunkSize + ClusterSpacingPadding;
                var clusterHeightCenter = gridSide * ChunkSize * 0.5f;
                var startX = -((clusterCount - 1) * spacing * 0.5f);

                var handles = new RuntimeClusterHandle[clusterCount];
                var centers = new float3[clusterCount];
                var settings = ClusterCreationSettings.Default;
                settings.IsStaticCluster = true;

                for (var i = 0; i < clusterCount; i++)
                {
                    var center = new float3(startX + i * spacing, clusterHeightCenter, 0f);
                    centers[i] = center;
                    settings.WorldPosition = center;

                    handles[i] = testWorld.Track(
                        DestructionFactory.CreateGridCluster(
                            em,
                            new int3(gridSide, gridSide, gridSide),
                            new float3(ChunkSize),
                            settings,
                            anchorBottomLayer: true,
                            chunkMass: DestructionConstants.DefaultChunkMass,
                            strainThreshold: DestructionConstants.DefaultStrainThreshold
                        )
                    );
                }

                var blastRadius = gridSide * ChunkSize * 0.55f;
                var sampleMs = new double[MeasuredSteps];

                GC.Collect();
                var allocBefore = GC.GetAllocatedBytesForCurrentThread();

                for (var step = 0; step < MeasuredSteps; step++)
                {
                    if (step == 0 || step == SecondWaveStepIndex)
                    {
                        var yOffset = step == 0 ? ChunkSize * 0.5f : -ChunkSize * 0.25f;
                        for (var c = 0; c < clusterCount; c++)
                        {
                            testWorld.SpawnSphereField(
                                centers[c] + new float3(0f, yOffset, 0f),
                                blastRadius,
                                BlastStrainAmount,
                                BlastImpulseStrength
                            );
                        }
                    }

                    var startTick = Stopwatch.GetTimestamp();
                    testWorld.StepWithPhysics(FixedDt);
                    var endTick = Stopwatch.GetTimestamp();
                    sampleMs[step] = (endTick - startTick) * 1000.0 / Stopwatch.Frequency;
                }

                var allocAfter = GC.GetAllocatedBytesForCurrentThread();
                var totalAllocBytes = allocAfter - allocBefore;
                var allocPerStep = (double)totalAllocBytes / MeasuredSteps;

                var totalChunks = gridSide * gridSide * gridSide * clusterCount;
                var stepGroup = new SampleGroup(
                    $"DestructionStep_{gridSide}x{gridSide}x{gridSide}_x{clusterCount}",
                    SampleUnit.Millisecond
                );
                var allocGroup = new SampleGroup(
                    $"DestructionAlloc_{gridSide}x{gridSide}x{gridSide}_x{clusterCount}",
                    SampleUnit.Byte
                );

                var sumMs = 0.0;
                var maxMs = 0.0;
                for (var i = 0; i < MeasuredSteps; i++)
                {
                    Measure.Custom(stepGroup, sampleMs[i]);
                    sumMs += sampleMs[i];
                    if (sampleMs[i] > maxMs)
                    {
                        maxMs = sampleMs[i];
                    }
                }

                Measure.Custom(allocGroup, allocPerStep);

                Array.Sort(sampleMs);
                var meanMs = sumMs / MeasuredSteps;
                var p95Index = (int)math.min(sampleMs.Length - 1, math.floor(sampleMs.Length * P95Percentile));
                var p95Ms = sampleMs[p95Index];

                var detachedCount = 0;
                for (var c = 0; c < clusterCount; c++)
                {
                    var chunks = em.GetBuffer<ClusterChunkElement>(handles[c].ClusterEntity);
                    for (var i = 0; i < chunks.Length; i++)
                    {
                        if (chunks[i].State == ChunkState.Detached)
                        {
                            detachedCount++;
                        }
                    }
                }

                var report =
                    $"[DestructionPerf] grid={gridSide}x{gridSide}x{gridSide} x {clusterCount} clusters "
                    + $"({totalChunks} chunks): mean={meanMs:F3} ms/step, p95={p95Ms:F3} ms/step, "
                    + $"max={maxMs:F3} ms/step, alloc={totalAllocBytes} B total ({allocPerStep:F1} B/step), "
                    + $"detached={detachedCount}/{totalChunks}";
                UnityEngine.Debug.Log(report);
                TestContext.Out.WriteLine(report);

                Assert.That(detachedCount, Is.GreaterThan(0), "Multi-cluster destruction must detach chunks.");
                Assert.That(
                    meanMs,
                    Is.LessThan(MaxMeanStepTimeMs),
                    $"Mean step time exceeded {MaxMeanStepTimeMs:F1} ms: {meanMs:F3} ms."
                );
            }
            finally
            {
                BurstCompiler.Options.EnableBurstCompileSynchronously = prevSyncBurst;
            }
        }

        private static void RunWarmup(DestructionPlayModeTestWorld testWorld)
        {
            var warmupSettings = ClusterCreationSettings.Default;
            warmupSettings.IsStaticCluster = true;
            warmupSettings.WorldPosition = new float3(WarmupPositionX, WarmupGridSide * ChunkSize * 0.5f, 0f);

            testWorld.Track(
                DestructionFactory.CreateGridCluster(
                    testWorld.EntityManager,
                    new int3(WarmupGridSide, WarmupGridSide, WarmupGridSide),
                    new float3(ChunkSize),
                    warmupSettings,
                    anchorBottomLayer: true
                )
            );

            testWorld.SpawnSphereField(
                warmupSettings.WorldPosition + new float3(0f, ChunkSize * 0.5f, 0f),
                WarmupGridSide * ChunkSize,
                BlastStrainAmount,
                BlastImpulseStrength
            );

            for (var i = 0; i < WarmupSteps; i++)
            {
                testWorld.StepWithPhysics(FixedDt);
            }
        }
    }
}
