using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class HpaStarTests
    {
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
            var hpaWaypoints = new List<PathWaypoint>(64);

            // Warmup (5 calls)
            for (var i = 0; i < 5; i++)
            {
                HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, hpaWaypoints, out _);
            }

            const int iterations = 20;
            var solveStatuses = new PathStatus[iterations];
            var solveCounts = new int[iterations];

            // Empty control loop for SolveWithChannel
            GC.Collect();
            var emptySolveBefore = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < iterations; i++)
            {
                solveStatuses[i] = PathStatus.Complete;
                solveCounts[i] = i;
            }

            var emptySolveBytes = GC.GetAllocatedBytesForCurrentThread() - emptySolveBefore;
            Assert.That(emptySolveBytes, Is.EqualTo(0L), $"Empty Solve control allocated {emptySolveBytes} B");

            // Measured SolveWithChannel loop (no Assert inside measured loop)
            GC.Collect();
            var solveBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < iterations; i++)
            {
                solveStatuses[i] = HpaAStarSolver.SolveWithChannel(
                    in ro,
                    portalGraph,
                    start,
                    goal,
                    in ground,
                    65536,
                    hpaWaypoints,
                    out _
                );
                solveCounts[i] = hpaWaypoints.Count;
            }

            sw.Stop();
            var solveBytes = GC.GetAllocatedBytesForCurrentThread() - solveBefore;

            for (var i = 0; i < iterations; i++)
            {
                Assert.That(solveStatuses[i], Is.EqualTo(PathStatus.Complete), $"Solve iteration {i} failed");
                Assert.That(solveCounts[i], Is.GreaterThanOrEqualTo(3), $"Solve iteration {i} waypoint count invalid");
            }

            Assert.That(solveBytes, Is.LessThan(40960L), $"SolveWithChannel 20-call total alloc: {solveBytes} B");

            // TryFindChannel warmup + empty control + 1000-call measurement
            var startVoxel = ro.WorldToVoxel(start);
            var goalVoxel = ro.WorldToVoxel(goal);
            var channel = new HashSet<int3>(32);
            for (var i = 0; i < 5; i++)
            {
                portalGraph.TryFindChannel(in ro, startVoxel, goalVoxel, in ground, channel);
            }

            const int chIters = 1000;
            var chResults = new bool[chIters];
            var chCounts = new int[chIters];

            GC.Collect();
            var emptyChBefore = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < chIters; i++)
            {
                chResults[i] = true;
                chCounts[i] = i;
            }

            var emptyChBytes = GC.GetAllocatedBytesForCurrentThread() - emptyChBefore;
            Assert.That(emptyChBytes, Is.EqualTo(0L), $"Empty TryFindChannel control allocated {emptyChBytes} B");

            GC.Collect();
            var chBefore = GC.GetAllocatedBytesForCurrentThread();
            var chSw = Stopwatch.StartNew();
            for (var i = 0; i < chIters; i++)
            {
                chResults[i] = portalGraph.TryFindChannel(in ro, startVoxel, goalVoxel, in ground, channel);
                chCounts[i] = channel.Count;
            }

            chSw.Stop();
            var chBytes = GC.GetAllocatedBytesForCurrentThread() - chBefore;

            for (var i = 0; i < chIters; i++)
            {
                Assert.That(chResults[i], Is.True, $"TryFindChannel iteration {i} returned false");
                Assert.That(chCounts[i], Is.GreaterThan(0), $"TryFindChannel iteration {i} returned empty channel");
            }

            Assert.That(chBytes, Is.LessThan(1000L), $"TryFindChannel 1000-call total alloc: {chBytes} B");
        }

        [UnityTest]
        public IEnumerator HpaStar_RepeatedSolve_PathBCausalVerification()
        {
            var outDir = Environment.GetEnvironmentVariable("CROWD_STAGE1_OUT_DIR");
            var tempMode = string.IsNullOrWhiteSpace(outDir);
            var workDir = tempMode
                ? Path.Combine(Path.GetTempPath(), "unitykits-hpa-pathb-" + Guid.NewGuid().ToString("N"))
                : outDir;
            Directory.CreateDirectory(workDir);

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
            var hpaWaypoints = new List<PathWaypoint>(64);
            var startVoxel = ro.WorldToVoxel(start);
            var goalVoxel = ro.WorldToVoxel(goal);
            var channel = new HashSet<int3>(32);

            // Warmup (5 calls each)
            for (var i = 0; i < 5; i++)
            {
                HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, hpaWaypoints, out _);
                portalGraph.TryFindChannel(in ro, startVoxel, goalVoxel, in ground, channel);
            }

            const int solveIters = 20;
            const int chIters = 1000;
            var solveStatuses = new PathStatus[solveIters];
            var solveCounts = new int[solveIters];
            var chResults = new bool[chIters];
            var chCounts = new int[chIters];

            var rawPath = Path.Combine(workDir, "h_bench_pathb.raw");
            if (File.Exists(rawPath))
            {
                File.Delete(rawPath);
            }

            var prevEnabled = Profiler.enabled;
            var prevBin = Profiler.enableBinaryLog;
            var prevLog = Profiler.logFile;
            var prevCallstacks = Profiler.enableAllocationCallstacks;

            long emptySolveThreadBytes;
            long solveThreadBytes;
            long emptyChThreadBytes;
            long chThreadBytes;

            var markerEmptySolve = new ProfilerMarker("HpaStar.EmptySolve");
            var markerSolve = new ProfilerMarker("HpaStar.Solve20");
            var markerEmptyCh = new ProfilerMarker("HpaStar.EmptyChannel");
            var markerCh = new ProfilerMarker("HpaStar.Channel1000");

            var pathCBytesList = new List<ProfilerRecorderSample>(64);
            var pathCCountList = new List<ProfilerRecorderSample>(64);
            bool pathCValid;
            bool pathCWrapped;
            var pathAAvailable = IsPathAAvailable();
            var pathAConnectFrame = -1L;
            var pathADisconnectFrame = -1L;
            var pathAOverflow = 0;
            var pathABoundaryEvents =
                new List<(long Frame, long TimestampNs, ulong ThreadId, long Bytes, bool InTarget, string TopMarker)>();

            if (pathAAvailable)
            {
                StartPathACapture();
                yield return null;
                pathAConnectFrame = GetPathAFrameIndex();
            }

            var bytesRec = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 256);
            var countRec = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocation In Frame Count", 256);
            pathCValid = bytesRec.Valid && countRec.Valid;
            try
            {
                Assert.That(pathCValid, Is.True, "Path-C ProfilerRecorder must be valid in EditMode H verification");
                try
                {
                    Profiler.enableAllocationCallstacks = true;
                    Profiler.logFile = rawPath;
                    Profiler.enableBinaryLog = true;
                    Profiler.enabled = true;
                    yield return null;

                    // Frame 1: Empty Solve control
                    GC.Collect();
                    var b0 = GC.GetAllocatedBytesForCurrentThread();
                    using (markerEmptySolve.Auto())
                    {
                        for (var i = 0; i < solveIters; i++)
                        {
                            solveStatuses[i] = PathStatus.Complete;
                            solveCounts[i] = i;
                        }
                    }

                    emptySolveThreadBytes = GC.GetAllocatedBytesForCurrentThread() - b0;
                    yield return null;

                    // Frame 2: SolveWithChannel 20 calls
                    GC.Collect();
                    var b1 = GC.GetAllocatedBytesForCurrentThread();
                    using (markerSolve.Auto())
                    {
                        for (var i = 0; i < solveIters; i++)
                        {
                            solveStatuses[i] = HpaAStarSolver.SolveWithChannel(
                                in ro,
                                portalGraph,
                                start,
                                goal,
                                in ground,
                                65536,
                                hpaWaypoints,
                                out _
                            );
                            solveCounts[i] = hpaWaypoints.Count;
                        }
                    }

                    solveThreadBytes = GC.GetAllocatedBytesForCurrentThread() - b1;
                    yield return null;

                    // Frame 3: Empty Channel control
                    GC.Collect();
                    var b2 = GC.GetAllocatedBytesForCurrentThread();
                    using (markerEmptyCh.Auto())
                    {
                        for (var i = 0; i < chIters; i++)
                        {
                            chResults[i] = true;
                            chCounts[i] = i;
                        }
                    }

                    emptyChThreadBytes = GC.GetAllocatedBytesForCurrentThread() - b2;
                    yield return null;

                    // Frame 4: TryFindChannel 1000 calls
                    GC.Collect();
                    var b3 = GC.GetAllocatedBytesForCurrentThread();
                    using (markerCh.Auto())
                    {
                        for (var i = 0; i < chIters; i++)
                        {
                            chResults[i] = portalGraph.TryFindChannel(in ro, startVoxel, goalVoxel, in ground, channel);
                            chCounts[i] = channel.Count;
                        }
                    }

                    chThreadBytes = GC.GetAllocatedBytesForCurrentThread() - b3;
                    yield return null;
                }
                finally
                {
                    if (pathAAvailable)
                    {
                        pathADisconnectFrame = GetPathAFrameIndex();
                    }

                    Profiler.enabled = false;
                    Profiler.enableBinaryLog = false;
                    Profiler.logFile = string.Empty;
                    Profiler.logFile = prevLog;
                    Profiler.enableBinaryLog = prevBin;
                    Profiler.enableAllocationCallstacks = prevCallstacks;
                    Profiler.enabled = prevEnabled;
                }

                bytesRec.Stop();
                countRec.Stop();
                pathCWrapped = bytesRec.Count >= 256 || countRec.Count >= 256;
                bytesRec.CopyTo(pathCBytesList);
                countRec.CopyTo(pathCCountList);
            }
            finally
            {
                if (bytesRec.Valid)
                {
                    bytesRec.Dispose();
                }

                if (countRec.Valid)
                {
                    countRec.Dispose();
                }
            }

            if (pathAAvailable)
            {
                yield return null;
                StopPathACapture();
                pathAOverflow = GetPathAOverflowCount();
                ReadPathABoundaryEvents(pathAConnectFrame, pathADisconnectFrame, pathABoundaryEvents);
            }

            // Verify all return values outside measured loops
            for (var i = 0; i < solveIters; i++)
            {
                Assert.That(solveStatuses[i], Is.EqualTo(PathStatus.Complete), $"Solve iteration {i} failed");
                Assert.That(solveCounts[i], Is.GreaterThanOrEqualTo(3), $"Solve iteration {i} waypoint count invalid");
            }

            for (var i = 0; i < chIters; i++)
            {
                Assert.That(chResults[i], Is.True, $"TryFindChannel iteration {i} returned false");
                Assert.That(chCounts[i], Is.GreaterThan(0), $"TryFindChannel iteration {i} empty channel");
            }

            Assert.That(File.Exists(rawPath), Is.True, $"Path-B raw file missing: {rawPath}");
            Assert.That(pathCWrapped, Is.False, "Path-C recorder wrapped in H verification");

            var extracted = CrowdProfilerRawReader.ExtractRawProfile(rawPath);
            CrowdProfilerRawReader.WriteJson(extracted, Path.Combine(workDir, "h_bench_pathb_extracted.json"));

            var runId = Environment.GetEnvironmentVariable("CROWD_RUN_ID") ?? "local-h-run";
            var bootId = CrowdProfilerRawReader.DeriveRuntimeBootId();
            var candidateSha = Environment.GetEnvironmentVariable("CROWD_CANDIDATE_SHA") ?? "unknown";
            var configSha = Environment.GetEnvironmentVariable("CROWD_CONFIG_SHA256") ?? "unknown";
            var comparisonSet = Environment.GetEnvironmentVariable("CROWD_COMPARISON_SET") ?? "local-h";
            var scheduledStr = Environment.GetEnvironmentVariable("CROWD_SCHEDULED_COUNT") ?? "1";
            var scheduledCount = int.TryParse(scheduledStr, out var parsedSched) ? parsedSched : 1;
            var trialStr = Environment.GetEnvironmentVariable("CROWD_TRIAL") ?? "1";
            var trial = int.TryParse(trialStr, out var parsedTrial) ? parsedTrial : 1;
            var seedStr = Environment.GetEnvironmentVariable("CROWD_SEED") ?? "41";
            var seed = int.TryParse(seedStr, out var parsedSeed) ? parsedSeed : 41;
            var burstEnabled = Unity.Burst.BurstCompiler.Options.EnableBurstCompilation;
            var burstVersion = ReadBurstVersionFromLock();
            var systemLoad = ReadSystemLoadAvg();
            var safetyChecks = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobDebuggerEnabled;
            var workerCount = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount;
            var actualInputId = ComputeHActualInputId(volume, startVoxel, goalVoxel, solveIters, chIters);
            var pathCLen = Math.Min(pathCBytesList.Count, pathCCountList.Count);

            var sb = new StringBuilder(65536);
            sb.AppendLine("{");
            sb.AppendLine("  \"case_id\": \"H_EDITMODE_BENCH\",");
            sb.AppendLine("  \"identity\": {");
            sb.AppendLine($"    \"run_id\": \"{EscapeJson(runId)}\",");
            sb.AppendLine($"    \"boot_id\": \"{EscapeJson(bootId)}\",");
            sb.AppendLine($"    \"candidate_sha\": \"{EscapeJson(candidateSha)}\",");
            sb.AppendLine($"    \"config_sha256\": \"{EscapeJson(configSha)}\",");
            sb.AppendLine($"    \"comparison_set\": \"{EscapeJson(comparisonSet)}\",");
            sb.AppendLine($"    \"scheduled_count\": {scheduledCount},");
            sb.AppendLine("    \"case_id\": \"H_EDITMODE_BENCH\",");
            sb.AppendLine($"    \"trial\": {trial},");
            sb.AppendLine($"    \"seed\": {seed},");
            sb.AppendLine($"    \"actual_input_id\": \"{EscapeJson(actualInputId)}\"");
            sb.AppendLine("  },");
            sb.AppendLine("  \"environment\": {");
            sb.AppendLine($"    \"unity_version\": \"{EscapeJson(Application.unityVersion)}\",");
            sb.AppendLine($"    \"burst_enabled\": {(burstEnabled ? "true" : "false")},");
            sb.AppendLine($"    \"burst_version\": \"{EscapeJson(burstVersion)}\",");
            sb.AppendLine($"    \"safety_checks\": {(safetyChecks ? "true" : "false")},");
            sb.AppendLine($"    \"job_worker_count\": {workerCount},");
            sb.AppendLine($"    \"cpu_model\": \"{EscapeJson(SystemInfo.processorType)}\",");
            sb.AppendLine($"    \"cpu_logical_cores\": {SystemInfo.processorCount},");
            sb.AppendLine($"    \"system_load\": \"{EscapeJson(systemLoad)}\",");
            sb.AppendLine($"    \"os\": \"{EscapeJson(SystemInfo.operatingSystem)}\"");
            sb.AppendLine("  },");
            sb.AppendLine($"  \"raw_profile_sha256\": \"{EscapeJson(extracted.RawProfileSha256)}\",");
            sb.AppendLine(
                "  \"required_markers\": [\"HpaStar.EmptySolve\", \"HpaStar.Solve20\", \"HpaStar.EmptyChannel\", \"HpaStar.Channel1000\"],"
            );
            sb.AppendLine($"  \"solve_iterations\": {solveIters},");
            sb.AppendLine($"  \"channel_iterations\": {chIters},");
            sb.AppendLine($"  \"empty_solve_thread_bytes\": {emptySolveThreadBytes},");
            sb.AppendLine($"  \"solve_20_thread_bytes\": {solveThreadBytes},");
            sb.AppendLine($"  \"empty_channel_thread_bytes\": {emptyChThreadBytes},");
            sb.AppendLine($"  \"channel_1000_thread_bytes\": {chThreadBytes},");
            sb.AppendLine($"  \"path_b_frames\": {extracted.FrameCount},");
            sb.AppendLine($"  \"path_c_sample_count\": {pathCLen},");
            sb.AppendLine($"  \"path_c_wrapped\": {(pathCWrapped ? "true" : "false")},");
            sb.AppendLine("  \"path_c_samples\": [");
            for (var i = 0; i < pathCLen; i++)
            {
                var c = i + 1 < pathCLen ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"sample_index\": {i}, \"bytes\": {pathCBytesList[i].Value}, \"count\": {pathCCountList[i].Value}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            long pathAConnectCount = 0;
            long pathAConnectBytes = 0;
            long pathADisconnectCount = 0;
            long pathADisconnectBytes = 0;
            for (var i = 0; i < pathABoundaryEvents.Count; i++)
            {
                var row = pathABoundaryEvents[i];
                if (row.Frame == pathAConnectFrame)
                {
                    pathAConnectCount++;
                    pathAConnectBytes += row.Bytes;
                }
                else
                {
                    pathADisconnectCount++;
                    pathADisconnectBytes += row.Bytes;
                }
            }

            sb.AppendLine("  \"path_a_boundary\": {");
            sb.AppendLine($"    \"available\": {(pathAAvailable ? "true" : "false")},");
            sb.AppendLine($"    \"overflow_count\": {pathAOverflow},");
            sb.AppendLine($"    \"connect_native_frame\": {pathAConnectFrame},");
            sb.AppendLine($"    \"disconnect_native_frame\": {pathADisconnectFrame},");
            sb.AppendLine($"    \"connect_frame_count\": {pathAConnectCount},");
            sb.AppendLine($"    \"connect_frame_bytes\": {pathAConnectBytes},");
            sb.AppendLine($"    \"disconnect_frame_count\": {pathADisconnectCount},");
            sb.AppendLine($"    \"disconnect_frame_bytes\": {pathADisconnectBytes},");
            sb.AppendLine("    \"boundary_events\": [");
            for (var i = 0; i < pathABoundaryEvents.Count; i++)
            {
                var row = pathABoundaryEvents[i];
                var c = i + 1 < pathABoundaryEvents.Count ? "," : string.Empty;
                sb.AppendLine(
                    $"      {{\"native_frame\": {row.Frame}, \"timestamp_ns\": {row.TimestampNs}, \"thread_id\": {row.ThreadId}, \"bytes\": {row.Bytes}, \"in_target\": {(row.InTarget ? "true" : "false")}, \"top_marker\": \"{EscapeJson(row.TopMarker)}\"}}{c}"
                );
            }

            sb.AppendLine("    ]");
            sb.AppendLine("  },");
            sb.AppendLine("  \"solve_returns\": [");
            for (var i = 0; i < solveIters; i++)
            {
                var c = i + 1 < solveIters ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"iteration\": {i}, \"status\": \"{solveStatuses[i]}\", \"waypoint_count\": {solveCounts[i]}}}{c}"
                );
            }

            sb.AppendLine("  ],");
            sb.AppendLine("  \"channel_returns\": [");
            for (var i = 0; i < chIters; i++)
            {
                var c = i + 1 < chIters ? "," : string.Empty;
                sb.AppendLine(
                    $"    {{\"iteration\": {i}, \"found\": {(chResults[i] ? "true" : "false")}, \"chunk_count\": {chCounts[i]}}}{c}"
                );
            }

            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(Path.Combine(workDir, "h_bench_raw.json"), sb.ToString(), new UTF8Encoding(false));

            if (tempMode && Directory.Exists(workDir))
            {
                Directory.Delete(workDir, true);
            }

            Assert.That(extracted.FrameCount, Is.GreaterThan(0));
        }

        private static string ComputeHActualInputId(
            VoxelVolumeData volume,
            int3 startVoxel,
            int3 goalVoxel,
            int solveIters,
            int chIters
        )
        {
            var chunkCount = volume.ChunkMap.Count();
            var raw =
                $"HPA|vs={volume.VoxelSize:F3}|chunks={chunkCount}|start={startVoxel.x},{startVoxel.y},{startVoxel.z}|goal={goalVoxel.x},{goalVoxel.y},{goalVoxel.z}|solve={solveIters}|ch={chIters}";
            using var sha = System.Security.Cryptography.SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
            var sb = new StringBuilder(32);
            sb.Append("hpa-");
            for (var i = 0; i < 8; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }

            return sb.ToString();
        }

        private static string ReadBurstVersionFromLock()
        {
            try
            {
                var lockPath = Path.GetFullPath(
                    Path.Combine(Application.dataPath, "..", "Packages", "packages-lock.json")
                );
                if (File.Exists(lockPath))
                {
                    var text = File.ReadAllText(lockPath);
                    var keyIdx = text.IndexOf("\"com.unity.burst\": {", StringComparison.Ordinal);
                    if (keyIdx < 0)
                    {
                        keyIdx = text.IndexOf("\"com.unity.burst\":{", StringComparison.Ordinal);
                    }
                    if (keyIdx >= 0)
                    {
                        var verIdx = text.IndexOf("\"version\"", keyIdx, StringComparison.Ordinal);
                        if (verIdx >= 0)
                        {
                            var q1 = text.IndexOf('"', text.IndexOf(':', verIdx) + 1);
                            var q2 = q1 >= 0 ? text.IndexOf('"', q1 + 1) : -1;
                            if (q1 >= 0 && q2 > q1)
                            {
                                return text.Substring(q1 + 1, q2 - q1 - 1);
                            }
                        }
                    }
                }
            }
            catch
            {
                // fallback below
            }

            return typeof(Unity.Burst.BurstCompiler).Assembly.GetName().Version?.ToString() ?? "unknown";
        }

        private static string ReadSystemLoadAvg()
        {
            try
            {
                if (File.Exists("/proc/loadavg"))
                {
                    var parts = File.ReadAllText("/proc/loadavg").Trim().Split(' ');
                    if (parts.Length >= 3)
                    {
                        return $"{parts[0]} {parts[1]} {parts[2]}";
                    }
                }
            }
            catch
            {
                // ignore
            }

            return "unavailable";
        }

        private static string EscapeJson(string s)
        {
            return (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

#if UNITY_EDITOR_LINUX
        [System.Runtime.InteropServices.DllImport("CrowdPathAProfiler")]
        private static extern int CrowdPathA_IsLoaded();

        [System.Runtime.InteropServices.DllImport("CrowdPathAProfiler")]
        private static extern long CrowdPathA_GetFrameIndex();

        [System.Runtime.InteropServices.DllImport("CrowdPathAProfiler")]
        private static extern void CrowdPathA_StartCapture();

        [System.Runtime.InteropServices.DllImport("CrowdPathAProfiler")]
        private static extern void CrowdPathA_StopCapture();

        [System.Runtime.InteropServices.DllImport("CrowdPathAProfiler")]
        private static extern int CrowdPathA_GetEventCount();

        [System.Runtime.InteropServices.DllImport("CrowdPathAProfiler")]
        private static extern int CrowdPathA_GetOverflowCount();

        [System.Runtime.InteropServices.DllImport("CrowdPathAProfiler")]
        private static extern int CrowdPathA_GetEvent(
            int index,
            out long frame,
            out long timestampNs,
            out ulong threadId,
            out long bytes,
            out int inTarget,
            byte[] markerBuf,
            int markerBufLen
        );
#endif

        private static bool IsPathAAvailable()
        {
#if UNITY_EDITOR_LINUX
            try
            {
                return CrowdPathA_IsLoaded() != 0;
            }
            catch
            {
                return false;
            }
#else
            return false;
#endif
        }

        private static long GetPathAFrameIndex()
        {
#if UNITY_EDITOR_LINUX
            try
            {
                return CrowdPathA_GetFrameIndex();
            }
            catch
            {
                return -1;
            }
#else
            return -1;
#endif
        }

        private static void StartPathACapture()
        {
#if UNITY_EDITOR_LINUX
            try
            {
                CrowdPathA_StartCapture();
            }
            catch
            {
                // unavailable
            }
#endif
        }

        private static void StopPathACapture()
        {
#if UNITY_EDITOR_LINUX
            try
            {
                CrowdPathA_StopCapture();
            }
            catch
            {
                // unavailable
            }
#endif
        }

        private static int GetPathAOverflowCount()
        {
#if UNITY_EDITOR_LINUX
            try
            {
                return CrowdPathA_GetOverflowCount();
            }
            catch
            {
                return 0;
            }
#else
            return 0;
#endif
        }

        private static void ReadPathABoundaryEvents(
            long connectFrame,
            long disconnectFrame,
            List<(long Frame, long TimestampNs, ulong ThreadId, long Bytes, bool InTarget, string TopMarker)> dst
        )
        {
#if UNITY_EDITOR_LINUX
            try
            {
                var count = CrowdPathA_GetEventCount();
                var buf = new byte[96];
                for (var i = 0; i < count; i++)
                {
                    if (
                        CrowdPathA_GetEvent(
                            i,
                            out var frame,
                            out var ts,
                            out var tid,
                            out var bytes,
                            out var inTarget,
                            buf,
                            buf.Length
                        ) != 0
                        && (frame == connectFrame || frame == disconnectFrame)
                    )
                    {
                        var len = 0;
                        while (len < buf.Length && buf[len] != 0)
                        {
                            len++;
                        }

                        var marker = len > 0 ? Encoding.UTF8.GetString(buf, 0, len) : string.Empty;
                        dst.Add((frame, ts, tid, bytes, inTarget != 0, marker));
                    }
                }
            }
            catch
            {
                // unavailable
            }
#endif
        }
    }
}
