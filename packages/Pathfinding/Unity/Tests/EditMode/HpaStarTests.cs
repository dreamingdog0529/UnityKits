using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine.Profiling;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class HpaStarTests
    {
        private const int BenchmarkWarmupIterations = 5;
        private const int BenchmarkSolveIterations = 20;
        private const int BenchmarkChannelIterations = 1000;
        private const int BenchmarkMaxNodeExpansions = 65536;
        private const int BenchmarkInitialWaypointCapacity = 64;
        private const int BenchmarkInitialChannelCapacity = 32;
        private const int BenchmarkMinWaypointCount = 3;
        private const double SolveMaxAllocBytesPerCall = 2048.0;
        private const double ChannelMaxAllocBytesPerCall = 1.0;
        private const long EmptyLoopMaxAllocBytes = 0L;
        private const int EmptyLoopControlAttempts = 3;
        private const int AllocationProbeByteLength = 4096;

        [Test]
        public void HpaStar_LongMultiChunkMap_ExpandsFarFewerNodesThanDirectAStar()
        {
            // 6x1x6 chunks = 96x16x96 voxels with a large obstacle forcing detour
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(5, 0, 5));
            // Solid floor across all 6x6 chunks
            volume.SetStaticBox(new int3(0, 0, 0), new int3(95, 0, 95), VoxelOccupancy.SolidStatic);
            // Large dividing wall at x=48 from z=0..72 (must route around z=73..95)
            volume.SetStaticBox(new int3(48, 1, 0), new int3(48, 4, 72), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var portalGraph = new HpaPortalGraph();
            portalGraph.RebuildAll(volume);
            Assert.That(portalGraph.PortalCount, Is.GreaterThan(0));

            var ro = volume.AsReadOnly();
            var start = ro.VoxelCenterToWorld(new int3(4, 1, 8));
            var goal = ro.VoxelCenterToWorld(new int3(90, 1, 8));
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);

            // Direct A*
            var openHeap = new NativeList<AStarHeapNode>(256, Allocator.Temp);
            var records = new NativeHashMap<long, AStarNodeRecord>(2048, Allocator.Temp);
            var rawPath = new NativeList<int3>(256, Allocator.Temp);
            var directWaypoints = new NativeList<PathWaypoint>(256, Allocator.Temp);
            PathStatus directStatus;
            int directExpanded;
            try
            {
                directStatus = DirectAStarSolver.Solve(
                    in ro,
                    start,
                    goal,
                    in ground,
                    65536,
                    ref openHeap,
                    ref records,
                    ref rawPath,
                    ref directWaypoints,
                    out directExpanded
                );
            }
            finally
            {
                openHeap.Dispose();
                records.Dispose();
                rawPath.Dispose();
                directWaypoints.Dispose();
            }

            // HPA*
            var hpaWaypoints = new List<PathWaypoint>();
            var hpaStatus = HpaAStarSolver.SolveWithChannel(
                in ro,
                portalGraph,
                start,
                goal,
                in ground,
                65536,
                hpaWaypoints,
                out var hpaExpanded
            );

            Assert.That(directStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(hpaStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(hpaWaypoints.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(
                hpaExpanded,
                Is.LessThan(directExpanded),
                $"HPA* ({hpaExpanded}) should expand fewer nodes than Direct A* ({directExpanded})"
            );
        }

        [Test]
        public void PathfindingWorld_AutomaticallyUsesHpaForLongPathsAndDirectForShortPaths()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(4, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(79, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var settings = new PathfindingSettings { UseHpaStar = true, HpaChunkDistanceThreshold = 2 };
            using var world = new PathfindingWorld(volume, settings);
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var waypoints = new List<PathWaypoint>();

            // Short path (same chunk)
            var shortStatus = world.FindPathImmediate(
                new float3(1f, 0.75f, 4f),
                new float3(5f, 0.75f, 4f),
                in ground,
                waypoints
            );
            Assert.That(shortStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(world.DirectSolveCount, Is.GreaterThan(0), "Short path should use Direct A*");
            Assert.That(world.HpaSolveCount, Is.EqualTo(0), "Short path should not use HPA*");

            // Long path (chunk 0 -> chunk 4, distance 4 > threshold 2)
            var longStatus = world.FindPathImmediate(
                new float3(1f, 0.75f, 4f),
                new float3(38f, 0.75f, 4f),
                in ground,
                waypoints
            );
            Assert.That(longStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(waypoints.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(world.HpaSolveCount, Is.GreaterThan(0), "Long path should use HPA*");
        }

        [Test]
        public void HpaPortalGraph_RebuildLocalChunks_DetoursRestoresAndReusesPortalSlots()
        {
            // 3x1x2 chunks = 48x16x32 voxels
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(2, 0, 1));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 31), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var portalGraph = new HpaPortalGraph();
            portalGraph.RebuildAll(volume);

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var start = volume.AsReadOnly().VoxelCenterToWorld(new int3(4, 1, 8));
            var goal = volume.AsReadOnly().VoxelCenterToWorld(new int3(42, 1, 8));
            var waypoints = new List<PathWaypoint>(64);

            // 1. Initial straight path along z = 4.25m (voxel z=8)
            var ro = volume.AsReadOnly();
            Assert.That(
                HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, waypoints, out _),
                Is.EqualTo(PathStatus.Complete)
            );
            Assert.That(MaxWaypointZ(waypoints), Is.LessThan(6.0f), "Initial path should be straight along z=4.25m");

            var dirtyChunks = new[] { new int3(0, 0, 0), new int3(1, 0, 0), new int3(0, 0, 1), new int3(1, 0, 1) };

            // 2. Add blocking barrier across chunk boundary x=15..16, z=0..20 (forcing detour via z >= 21 -> 10.5m)
            volume.SetStaticBox(new int3(15, 1, 0), new int3(16, 4, 20), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();
            portalGraph.RebuildLocalChunks(volume, dirtyChunks);

            ro = volume.AsReadOnly();
            Assert.That(
                HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, waypoints, out _),
                Is.EqualTo(PathStatus.Complete)
            );
            Assert.That(
                MaxWaypointZ(waypoints),
                Is.GreaterThan(10.0f),
                "HPA* path must detour around dynamic chunk-boundary barrier"
            );

            // 3. Remove barrier -> restore shortest straight path
            volume.SetStaticBox(new int3(15, 1, 0), new int3(16, 4, 20), VoxelOccupancy.Empty);
            volume.RebuildAllDerivedFields();
            portalGraph.RebuildLocalChunks(volume, dirtyChunks);

            ro = volume.AsReadOnly();
            Assert.That(
                HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, waypoints, out _),
                Is.EqualTo(PathStatus.Complete)
            );
            Assert.That(
                MaxWaypointZ(waypoints),
                Is.LessThan(6.0f),
                "Shortest straight path should be restored after barrier removal"
            );

            // 4. Repeated local rebuilds must reuse portal slots instead of growing unboundedly
            var slotsAfterFirstCycle = portalGraph.AllocatedPortalSlots;
            for (var cycle = 0; cycle < 10; cycle++)
            {
                volume.SetStaticBox(new int3(15, 1, 0), new int3(16, 4, 20), VoxelOccupancy.SolidStatic);
                volume.RebuildAllDerivedFields();
                portalGraph.RebuildLocalChunks(volume, dirtyChunks);

                volume.SetStaticBox(new int3(15, 1, 0), new int3(16, 4, 20), VoxelOccupancy.Empty);
                volume.RebuildAllDerivedFields();
                portalGraph.RebuildLocalChunks(volume, dirtyChunks);
            }

            Assert.That(
                portalGraph.AllocatedPortalSlots,
                Is.EqualTo(slotsAfterFirstCycle),
                "Repeated RebuildLocalChunks must reuse freed portal slots without unbounded growth"
            );
        }

        [Test]
        public void HpaPortalGraph_BuildIntraChunkEdges_DoesNotCreateFalseEdgeThroughDividingWall()
        {
            // 3x1x1 chunks = 48x16x16 voxels with solid floor
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(2, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 15), VoxelOccupancy.SolidStatic);
            // Full wall bisecting middle chunk (1,0,0) at x=24 across all z=0..15 and y=1..15
            volume.SetStaticBox(new int3(24, 1, 0), new int3(24, 15, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var portalGraph = new HpaPortalGraph();
            portalGraph.RebuildAll(volume);

            var ro = volume.AsReadOnly();
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var channel = new HashSet<int3>(16);

            // Chunk (1,0,0) has portals on both -X and +X faces, but they are separated by the wall at x=24
            Assert.That(
                portalGraph.GetChunkPortalCount(new int3(1, 0, 0), LocomotionMode.Ground),
                Is.GreaterThanOrEqualTo(2)
            );
            var foundChannel = portalGraph.TryFindChannel(
                in ro,
                new int3(4, 1, 8),
                new int3(42, 1, 8),
                in ground,
                channel
            );
            Assert.That(
                foundChannel,
                Is.False,
                "BuildIntraChunkEdges must not create a false wall-piercing edge between disconnected portals in the same chunk"
            );
        }

        private static float MaxWaypointZ(List<PathWaypoint> waypoints)
        {
            var maxZ = float.MinValue;
            for (var i = 0; i < waypoints.Count; i++)
            {
                if (waypoints[i].Position.Z > maxZ)
                {
                    maxZ = waypoints[i].Position.Z;
                }
            }

            return maxZ;
        }

        [Test]
        public void HpaStar_RepeatedSolve_Benchmark()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(5, 0, 5));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(95, 0, 95), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(48, 1, 0), new int3(48, 4, 72), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var portalGraph = new HpaPortalGraph();
            portalGraph.RebuildAll(volume);

            var ro = volume.AsReadOnly();
            var start = ro.VoxelCenterToWorld(new int3(4, 1, 8));
            var goal = ro.VoxelCenterToWorld(new int3(90, 1, 8));
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var hpaWaypoints = new List<PathWaypoint>(BenchmarkInitialWaypointCapacity);

            var solveStatuses = new PathStatus[BenchmarkSolveIterations];
            var solveExpanded = new int[BenchmarkSolveIterations];
            var solveWaypointCounts = new int[BenchmarkSolveIterations];

            // Warmup (5 iterations)
            for (var i = 0; i < BenchmarkWarmupIterations; i++)
            {
                var warmupStatus = HpaAStarSolver.SolveWithChannel(
                    in ro,
                    portalGraph,
                    start,
                    goal,
                    in ground,
                    BenchmarkMaxNodeExpansions,
                    hpaWaypoints,
                    out _
                );
                Assert.That(warmupStatus, Is.EqualTo(PathStatus.Complete), $"Warmup iteration {i} failed");
            }

            // Prime timestamp and allocation APIs outside measured sections.
            _ = Stopwatch.GetTimestamp();
            _ = GC.GetTotalMemory(false);

            using var gcAllocBytesRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Memory,
                "GC Allocated In Frame",
                1
            );
            using var gcAllocCountRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Memory,
                "GC Allocation In Frame Count",
                1
            );
            Assert.That(gcAllocBytesRecorder.Valid, Is.True, "GC Allocated In Frame recorder must be valid");
            Assert.That(gcAllocCountRecorder.Valid, Is.True, "GC Allocation In Frame Count recorder must be valid");

            // Prime recorder getters outside measured sections.
            _ = gcAllocBytesRecorder.CurrentValue;
            _ = gcAllocCountRecorder.CurrentValue;

            // Empty-loop control for SolveWithChannel (take minimum across 3 runs to isolate background thread ticks)
            var emptySolveBytes = long.MaxValue;
            var emptySolveCount = long.MaxValue;
            var emptySolveElapsedMs = 0.0;
            for (var attempt = 0; attempt < EmptyLoopControlAttempts; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var beforeBytes = gcAllocBytesRecorder.CurrentValue;
                var beforeCount = gcAllocCountRecorder.CurrentValue;
                var startTicks = Stopwatch.GetTimestamp();
                for (var i = 0; i < BenchmarkSolveIterations; i++)
                {
                    solveStatuses[i] = PathStatus.Unreachable;
                    solveExpanded[i] = 0;
                    solveWaypointCounts[i] = 0;
                }
                var endTicks = Stopwatch.GetTimestamp();
                var deltaBytes = gcAllocBytesRecorder.CurrentValue - beforeBytes;
                var deltaCount = gcAllocCountRecorder.CurrentValue - beforeCount;
                if (deltaBytes < emptySolveBytes)
                {
                    emptySolveBytes = deltaBytes;
                    emptySolveCount = deltaCount;
                    emptySolveElapsedMs = (endTicks - startTicks) * 1000.0 / Stopwatch.Frequency;
                }
            }

            // Measured SolveWithChannel loop (20 iterations, zero NUnit/Stopwatch allocations inside)
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var solveMonoBefore = Profiler.GetMonoUsedSizeLong();
            var solveBytesBefore = gcAllocBytesRecorder.CurrentValue;
            var solveCountBefore = gcAllocCountRecorder.CurrentValue;
            var solveStartTicks = Stopwatch.GetTimestamp();
            for (var i = 0; i < BenchmarkSolveIterations; i++)
            {
                solveStatuses[i] = HpaAStarSolver.SolveWithChannel(
                    in ro,
                    portalGraph,
                    start,
                    goal,
                    in ground,
                    BenchmarkMaxNodeExpansions,
                    hpaWaypoints,
                    out var expanded
                );
                solveExpanded[i] = expanded;
                solveWaypointCounts[i] = hpaWaypoints.Count;
            }
            var solveEndTicks = Stopwatch.GetTimestamp();
            var solveBytes = gcAllocBytesRecorder.CurrentValue - solveBytesBefore;
            var solveAllocCount = gcAllocCountRecorder.CurrentValue - solveCountBefore;
            var solveMonoDelta = Profiler.GetMonoUsedSizeLong() - solveMonoBefore;
            var solveAllocPerCall = solveBytes / (double)BenchmarkSolveIterations;
            var solveElapsedMs = (solveEndTicks - solveStartTicks) * 1000.0 / Stopwatch.Frequency;

            // TryFindChannel setup and warmup
            var startVoxel = ro.WorldToVoxel(start);
            var goalVoxel = ro.WorldToVoxel(goal);
            var channel = new HashSet<int3>(BenchmarkInitialChannelCapacity);
            var channelResults = new bool[BenchmarkChannelIterations];
            var channelCounts = new int[BenchmarkChannelIterations];

            var warmupChannelFound = portalGraph.TryFindChannel(in ro, startVoxel, goalVoxel, in ground, channel);
            var warmupChannelCount = channel.Count;

            // Empty-loop control for TryFindChannel
            var emptyChannelBytes = long.MaxValue;
            var emptyChannelCount = long.MaxValue;
            for (var attempt = 0; attempt < EmptyLoopControlAttempts; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var beforeBytes = gcAllocBytesRecorder.CurrentValue;
                var beforeCount = gcAllocCountRecorder.CurrentValue;
                for (var i = 0; i < BenchmarkChannelIterations; i++)
                {
                    channelResults[i] = false;
                    channelCounts[i] = 0;
                }
                var deltaBytes = gcAllocBytesRecorder.CurrentValue - beforeBytes;
                var deltaCount = gcAllocCountRecorder.CurrentValue - beforeCount;
                if (deltaBytes < emptyChannelBytes)
                {
                    emptyChannelBytes = deltaBytes;
                    emptyChannelCount = deltaCount;
                }
            }

            // Measured TryFindChannel loop (1,000 iterations, all return values captured and verified outside)
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var channelMonoBefore = Profiler.GetMonoUsedSizeLong();
            var channelBytesBefore = gcAllocBytesRecorder.CurrentValue;
            var channelCountBefore = gcAllocCountRecorder.CurrentValue;
            var channelStartTicks = Stopwatch.GetTimestamp();
            for (var i = 0; i < BenchmarkChannelIterations; i++)
            {
                channelResults[i] = portalGraph.TryFindChannel(in ro, startVoxel, goalVoxel, in ground, channel);
                channelCounts[i] = channel.Count;
            }
            var channelEndTicks = Stopwatch.GetTimestamp();
            var channelBytes = gcAllocBytesRecorder.CurrentValue - channelBytesBefore;
            var channelAllocCount = gcAllocCountRecorder.CurrentValue - channelCountBefore;
            var channelMonoDelta = Profiler.GetMonoUsedSizeLong() - channelMonoBefore;
            var channelAllocPerCall = channelBytes / (double)BenchmarkChannelIterations;
            var channelElapsedMs = (channelEndTicks - channelStartTicks) * 1000.0 / Stopwatch.Frequency;

            TestContext.Out.WriteLine(
                $"[HpaStarBenchmark] emptySolve={emptySolveBytes}B/{emptySolveCount} ({emptySolveElapsedMs:F4}ms) "
                    + $"solve={solveBytes}B/{solveAllocCount} ({solveAllocPerCall:F2}B/call, monoDelta={solveMonoDelta}B, {solveElapsedMs:F3}ms) "
                    + $"emptyChannel={emptyChannelBytes}B/{emptyChannelCount} "
                    + $"channel={channelBytes}B/{channelAllocCount} ({channelAllocPerCall:F4}B/call, monoDelta={channelMonoDelta}B, {channelElapsedMs:F3}ms)"
            );

            Assert.That(
                emptySolveBytes,
                Is.EqualTo(EmptyLoopMaxAllocBytes),
                $"Empty SolveWithChannel control loop must allocate 0 B, got {emptySolveBytes} B ({emptySolveCount} allocs)"
            );
            Assert.That(
                emptySolveCount,
                Is.EqualTo(0L),
                $"Empty SolveWithChannel control loop must have 0 GC.Alloc calls, got {emptySolveCount}"
            );
            Assert.That(
                solveBytes,
                Is.GreaterThanOrEqualTo(0L),
                $"SolveWithChannel allocation delta must be non-negative, got {solveBytes} B"
            );
            for (var i = 0; i < BenchmarkSolveIterations; i++)
            {
                Assert.That(
                    solveStatuses[i],
                    Is.EqualTo(PathStatus.Complete),
                    $"SolveWithChannel iteration {i} returned {solveStatuses[i]}"
                );
                Assert.That(
                    solveWaypointCounts[i],
                    Is.GreaterThanOrEqualTo(BenchmarkMinWaypointCount),
                    $"SolveWithChannel iteration {i} returned too few waypoints: {solveWaypointCounts[i]}"
                );
                Assert.That(solveExpanded[i], Is.GreaterThan(0), $"SolveWithChannel iteration {i} expanded 0 nodes");
            }
            Assert.That(
                solveAllocPerCall,
                Is.LessThan(SolveMaxAllocBytesPerCall),
                $"SolveWithChannel managed alloc: {solveAllocPerCall:F2} B/call (total {solveBytes} B, {solveAllocCount} allocs / {BenchmarkSolveIterations}, monoDelta={solveMonoDelta} B)"
            );

            Assert.That(warmupChannelFound, Is.True, "Warmup TryFindChannel must succeed");
            Assert.That(warmupChannelCount, Is.GreaterThan(0), "Warmup TryFindChannel must return non-empty channel");

            Assert.That(
                emptyChannelBytes,
                Is.EqualTo(EmptyLoopMaxAllocBytes),
                $"Empty TryFindChannel control loop must allocate 0 B, got {emptyChannelBytes} B ({emptyChannelCount} allocs)"
            );
            Assert.That(
                emptyChannelCount,
                Is.EqualTo(0L),
                $"Empty TryFindChannel control loop must have 0 GC.Alloc calls, got {emptyChannelCount}"
            );
            Assert.That(
                channelBytes,
                Is.GreaterThanOrEqualTo(0L),
                $"TryFindChannel allocation delta must be non-negative, got {channelBytes} B"
            );
            for (var i = 0; i < BenchmarkChannelIterations; i++)
            {
                Assert.That(channelResults[i], Is.True, $"TryFindChannel iteration {i} returned false");
                Assert.That(
                    channelCounts[i],
                    Is.GreaterThan(0),
                    $"TryFindChannel iteration {i} returned empty channel"
                );
            }
            Assert.That(
                channelAllocPerCall,
                Is.LessThan(ChannelMaxAllocBytesPerCall),
                $"TryFindChannel should not allocate: {channelAllocPerCall:F4} B/call (total {channelBytes} B, {channelAllocCount} allocs / {BenchmarkChannelIterations}, monoDelta={channelMonoDelta} B)"
            );
        }

        [Test]
        public void HpaStar_AllocationMeasurement_DetectsIntentionalAllocationAndZeroEmptyLoop()
        {
            var sink = new int[BenchmarkSolveIterations];
            using var gcAllocBytesRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Memory,
                "GC Allocated In Frame",
                1
            );
            using var gcAllocCountRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Memory,
                "GC Allocation In Frame Count",
                1
            );
            Assert.That(gcAllocBytesRecorder.Valid, Is.True, "GC Allocated In Frame recorder must be valid");
            Assert.That(gcAllocCountRecorder.Valid, Is.True, "GC Allocation In Frame Count recorder must be valid");
            _ = gcAllocBytesRecorder.CurrentValue;
            _ = gcAllocCountRecorder.CurrentValue;

            var emptyBytesDelta = long.MaxValue;
            var emptyCountDelta = long.MaxValue;
            for (var attempt = 0; attempt < EmptyLoopControlAttempts; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var emptyBytesBefore = gcAllocBytesRecorder.CurrentValue;
                var emptyCountBefore = gcAllocCountRecorder.CurrentValue;
                for (var i = 0; i < BenchmarkSolveIterations; i++)
                {
                    sink[i] = i;
                }
                var deltaBytes = gcAllocBytesRecorder.CurrentValue - emptyBytesBefore;
                var deltaCount = gcAllocCountRecorder.CurrentValue - emptyCountBefore;
                if (deltaBytes < emptyBytesDelta)
                {
                    emptyBytesDelta = deltaBytes;
                    emptyCountDelta = deltaCount;
                }
            }

            GC.Collect();
            var allocBytesBefore = gcAllocBytesRecorder.CurrentValue;
            var allocCountBefore = gcAllocCountRecorder.CurrentValue;
            var probe = new byte[AllocationProbeByteLength];
            probe[0] = 1;
            var allocBytesDelta = gcAllocBytesRecorder.CurrentValue - allocBytesBefore;
            var allocCountDelta = gcAllocCountRecorder.CurrentValue - allocCountBefore;

            Assert.That(
                emptyBytesDelta,
                Is.EqualTo(EmptyLoopMaxAllocBytes),
                $"Empty loop allocated {emptyBytesDelta} B ({emptyCountDelta} allocs)"
            );
            Assert.That(emptyCountDelta, Is.EqualTo(0L), $"Empty loop triggered {emptyCountDelta} GC.Alloc calls");
            Assert.That(
                allocBytesDelta,
                Is.GreaterThanOrEqualTo(AllocationProbeByteLength),
                $"Intentional {AllocationProbeByteLength} B allocation was not detected: {allocBytesDelta} B"
            );
            Assert.That(
                allocCountDelta,
                Is.GreaterThanOrEqualTo(1L),
                $"Intentional allocation was not counted: {allocCountDelta}"
            );
            Assert.That(sink[BenchmarkSolveIterations - 1], Is.EqualTo(BenchmarkSolveIterations - 1));
            Assert.That(probe[0], Is.EqualTo(1));
        }
    }
}
