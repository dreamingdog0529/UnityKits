using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class DirectAStarLocomotionTests
    {
        private static PathStatus RunBurstAStar(
            VoxelVolumeData volume,
            int3 startVoxel,
            int3 goalVoxel,
            in AgentProfile profile,
            out PathWaypoint[] waypoints,
            int maxExpansions = 16384
        )
        {
            var ro = volume.AsReadOnly();
            var openHeap = new NativeList<AStarHeapNode>(256, Allocator.TempJob);
            var records = new NativeHashMap<long, AStarNodeRecord>(512, Allocator.TempJob);
            var rawPath = new NativeList<int3>(128, Allocator.TempJob);
            var outWaypoints = new NativeList<PathWaypoint>(128, Allocator.TempJob);
            var outStatus = new NativeReference<PathStatus>(Allocator.TempJob);
            var outExpanded = new NativeReference<int>(Allocator.TempJob);

            try
            {
                var job = new SingleAStarJob
                {
                    Volume = ro,
                    Start = ro.VoxelCenterToWorld(startVoxel),
                    Goal = ro.VoxelCenterToWorld(goalVoxel),
                    Profile = profile,
                    MaxNodeExpansions = maxExpansions,
                    OpenHeap = openHeap,
                    Records = records,
                    RawPath = rawPath,
                    OutWaypoints = outWaypoints,
                    OutStatus = outStatus,
                    OutExpandedNodes = outExpanded,
                };
                job.Schedule().Complete();

                waypoints = new PathWaypoint[outWaypoints.Length];
                for (var i = 0; i < outWaypoints.Length; i++)
                {
                    waypoints[i] = outWaypoints[i];
                }

                return outStatus.Value;
            }
            finally
            {
                openHeap.Dispose();
                records.Dispose();
                rawPath.Dispose();
                outWaypoints.Dispose();
                outStatus.Dispose();
                outExpanded.Dispose();
            }
        }

        [Test]
        public void Ground_DetoursAroundWallAndClimbsStairs()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Floor y=0
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            // Wall at x=6, z=0..10, y=1..5 (gap at z=11..15)
            volume.SetStaticBox(new int3(6, 1, 0), new int3(6, 5, 10), VoxelOccupancy.SolidStatic);
            // Stairs at x=10 (y=1), x=11 (y=1..2), upper platform x=12..14 (y=1..2)
            volume.SetStaticBox(new int3(10, 1, 2), new int3(10, 1, 14), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(11, 1, 2), new int3(14, 2, 14), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f, maxStepHeight: 0.55f, maxDropHeight: 1.5f);

            var status = RunBurstAStar(volume, new int3(2, 1, 5), new int3(13, 3, 5), in profile, out var path);

            Assert.That(status, Is.EqualTo(PathStatus.Complete));
            Assert.That(path.Length, Is.GreaterThanOrEqualTo(3));
            // Must go around wall (some waypoint z >= 11 * 0.5 = 5.5)
            var wentAroundWall = false;
            foreach (var wp in path)
            {
                if (wp.Position.Z >= 5.25f)
                {
                    wentAroundWall = true;
                }
            }

            Assert.That(wentAroundWall, Is.True, "Ground path should detour around wall");
            Assert.That(path[^1].Position.ToFloat3().y, Is.GreaterThan(1.25f), "Should reach upper platform");
        }

        [Test]
        public void Ground_SmoothingDoesNotShortcutAcrossChasm()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // U-shaped floor: bridge at z=12..14, chasm at x=5..9, z=0..11
            volume.SetStaticBox(new int3(0, 0, 0), new int3(4, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(10, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(5, 0, 12), new int3(9, 0, 14), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(
                radius: 0.2f,
                height: 1.0f,
                maxStepHeight: 0.5f,
                maxDropHeight: 0.5f,
                smoothing: PathSmoothingMode.StringPull
            );

            var status = RunBurstAStar(volume, new int3(2, 1, 4), new int3(12, 1, 4), in profile, out var path);

            Assert.That(status, Is.EqualTo(PathStatus.Complete));
            var crossedBridge = false;
            foreach (var wp in path)
            {
                if (wp.Position.Z >= 6.0f)
                {
                    crossedBridge = true;
                }
            }

            Assert.That(crossedBridge, Is.True, "Smoothed ground path must stay on bridge");
        }

        [Test]
        public void Surface_TraversesFloorWallAndCeilingWithNormalsAndCornerAnchors()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Enclosed room: floor y=0, ceiling y=10, right wall x=10
            volume.SetStaticBox(new int3(0, 0, 0), new int3(10, 0, 10), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(0, 10, 0), new int3(10, 10, 10), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(10, 0, 0), new int3(10, 10, 10), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var spider = AgentProfile.Surface(
                radius: 0.2f,
                maxSurfaceAngleDeltaDegrees: 95f,
                smoothing: PathSmoothingMode.StringPull
            );

            // Start on floor (3,1,5) -> climb right wall (x=9) -> walk on ceiling (3,9,5)
            var status = RunBurstAStar(volume, new int3(3, 1, 5), new int3(3, 9, 5), in spider, out var path);

            Assert.That(status, Is.EqualTo(PathStatus.Complete));
            Assert.That(path.Length, Is.GreaterThanOrEqualTo(4));

            var sawFloorNormal = false;
            var sawWallNormal = false;
            var sawCeilingNormal = false;
            foreach (var wp in path)
            {
                if (wp.SurfaceNormal.ToFloat3().y > 0.8f)
                {
                    sawFloorNormal = true;
                }

                if (wp.SurfaceNormal.ToFloat3().x < -0.5f)
                {
                    sawWallNormal = true;
                }

                if (wp.SurfaceNormal.ToFloat3().y < -0.8f)
                {
                    sawCeilingNormal = true;
                }
            }

            Assert.That(sawFloorNormal, Is.True, "Should start on floor (+Y normal)");
            Assert.That(sawWallNormal, Is.True, "Should climb wall (-X normal)");
            Assert.That(sawCeilingNormal, Is.True, "Should reach ceiling (-Y normal)");
        }

        [Test]
        public void Air_SmallAgentPassesNarrowHole_LargeAgentBlockedOrDetours()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Full dividing wall at x=7 across entire chunk
            volume.SetStaticBox(new int3(7, 0, 0), new int3(7, 15, 15), VoxelOccupancy.SolidStatic);
            // Carve a narrow 1x1 voxel hole at (7, 7, 7) (0.5m wide)
            volume.SetStaticVoxel(new int3(7, 7, 7), VoxelOccupancy.Empty);
            volume.RebuildAllDerivedFields();

            var smallBird = AgentProfile.Air(
                radius: 0.2f,
                preferredWallClearance: 0f,
                smoothing: PathSmoothingMode.StringPullAndCurve
            );
            var largeDragon = AgentProfile.Air(
                radius: 0.7f,
                preferredWallClearance: 0f,
                smoothing: PathSmoothingMode.StringPull
            );

            var smallStatus = RunBurstAStar(
                volume,
                new int3(3, 7, 7),
                new int3(11, 7, 7),
                in smallBird,
                out var smallPath
            );
            var largeStatus = RunBurstAStar(volume, new int3(3, 7, 7), new int3(11, 7, 7), in largeDragon, out _);

            Assert.That(smallStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(smallPath.Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(
                largeStatus,
                Is.EqualTo(PathStatus.Unreachable),
                "Large air agent must be blocked by 1-voxel narrow hole"
            );
        }

        [Test]
        public void SingleSharedVolume_ServesGroundSurfaceAndAirSimultaneously()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Floor y=0, high wall at x=7 (y=1..6), ceiling y=12
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(7, 1, 0), new int3(7, 6, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f, maxStepHeight: 0.5f);
            var surface = AgentProfile.Surface(radius: 0.2f, maxSurfaceAngleDeltaDegrees: 95f);
            var air = AgentProfile.Air(radius: 0.2f, preferredWallClearance: 0f);

            var start = new int3(2, 1, 7);
            var goal = new int3(12, 1, 7);

            // Ground cannot cross full-width 6-voxel-tall wall
            Assert.That(RunBurstAStar(volume, start, goal, in ground, out _), Is.EqualTo(PathStatus.Unreachable));
            // Surface climbs up and over the wall!
            Assert.That(
                RunBurstAStar(volume, start, goal, in surface, out var surfPath),
                Is.EqualTo(PathStatus.Complete)
            );
            Assert.That(surfPath.Length, Is.GreaterThanOrEqualTo(3));
            // Air flies over the wall!
            Assert.That(
                RunBurstAStar(volume, new int3(2, 3, 7), new int3(12, 3, 7), in air, out var airPath),
                Is.EqualTo(PathStatus.Complete)
            );
            Assert.That(airPath.Length, Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public void DirectAStar_RespectsMaxNodeExpansionsBudget()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(1, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var status = RunBurstAStar(
                volume,
                new int3(1, 1, 7),
                new int3(30, 1, 7),
                in ground,
                out _,
                maxExpansions: 5
            );

            Assert.That(status, Is.EqualTo(PathStatus.BudgetExceeded));
        }

        [Test]
        public void DirectAStar_NaNStartOrGoal_ReturnsUnreachable()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var validPos = new float3(2.25f, 0.75f, 2.25f);
            var nanPos = new float3(float.NaN, 0.75f, 2.25f);
            var infPos = new float3(2.25f, float.PositiveInfinity, 2.25f);

            using var world = new PathfindingWorld(volume);
            var waypoints = new System.Collections.Generic.List<PathWaypoint>();

            Assert.That(
                world.FindPathImmediate(nanPos, validPos, in ground, waypoints),
                Is.EqualTo(PathStatus.Unreachable)
            );
            Assert.That(
                world.FindPathImmediate(validPos, nanPos, in ground, waypoints),
                Is.EqualTo(PathStatus.Unreachable)
            );
            Assert.That(
                world.FindPathImmediate(infPos, validPos, in ground, waypoints),
                Is.EqualTo(PathStatus.Unreachable)
            );
            Assert.That(
                world.FindPathImmediate(validPos, infPos, in ground, waypoints),
                Is.EqualTo(PathStatus.Unreachable)
            );
            Assert.That(waypoints, Is.Empty);

            // Also verify DirectAStarSolver directly
            var ro = volume.AsReadOnly();
            var openHeap = new NativeList<AStarHeapNode>(32, Allocator.Temp);
            var records = new NativeHashMap<long, AStarNodeRecord>(64, Allocator.Temp);
            var rawPath = new NativeList<int3>(32, Allocator.Temp);
            var outWaypoints = new NativeList<PathWaypoint>(32, Allocator.Temp);
            try
            {
                var statusStartNaN = DirectAStarSolver.Solve(
                    in ro,
                    nanPos,
                    validPos,
                    in ground,
                    1024,
                    ref openHeap,
                    ref records,
                    ref rawPath,
                    ref outWaypoints,
                    out _
                );
                var statusGoalNaN = DirectAStarSolver.Solve(
                    in ro,
                    validPos,
                    nanPos,
                    in ground,
                    1024,
                    ref openHeap,
                    ref records,
                    ref rawPath,
                    ref outWaypoints,
                    out _
                );
                Assert.That(statusStartNaN, Is.EqualTo(PathStatus.Unreachable));
                Assert.That(statusGoalNaN, Is.EqualTo(PathStatus.Unreachable));
            }
            finally
            {
                openHeap.Dispose();
                records.Dispose();
                rawPath.Dispose();
                outWaypoints.Dispose();
            }
        }

        [Test]
        public void Ground_DropWithOverheadWallBlockingHeadroom_PreventsWallPenetration()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // High ledge x=0..6 at y=3 (agent stands at y=4, height=1.5m=3 voxels -> occupies y=4,5,6)
            volume.SetStaticBox(new int3(0, 0, 0), new int3(6, 3, 15), VoxelOccupancy.SolidStatic);
            // Low floor x=7..15 at y=0 (agent stands at y=1, occupies y=1,2,3)
            volume.SetStaticBox(new int3(7, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            // Hanging wall at x=7, y=5..6 across all z=0..15:
            // y=1..4 at x=7 are open, so only the agent's head at y=5..6 collides during the drop!
            volume.SetStaticBox(new int3(7, 5, 0), new int3(7, 6, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.5f, maxStepHeight: 0.5f, maxDropHeight: 2.0f);

            var status = RunBurstAStar(volume, new int3(3, 4, 7), new int3(12, 1, 7), in profile, out _);
            Assert.That(
                status,
                Is.EqualTo(PathStatus.Unreachable),
                "TryGroundAtY must block drop when overhead wall intersects agent head height"
            );
        }

        [Test]
        public void Air_LowVerticalCostMultiplier_FindsOptimalVerticalDetourAroundExpensiveBand()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Paint a horizontal expensive band (Area 1) at y=5..6, x=4..11 across all z=0..15
            volume.SetStaticBox(new int3(4, 5, 0), new int3(11, 6, 15), VoxelOccupancy.Empty, areaId: 1);
            volume.RebuildAllDerivedFields();

            // Area 1 costs 4x; vertical movement costs only 0.2x -> flying vertically around y=5..6 is strictly cheaper
            var areaCosts = default(AreaCostTable).WithMultiplier(1, 4.0f);
            var air = AgentProfile.Air(
                radius: 0.2f,
                preferredWallClearance: 0f,
                verticalCostMultiplier: 0.2f,
                areaCosts: areaCosts,
                smoothing: PathSmoothingMode.None
            );

            var status = RunBurstAStar(volume, new int3(2, 5, 8), new int3(13, 5, 8), in air, out var path);
            Assert.That(status, Is.EqualTo(PathStatus.Complete));

            var detouredVertically = false;
            foreach (var wp in path)
            {
                var vy = volume.AsReadOnly().WorldToVoxel(wp.Position.ToFloat3()).y;
                if (vy < 5 || vy > 6)
                {
                    detouredVertically = true;
                    break;
                }
            }

            Assert.That(
                detouredVertically,
                Is.True,
                "Air A* with VerticalCostMultiplier=0.2f should use admissible heuristic and take cheaper vertical detour"
            );
        }

        [Test]
        public void Air_3DDiagonalEdgeBlocked_PreventsCornerPenetration()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Keep the 3 face neighbors of (5,5,5) toward (6,6,6) empty, but block all 3 edge-diagonal neighbors
            volume.SetStaticVoxel(new int3(6, 6, 5), VoxelOccupancy.SolidStatic);
            volume.SetStaticVoxel(new int3(6, 5, 6), VoxelOccupancy.SolidStatic);
            volume.SetStaticVoxel(new int3(5, 6, 6), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var ro = volume.AsReadOnly();
            var air = AgentProfile.Air(radius: 0.2f, preferredWallClearance: 0f, smoothing: PathSmoothingMode.None);

            // Direct 3D diagonal step (1,1,1) must be rejected when edge-diagonal voxels are solid
            Assert.That(
                TraversalRules.CanStepAir(in ro, new int3(5, 5, 5), new int3(1, 1, 1), in air, out _),
                Is.False,
                "3D diagonal step must not penetrate through solid edge-diagonal neighbors"
            );

            // Full A* still reaches (6,6,6) by stepping through valid open neighbors (not a single 3D diagonal jump)
            var status = RunBurstAStar(volume, new int3(5, 5, 5), new int3(6, 6, 6), in air, out var path);
            Assert.That(status, Is.EqualTo(PathStatus.Complete));
            Assert.That(
                path.Length,
                Is.GreaterThan(2),
                "Path must route through open face/edge neighbors instead of cutting directly across blocked 3D edge"
            );
        }
    }
}
