using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using Unity.Burst;
using Unity.Mathematics;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    public sealed class Phase2PlayModeTests
    {
        private readonly List<UnityEngine.Object> _created = new();

        [UnityTearDown]
        public IEnumerator UnityTearDown()
        {
            for (var i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    UnityEngine.Object.Destroy(_created[i]);
                }
            }

            _created.Clear();
            yield return null;
        }

        [UnityTest]
        public IEnumerator StaticAreaVolumeBakeAndAssetRoundTrip_PreservesAreaIds()
        {
            const byte swampArea = 3;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _created.Add(floor);
            floor.transform.position = new Vector3(6f, -0.25f, 4f);
            floor.transform.localScale = new Vector3(14f, 0.5f, 10f);

            var areaObj = new GameObject("SwampArea");
            _created.Add(areaObj);
            areaObj.transform.position = new Vector3(6f, 0.5f, 4f);
            var areaVol = areaObj.AddComponent<PathfindingAreaVolume>();
            areaVol.Mode = AreaVolumeMode.StaticBake;
            areaVol.Shape = ObstacleShape.Box;
            areaVol.Size = new Vector3(3f, 2f, 3f);
            areaVol.AreaId = swampArea;
            areaVol.Priority = 10;

            yield return new WaitForFixedUpdate();
            Physics.SyncTransforms();

            var bounds = new Bounds(new Vector3(6f, 1f, 4f), new Vector3(12f, 3f, 8f));
            var asset = ScriptableObject.CreateInstance<NavigationVolumeAsset>();
            _created.Add(asset);
            using (var baked = VolumeBaker.BakeFromPhysicsScene(bounds, 0.5f))
            {
                asset.SaveFrom(baked);
            }

            using var world = new PathfindingWorld(asset);
            var profile = AgentProfile.Ground(radius: 0.25f, height: 1.0f).WithAreaCost(swampArea, 30f);
            var path = new List<PathWaypoint>();
            var status = world.FindPathImmediate(
                new float3(1.5f, 0.3f, 4f),
                new float3(10.5f, 0.3f, 4f),
                in profile,
                path
            );

            Assert.That(status, Is.EqualTo(PathStatus.Complete));
            Assert.That(path.Count, Is.GreaterThan(1));
            for (var i = 0; i < path.Count; i++)
            {
                Assert.That(
                    path[i].AreaId,
                    Is.Not.EqualTo(swampArea),
                    "Baked static area must be preserved after asset round-trip and detoured around"
                );
            }
        }

        [Test, Performance]
        public void Performance_1000_5000_10000Agents_ZeroGCAndScalableTime()
        {
            var prevSyncBurst = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            try
            {
                RunCrowdBenchmark(1000);
                RunCrowdBenchmark(5000);
                RunCrowdBenchmark(10000);
            }
            finally
            {
                BurstCompiler.Options.EnableBurstCompileSynchronously = prevSyncBurst;
            }
        }

        private static void RunCrowdBenchmark(int agentCount)
        {
            var settings = new AvoidanceSettings { CellSize = 2.0f, InitialCapacity = agentCount };
            using var sim = new LocalAvoidanceSimulation(settings);

            var gridDim = (int)math.ceil(math.sqrt(agentCount));
            const float spacing = 1.6f;

            for (var i = 0; i < agentCount; i++)
            {
                var gx = i % gridDim;
                var gz = i / gridDim;
                var pos = new float3((gx - gridDim * 0.5f) * spacing, 0f, (gz - gridDim * 0.5f) * spacing);
                var pref = (i & 1) == 0 ? new float3(3f, 0f, 0f) : new float3(-3f, 0f, 0f);
                sim.AddAgent(
                    new AvoidanceAgentDescriptor(
                        pos.ToNavVec3(),
                        pref.ToNavVec3(),
                        pref.ToNavVec3(),
                        radius: 0.4f,
                        height: 1.8f,
                        maxSpeed: 3f,
                        timeHorizon: 1.2f,
                        neighborDistance: 3.5f,
                        maxNeighbors: 10
                    )
                );
            }

            // Warmup Burst JIT + caches
            for (var w = 0; w < 5; w++)
            {
                sim.Step(0.02f);
            }

            const int iterations = 15;
            var gcCountBefore = GC.CollectionCount(0);

            Measure
                .Method(() => sim.Step(0.02f))
                .MeasurementCount(iterations)
                .IterationsPerMeasurement(1)
                .WarmupCount(2)
                .GC()
                .Run();

            var gcCountAfter = GC.CollectionCount(0);

            // Strict steady-state zero managed allocation and frame time check
            const int steadyIterations = 10;
            var sw = Stopwatch.StartNew();
            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < steadyIterations; i++)
            {
                sim.Step(0.02f);
            }

            var allocAfter = GC.GetAllocatedBytesForCurrentThread();
            sw.Stop();
            var allocatedBytes = allocAfter - allocBefore;
            var avgMsPerStep = sw.Elapsed.TotalMilliseconds / steadyIterations;

            UnityEngine.Debug.Log(
                $"[AvoidanceBenchmark] N={agentCount}, avg={avgMsPerStep:F2}ms/step, allocatedBytes={allocatedBytes}B/{steadyIterations}steps, gcDelta={gcCountAfter - gcCountBefore}"
            );

            Assert.That(
                allocatedBytes,
                Is.EqualTo(0L),
                $"Expected 0 managed allocation across {steadyIterations} steady-state steps for N={agentCount}, got {allocatedBytes}B"
            );
            Assert.That(
                avgMsPerStep,
                Is.LessThan(50.0),
                $"Expected steady-state step time < 50ms for N={agentCount}, got {avgMsPerStep:F2}ms"
            );
        }
    }
}
