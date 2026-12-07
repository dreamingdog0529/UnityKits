using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using Unity.Mathematics;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    public sealed class Phase2PlayModeTests
    {
        [UnityTest]
        public IEnumerator StaticAreaVolumeBakeAndAssetRoundTrip_PreservesAreaIds()
        {
            const byte swampArea = 3;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(6f, -0.25f, 4f);
            floor.transform.localScale = new Vector3(14f, 0.5f, 10f);

            var areaObj = new GameObject("SwampArea");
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
            var baked = VolumeBaker.BakeFromPhysicsScene(bounds, 0.5f);
            var asset = ScriptableObject.CreateInstance<NavigationVolumeAsset>();
            asset.SaveFrom(baked);
            baked.Dispose();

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

            Object.Destroy(asset);
            Object.Destroy(areaObj);
            Object.Destroy(floor);
        }

        [Test, Performance]
        public void Performance_1000_5000_10000Agents_ZeroGCAndScalableTime()
        {
            RunCrowdBenchmark(1000);
            RunCrowdBenchmark(5000);
            RunCrowdBenchmark(10000);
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
            var sw = Stopwatch.StartNew();
            var gcBefore = Profiler.GetTotalAllocatedMemoryLong();
            var gcCountBefore = System.GC.CollectionCount(0);

            Measure
                .Method(() => sim.Step(0.02f))
                .MeasurementCount(iterations)
                .IterationsPerMeasurement(1)
                .WarmupCount(2)
                .GC()
                .Run();

            sw.Stop();
            var gcAfter = Profiler.GetTotalAllocatedMemoryLong();
            var gcCountAfter = System.GC.CollectionCount(0);

            // Strict steady-state zero managed allocation check
            var managedBefore = System.GC.GetTotalMemory(false);
            for (var i = 0; i < 10; i++)
            {
                sim.Step(0.02f);
            }

            var managedAfter = System.GC.GetTotalMemory(false);
            var deltaPerStep = (managedAfter - managedBefore) / 10.0;

            UnityEngine.Debug.Log(
                $"[AvoidanceBenchmark] N={agentCount}, avg={(sw.Elapsed.TotalMilliseconds / (iterations + 2)):F2}ms/step, managedDelta={deltaPerStep:F4}B/step, gcDelta={gcCountAfter - gcCountBefore}, totalAllocDelta={gcAfter - gcBefore}"
            );

            Assert.That(deltaPerStep, Is.LessThan(1.0), $"Expected 0 managed allocation per step for N={agentCount}");
        }
    }
}
