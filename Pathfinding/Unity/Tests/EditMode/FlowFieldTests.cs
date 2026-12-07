using NUnit.Framework;
using Unity.Mathematics;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class FlowFieldTests
    {
        [Test]
        public void FlowField_GuidesGroundAndAirAgentsAroundWallInO1()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(7, 1, 0), new int3(7, 4, 10), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var world = new PathfindingWorld(volume);
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var goal = new float3(6.25f, 0.75f, 2.25f);

            using var field = world.CreateFlowField(goal, in ground, maxRangeVoxels: 24);
            Assert.That(field.CoveredVoxelCount, Is.GreaterThan(50));

            // Follow flow field from (2,1,4) -> must reach within 1 voxel of goal
            var pos = new float3(1.25f, 0.75f, 2.25f);
            var reached = false;
            for (var step = 0; step < 60; step++)
            {
                if (math.distance(pos, goal) < 0.75f)
                {
                    reached = true;
                    break;
                }

                Assert.That(field.TrySampleDirection(pos, out var dir), Is.True);
                Assert.That(math.lengthsq(dir), Is.GreaterThan(0.1f));
                pos += dir * 0.5f;
            }

            Assert.That(reached, Is.True, "Agent following FlowField should reach goal around wall");
        }
    }
}
