using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.FlowField;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class FlowFieldPlayModeTests
    {
        [UnityTest]
        public IEnumerator LargeScaleCrowd_1000Agents_ConvergesAndReroutesDynamicallyAcrossFrames()
        {
            var profile = AgentProfile.Ground(radius: 0.4f, height: 1.8f);
            var settings = FlowFieldSettings
                .Default.WithSeparation(cellSize: 2.0f, radius: 0.9f, weight: 1.8f)
                .WithInitialAgentCapacity(1024);

            using var field = new FlowFieldWorld(float3.zero, new int3(64, 1, 64), 1.0f, in profile, settings);
            var goal = new float3(32.5f, 0f, 32.5f);
            field.SetGoal(goal);
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(settings);
            const int agentCount = 1000;
            for (var i = 0; i < agentCount; i++)
            {
                var angle = (i / (float)agentCount) * math.PI * 2f;
                var dist = 16f + (i % 10) * 1.1f;
                var pos = goal + new float3(math.cos(angle) * dist, 0f, math.sin(angle) * dist);
                crowd.AddAgent(pos, maxSpeed: 7f, radius: 0.4f, stoppingDistance: 3.0f, flankWeight: 0.5f);
            }

            var initialAvg = AverageDist(crowd, goal);

            for (var frame = 0; frame < 15; frame++)
            {
                crowd.Step(field, 0.05f);
                yield return null;
            }

            // Inject a mid-battle dynamic barrier and move the goal slightly
            var barrier = field.AddObstacle(
                ObstacleDescriptor.Box(new NavVec3(26.5f, 0.5f, 32.5f), new NavVec3(1.5f, 1.0f, 6.0f))
            );
            var shiftedGoal = new float3(36.5f, 0f, 34.5f);
            field.SetGoal(shiftedGoal);

            for (var frame = 0; frame < 20; frame++)
            {
                crowd.Step(field, 0.05f);
                yield return null;
            }

            field.RemoveObstacle(barrier);
            crowd.Step(field, 0.05f);

            var finalAvg = AverageDist(crowd, shiftedGoal);
            Assert.That(
                finalAvg,
                Is.LessThan(initialAvg - 4.0f),
                "1,000-agent crowd should converge toward updated goal"
            );

            var positions = crowd.Positions;
            for (var i = 0; i < positions.Length; i++)
            {
                Assert.That(math.all(math.isfinite(positions[i])), Is.True);
            }
        }

        [UnityTest]
        public IEnumerator MultiLayer3DSwarm_GroundSurfaceAir_ShareSingleVoxelVolume()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(6, 1, 6), new int3(9, 5, 9), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var groundProfile = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var surfaceProfile = AgentProfile.Surface(radius: 0.2f, maxSurfaceAngleDeltaDegrees: 100f);
            var airProfile = AgentProfile.Air(radius: 0.2f);

            using var groundField = new FlowFieldWorld(volume, in groundProfile);
            using var surfaceField = new FlowFieldWorld(volume, in surfaceProfile);
            using var airField = new FlowFieldWorld(volume, in airProfile);

            var groundGoal = volume.Origin + (new float3(12, 1, 7) + 0.5f) * volume.VoxelSize;
            var roofGoal = volume.Origin + (new float3(7, 6, 7) + 0.5f) * volume.VoxelSize;
            var airGoal = volume.Origin + (new float3(12, 8, 7) + 0.5f) * volume.VoxelSize;

            groundField.SetGoal(groundGoal);
            surfaceField.SetGoal(roofGoal);
            airField.SetGoal(airGoal);

            var hG = groundField.ScheduleRebuild();
            var hS = surfaceField.ScheduleRebuild();
            var hA = airField.ScheduleRebuild();
            hG.Complete();
            hS.Complete();
            hA.Complete();
            groundField.CompletePending();
            surfaceField.CompletePending();
            airField.CompletePending();

            yield return null;

            Assert.That(groundField.TrySampleDirection(new float3(1.25f, 0.75f, 3.75f), out var gDir), Is.True);
            Assert.That(surfaceField.TrySampleDirection(new float3(2.75f, 1.75f, 3.75f), out var sDir), Is.True);
            Assert.That(airField.TrySampleDirection(new float3(1.25f, 4.25f, 3.75f), out var aDir), Is.True);

            Assert.That(math.lengthsq(gDir), Is.GreaterThan(0.5f));
            Assert.That(math.lengthsq(sDir), Is.GreaterThan(0.5f));
            Assert.That(math.lengthsq(aDir), Is.GreaterThan(0.5f));
        }

        [UnityTest]
        public IEnumerator ContinuousDynamicCostAndMultiGoalSwitch_PlayMode_ReroutesWithoutStuckAgents()
        {
            var areaCosts = default(AreaCostTable).WithMultiplier(1, 6.0f);
            var profile = AgentProfile.Ground(radius: 0.4f, height: 1.8f, areaCosts: areaCosts);
            var settings = FlowFieldSettings
                .Default.WithSeparation(cellSize: 2.0f, radius: 0.9f, weight: 1.8f)
                .WithInitialAgentCapacity(512);

            using var field = new FlowFieldWorld(float3.zero, new int3(48, 1, 48), 1.0f, in profile, settings);
            SetGoalsHelper(field, new float3(38.5f, 0f, 12.5f), new float3(38.5f, 0f, 36.5f));
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(settings);
            for (var i = 0; i < 400; i++)
            {
                var pos = new float3(4.5f + (i % 10) * 0.9f, 0f, 8.5f + (i / 10) * 0.8f);
                crowd.AddAgent(pos, maxSpeed: 7.5f, radius: 0.4f, stoppingDistance: 2.5f, flankWeight: 0.4f);
            }

            // Consecutively move a high-cost mud area and a blocking obstacle across 20 frames
            var mud = field.AddAreaVolume(
                AreaVolumeDescriptor.Box(new NavVec3(18f, 0.5f, 24f), new NavVec3(3f, 1f, 8f), areaId: 1, priority: 2)
            );
            var blocker = field.AddObstacle(
                ObstacleDescriptor.Box(new NavVec3(24f, 0.5f, 12.5f), new NavVec3(2f, 1f, 5f))
            );

            for (var frame = 0; frame < 20; frame++)
            {
                field.UpdateAreaVolume(
                    mud,
                    AreaVolumeDescriptor.Box(
                        new NavVec3(18f, 0.5f, 14f + frame * 0.8f),
                        new NavVec3(3f, 1f, 8f),
                        areaId: 1,
                        priority: 2
                    )
                );
                field.UpdateObstacle(
                    blocker,
                    ObstacleDescriptor.Box(new NavVec3(24f, 0.5f, 12.5f + (frame % 4) * 1.5f), new NavVec3(2f, 1f, 4f))
                );
                crowd.Step(field, 0.05f);
                yield return null;
            }

            // Seal Goal 0 and switch to single surviving Goal 1
            field.RemoveObstacle(blocker);
            field.RemoveAreaVolume(mud);
            var singleGoal = new float3(38.5f, 0f, 36.5f);
            field.SetGoal(singleGoal);

            for (var frame = 0; frame < 130; frame++)
            {
                crowd.Step(field, 0.05f);
                if ((frame % 10) == 0)
                {
                    yield return null;
                }
            }

            var positions = crowd.Positions;
            var stuckCount = 0;
            for (var i = 0; i < positions.Length; i++)
            {
                Assert.That(math.all(math.isfinite(positions[i])), Is.True);
                if (positions[i].x < 20.0f || math.distance(positions[i], singleGoal) > 15.5f)
                {
                    stuckCount++;
                }
            }

            Assert.That(
                stuckCount,
                Is.EqualTo(0),
                "All 400 agents should cross dynamic obstacles and reroute to surviving goal"
            );
        }

        [UnityTest]
        public IEnumerator LargeScaleCrowd_3000Agents_ConvergesWithSpatialHashing()
        {
            var profile = AgentProfile.Ground(radius: 0.4f, height: 1.8f);
            var settings = FlowFieldSettings
                .Default.WithSeparation(cellSize: 2.0f, radius: 0.9f, weight: 1.8f)
                .WithInitialAgentCapacity(3072);

            using var field = new FlowFieldWorld(float3.zero, new int3(96, 1, 96), 1.0f, in profile, settings);
            field.SetCostBox(new int3(46, 0, 20), new int3(48, 0, 72), FlowFieldConstants.ImpassableCost);
            var goal = new float3(76.5f, 0f, 48.5f);
            field.SetGoal(goal);
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(settings);
            const int agentCount = 3000;
            for (var i = 0; i < agentCount; i++)
            {
                var x = 8.5f + (i % 30) * 1.1f;
                var z = 12.5f + (i / 30) * 0.72f;
                crowd.AddAgent(
                    new float3(x, 0f, z),
                    maxSpeed: 8f,
                    radius: 0.35f,
                    stoppingDistance: 4.0f,
                    flankWeight: 0.5f
                );
            }

            var initialAvg = AverageDist(crowd, goal);
            for (var frame = 0; frame < 45; frame++)
            {
                crowd.Step(field, 0.05f);
                if ((frame % 5) == 0)
                {
                    yield return null;
                }
            }

            var finalAvg = AverageDist(crowd, goal);
            Assert.That(finalAvg, Is.LessThan(initialAvg - 8.0f), "3,000-agent crowd should converge around wall");

            var positions = crowd.Positions;
            for (var i = 0; i < positions.Length; i++)
            {
                Assert.That(math.all(math.isfinite(positions[i])), Is.True);
            }
        }

        [UnityTest]
        public IEnumerator PerformanceBenchmark_3K_5K_10K_MeasuresStepAndRebuildCosts()
        {
            var profile = AgentProfile.Ground(radius: 0.35f, height: 1.8f);
            var counts = new[] { 3000, 5000, 10000 };
            var reportLines = new List<string>();
            var jsonEntries = new List<string>();

            // Measure Flow Field rebuild cost on a 96x1x96 grid (9,216 cells) independent of agent count
            using var field = new FlowFieldWorld(
                float3.zero,
                new int3(96, 1, 96),
                1.0f,
                in profile,
                FlowFieldSettings.Default.WithSeparation(cellSize: 2.0f, radius: 0.85f, weight: 1.6f)
            );
            field.SetCostBox(new int3(46, 0, 20), new int3(48, 0, 72), FlowFieldConstants.ImpassableCost);
            field.SetGoal(new float3(76.5f, 0f, 48.5f));
            field.Rebuild(); // Warm up Burst

            var goalRebuildSamples = new double[15];
            var fullRebuildSamples = new double[15];
            var sw = new Stopwatch();
            var dynObs = field.AddObstacle(
                ObstacleDescriptor.Box(new NavVec3(30f, 0.5f, 48f), new NavVec3(2f, 1f, 4f))
            );
            field.Rebuild();

            for (var i = 0; i < 15; i++)
            {
                field.SetGoal(new float3(74.5f + (i % 3), 0f, 46.5f + (i % 3)));
                sw.Restart();
                field.Rebuild();
                sw.Stop();
                goalRebuildSamples[i] = sw.Elapsed.TotalMilliseconds;

                field.UpdateObstacle(
                    dynObs,
                    ObstacleDescriptor.Box(new NavVec3(30f, 0.5f, 42f + (i % 5) * 2f), new NavVec3(2f, 1f, 4f))
                );
                sw.Restart();
                field.Rebuild();
                sw.Stop();
                fullRebuildSamples[i] = sw.Elapsed.TotalMilliseconds;
            }

            field.RemoveObstacle(dynObs);
            field.SetGoal(new float3(76.5f, 0f, 48.5f));
            field.Rebuild();

            var goalP50 = Percentile(goalRebuildSamples, 0.50);
            var fullP50 = Percentile(fullRebuildSamples, 0.50);
            reportLines.Add(
                $"FlowField Rebuild (96x96=9,216 cells): GoalOnly p50={goalP50:F3}ms, FullCost+Integ+Flow p50={fullP50:F3}ms"
            );

            foreach (var count in counts)
            {
                var settings = FlowFieldSettings
                    .Default.WithSeparation(cellSize: 2.0f, radius: 0.85f, weight: 1.6f)
                    .WithInitialAgentCapacity(count);

                using var crowd = new FlowFieldCrowdSimulation(settings);
                var cols = 100;
                for (var i = 0; i < count; i++)
                {
                    var x = 8.5f + (i % cols) * 0.65f;
                    var z = 8.5f + (i / cols) * 0.75f;
                    crowd.AddAgent(
                        new float3(x, 0f, z),
                        maxSpeed: 7.5f,
                        radius: 0.35f,
                        stoppingDistance: 3.5f,
                        flankWeight: 0.4f
                    );
                }

                // Warm up Burst jobs
                for (var w = 0; w < 3; w++)
                {
                    crowd.Step(field, 1f / 60f);
                }

                yield return null;

                const int sampleFrames = 30;
                var stepTimes = new double[sampleFrames];
                for (var f = 0; f < sampleFrames; f++)
                {
                    sw.Restart();
                    crowd.Step(field, 1f / 60f);
                    sw.Stop();
                    stepTimes[f] = sw.Elapsed.TotalMilliseconds;
                    if ((f % 10) == 0)
                    {
                        yield return null;
                    }
                }

                var p50 = Percentile(stepTimes, 0.50);
                var p95 = Percentile(stepTimes, 0.95);
                var mean = Mean(stepTimes);

                Assert.That(p50, Is.GreaterThan(0.0));
                Assert.That(p95, Is.LessThan(50.0), $"{count} agents Step p95 ({p95:F2}ms) exceeded 50ms budget");

                reportLines.Add(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Crowd {0} agents: Step p50={1:F3}ms, p95={2:F3}ms, mean={3:F3}ms",
                        count,
                        p50,
                        p95,
                        mean
                    )
                );
                jsonEntries.Add(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "    {{ \"agents\": {0}, \"step_p50_ms\": {1:F3}, \"step_p95_ms\": {2:F3}, \"step_mean_ms\": {3:F3} }}",
                        count,
                        p50,
                        p95,
                        mean
                    )
                );
            }

            foreach (var line in reportLines)
            {
                UnityEngine.Debug.Log("[FlowFieldPerf] " + line);
                TestContext.Out.WriteLine("[FlowFieldPerf] " + line);
            }

            var json = string.Format(
                CultureInfo.InvariantCulture,
                "{{\n  \"grid_cells\": {0},\n  \"goal_rebuild_p50_ms\": {1:F3},\n  \"full_rebuild_p50_ms\": {2:F3},\n  \"crowd\": [\n{3}\n  ]\n}}\n",
                field.Bounds.CellCount,
                goalP50,
                fullP50,
                string.Join(",\n", jsonEntries)
            );
            File.WriteAllText("/tmp/flowfield-perf-extended.json", json);
        }

        private static void SetGoalsHelper(FlowFieldWorld field, float3 g0, float3 g1)
        {
            Span<float3> goals = stackalloc float3[2];
            goals[0] = g0;
            goals[1] = g1;
            field.SetGoals(goals);
        }

        private static double Percentile(double[] values, double p)
        {
            var copy = (double[])values.Clone();
            Array.Sort(copy);
            var idx = math.clamp((int)math.floor((copy.Length - 1) * p), 0, copy.Length - 1);
            return copy[idx];
        }

        private static double Mean(double[] values)
        {
            var sum = 0.0;
            for (var i = 0; i < values.Length; i++)
            {
                sum += values[i];
            }

            return values.Length > 0 ? sum / values.Length : 0.0;
        }

        private static float AverageDist(FlowFieldCrowdSimulation crowd, float3 goal)
        {
            var positions = crowd.Positions;
            var sum = 0f;
            for (var i = 0; i < positions.Length; i++)
            {
                sum += math.distance(positions[i], goal);
            }

            return positions.Length > 0 ? sum / positions.Length : 0f;
        }
    }
}
