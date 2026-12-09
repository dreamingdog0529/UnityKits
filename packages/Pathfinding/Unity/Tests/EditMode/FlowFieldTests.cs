using NUnit.Framework;
using Unity.Mathematics;
using UnityKits.Pathfinding.FlowField;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class FlowFieldTests
    {
        [Test]
        public void FlowField_GuidesGroundAgentAroundWallInO1()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(7, 1, 0), new int3(7, 4, 10), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            using var field = new FlowFieldWorld(volume, in ground);
            var goal = new float3(6.25f, 0.75f, 2.25f);
            field.SetGoal(goal);
            field.Rebuild();

            Assert.That(field.CoveredVoxelCount, Is.GreaterThan(50));

            // O(1) sampling from (2,1,4) -> must detour around wall at x=7 (z=0..10) and reach goal
            var pos = new float3(1.25f, 0.75f, 2.25f);
            Assert.That(field.TrySampleCost(pos, out var initialCost), Is.True);
            Assert.That(initialCost, Is.GreaterThan(0u));

            var detouredAroundWall = false;
            var reached = false;
            for (var step = 0; step < 80; step++)
            {
                if (math.distance(pos, goal) < 0.75f)
                {
                    reached = true;
                    break;
                }

                Assert.That(field.TrySampleDirection(pos, out var dir), Is.True);
                Assert.That(math.lengthsq(dir), Is.GreaterThan(0.5f));
                pos += dir * 0.45f;
                if (pos.z > 5.0f)
                {
                    detouredAroundWall = true;
                }
            }

            Assert.That(detouredAroundWall, Is.True, "Ground agent following FlowFieldWorld should detour around wall");
            Assert.That(reached, Is.True, "Ground agent following FlowFieldWorld should reach goal around wall");
        }

        [Test]
        public void FlowField_GuidesAirAgentAroundWallInO1()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Vertical air barrier at x=7, y=2..10, z=2..12
            volume.SetStaticBox(new int3(7, 2, 2), new int3(7, 10, 12), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var air = AgentProfile.Air(radius: 0.2f, preferredWallClearance: 0.5f, verticalCostMultiplier: 1.0f);
            using var field = new FlowFieldWorld(volume, in air);
            var goal = volume.Origin + (new float3(12, 6, 7) + 0.5f) * volume.VoxelSize;
            field.SetGoal(goal);
            field.Rebuild();

            Assert.That(field.CoveredVoxelCount, Is.GreaterThan(500));

            var pos = volume.Origin + (new float3(2, 6, 7) + 0.5f) * volume.VoxelSize;
            Assert.That(field.TrySampleCost(pos, out var initialCost), Is.True);
            Assert.That(initialCost, Is.GreaterThan(0u));

            var detoured = false;
            var reached = false;
            for (var step = 0; step < 90; step++)
            {
                if (math.distance(pos, goal) < 0.85f)
                {
                    reached = true;
                    break;
                }

                Assert.That(field.TrySampleDirection(pos, out var dir), Is.True);
                Assert.That(math.lengthsq(dir), Is.GreaterThan(0.5f));
                pos += dir * 0.45f;
                if (math.abs(pos.y - 3.25f) > 0.6f || math.abs(pos.z - 3.75f) > 0.6f)
                {
                    detoured = true;
                }
            }

            Assert.That(detoured, Is.True, "Air agent following FlowFieldWorld should detour around 3D wall");
            Assert.That(reached, Is.True, "Air agent following FlowFieldWorld should reach 3D goal");
        }
    }
}
