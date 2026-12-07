using System.Collections;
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
