using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Jobs;
using UnityKits.Pathfinding.Crowd;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    internal static class CrowdMeasurementIdentityUtility
    {
        public static string DeriveRuntimeBootId()
        {
            var proc = Process.GetCurrentProcess();
            var kernelBoot = "no-kernel-boot-id";
            try
            {
                if (File.Exists("/proc/sys/kernel/random/boot_id"))
                {
                    kernelBoot = File.ReadAllText("/proc/sys/kernel/random/boot_id").Trim();
                }
            }
            catch
            {
                // Ignore if unavailable
            }

            var raw = $"{kernelBoot}:{proc.Id}:{proc.StartTime.ToUniversalTime().Ticks}";
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
            var sb = new StringBuilder(32);
            sb.Append("boot-");
            for (var i = 0; i < 8; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }

            sb.Append($"-pid{proc.Id}");
            return sb.ToString();
        }

        public static string ComputeFileSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(filePath);
            var hash = sha.ComputeHash(fs);
            var sb = new StringBuilder(hash.Length * 2);
            for (var i = 0; i < hash.Length; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }

            return sb.ToString();
        }

        public static string ReadBurstVersionFromLock()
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

        public static string ReadSystemLoadAvg()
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

        public static string ComputeWorldInputId(CrowdPlayModeWorldRig rig, int goalCount, int seed, string scenarioTag)
        {
            var chunkCount = rig.Volume.ChunkMap.Count();
            var nonUniform = 0;
            var keys = rig.Volume.ChunkMap.GetKeyArray(Allocator.Temp);
            try
            {
                for (var i = 0; i < keys.Length; i++)
                {
                    if (rig.Volume.ChunkMap[keys[i]].DynamicDataIndex >= 0)
                    {
                        nonUniform++;
                    }
                }
            }
            finally
            {
                keys.Dispose();
            }

            var settings = rig.World.Settings;
            var sb = new StringBuilder(256);
            sb.Append(scenarioTag)
                .Append($"|vs={rig.Volume.VoxelSize:F3}|ext={rig.WorldExtentX:F1}x{rig.WorldExtentZ:F1}")
                .Append($"|chunks={chunkCount}|nu={nonUniform}")
                .Append($"|tier={settings.MemoryTier}|lowAlt={settings.EnableLowAltitudeGroundSurfaceAvoidance}")
                .Append($"|phys={settings.EnablePhysicsFootholdRaycast}")
                .Append($"|pop={rig.GroundCount},{rig.SurfaceCount},{rig.AirCount}|goals={goalCount}|seed={seed}")
                .Append($"|bindings={rig.ExpectedSyncBindings.Count}");

            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
            var outSb = new StringBuilder(48);
            outSb.Append(scenarioTag).Append('-');
            for (var i = 0; i < 8; i++)
            {
                outSb.Append(hash[i].ToString("x2"));
            }

            return outSb.ToString();
        }
    }

    internal struct CrowdExpectedSyncBinding
    {
        public LocomotionMode Mode;
        public long AgentId;
        public int LocalIndex;
        public int ExpectedTransformId;
    }

    internal sealed class PathCFrameCapture : IDisposable
    {
        private readonly int _capacity;
        private ProfilerRecorder _allocBytesRecorder;
        private ProfilerRecorder _allocCountRecorder;
        private bool _disposed;

        public PathCFrameCapture(int capacity = 2048)
        {
            _capacity = Math.Max(64, capacity);
            _allocBytesRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Memory,
                "GC Allocated In Frame",
                _capacity
            );
            _allocCountRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Memory,
                "GC Allocation In Frame Count",
                _capacity
            );
        }

        public bool Valid => _allocBytesRecorder.Valid && _allocCountRecorder.Valid;
        public int Capacity => _capacity;

        public void StopAndRead(out long[] bytesPerSample, out long[] countPerSample, out bool wrapped)
        {
            _allocBytesRecorder.Stop();
            _allocCountRecorder.Stop();

            var bCount = _allocBytesRecorder.Count;
            var cCount = _allocCountRecorder.Count;
            wrapped = bCount >= _capacity || cCount >= _capacity;

            var bList = new List<ProfilerRecorderSample>(bCount);
            var cList = new List<ProfilerRecorderSample>(cCount);
            _allocBytesRecorder.CopyTo(bList);
            _allocCountRecorder.CopyTo(cList);

            var len = Math.Min(bList.Count, cList.Count);
            bytesPerSample = new long[len];
            countPerSample = new long[len];
            for (var i = 0; i < len; i++)
            {
                bytesPerSample[i] = bList[i].Value;
                countPerSample[i] = cList[i].Value;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_allocBytesRecorder.Valid)
            {
                _allocBytesRecorder.Dispose();
            }

            if (_allocCountRecorder.Valid)
            {
                _allocCountRecorder.Dispose();
            }
        }
    }

    internal sealed class CrowdPlayModeWorldRig : IDisposable
    {
        public VoxelVolumeData Volume { get; }
        public CrowdNavigationWorld World { get; }
        public GameObject RootObject { get; }
        public TransformAccessArray GroundTransforms;
        public TransformAccessArray SurfaceTransforms;
        public TransformAccessArray AirTransforms;
        public List<GameObject> SpawnedObjects { get; } = new List<GameObject>();
        public List<CrowdExpectedSyncBinding> ExpectedSyncBindings { get; } = new List<CrowdExpectedSyncBinding>();
        public int GroundCount { get; private set; }
        public int SurfaceCount { get; private set; }
        public int AirCount { get; private set; }
        public float WorldExtentX { get; }
        public float WorldExtentZ { get; }

        private CrowdGoalDescriptor[] _goalBuffer = Array.Empty<CrowdGoalDescriptor>();
        private bool _disposed;

        private CrowdPlayModeWorldRig(
            VoxelVolumeData volume,
            CrowdNavigationWorld world,
            GameObject rootObject,
            float extentX,
            float extentZ
        )
        {
            Volume = volume;
            World = world;
            RootObject = rootObject;
            WorldExtentX = extentX;
            WorldExtentZ = extentZ;
        }

        public static CrowdPlayModeWorldRig CreateSmallCalibrationWorld(int seed = 41)
        {
            var volume = CrowdBenchmarkScenarios.BuildUrbanCity(64, 32, 64, 1.0f, addHazardAreas: true);
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(128)
                .WithPhysicsFootholdRaycast(true)
                .WithLowAltitudeGroundSurfaceAvoidance(false);
            var world = new CrowdNavigationWorld(volume, ownsVolume: false, settings);
            var root = new GameObject("CrowdSmallCalibrationRig");

            // Add real BoxCollider floor & pillars matching the 64x32x64 world so delayed Physics raycasts hit real colliders
            var floor = new GameObject("FloorCollider");
            floor.transform.SetParent(root.transform);
            floor.transform.position = new Vector3(32f, 0.5f, 32f);
            var floorBox = floor.AddComponent<BoxCollider>();
            floorBox.size = new Vector3(64f, 1f, 64f);

            var pillar = new GameObject("PillarCollider");
            pillar.transform.SetParent(root.transform);
            pillar.transform.position = new Vector3(24f, 6f, 24f);
            var pillarBox = pillar.AddComponent<BoxCollider>();
            pillarBox.size = new Vector3(8f, 12f, 8f);
            Physics.SyncTransforms();

            var rig = new CrowdPlayModeWorldRig(volume, world, root, 64f, 64f);
            rig.SpawnAgentsAndTransforms(32, 32, 32, seed);
            rig.UpdateMovingGoals(stepIndex: 0, goalCount: 4);
            return rig;
        }

        public static CrowdPlayModeWorldRig CreateTier1Standard1000World(int seed = 41)
        {
            var volume = CrowdBenchmarkScenarios.BuildUrbanCity(256, 64, 256, 1.0f, addHazardAreas: true);
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithInitialAgentCapacity(1152)
                .WithPhysicsFootholdRaycast(false)
                .WithLowAltitudeGroundSurfaceAvoidance(false);
            var world = new CrowdNavigationWorld(volume, ownsVolume: false, settings);
            var root = new GameObject("CrowdTier1Std1000Rig");

            var rig = new CrowdPlayModeWorldRig(volume, world, root, 256f, 256f);
            rig.SpawnAgentsAndTransforms(600, 250, 150, seed);
            rig.UpdateMovingGoals(stepIndex: 0, goalCount: 4);
            return rig;
        }

        public void UpdateMovingGoals(int stepIndex, int goalCount)
        {
            if (_goalBuffer.Length != goalCount)
            {
                _goalBuffer = new CrowdGoalDescriptor[goalCount];
            }

            var cx = WorldExtentX * 0.5f;
            var cz = WorldExtentZ * 0.5f;
            var radius = math.min(WorldExtentX, WorldExtentZ) * 0.30f;
            var phase = stepIndex * 0.03f;

            for (var i = 0; i < goalCount; i++)
            {
                var angle = phase + i * (math.PI * 2f / goalCount);
                var gx = math.clamp(cx + math.cos(angle) * radius, 6f, WorldExtentX - 6f);
                var gz = math.clamp(cz + math.sin(angle) * radius, 6f, WorldExtentZ - 6f);
                var gy = i % 2 == 0 ? 1.5f : 12.0f;
                _goalBuffer[i] = new CrowdGoalDescriptor(i + 1, new NavVec3(gx, gy, gz), radius: 2.0f);
            }

            World.SetGoals(_goalBuffer);
        }

        public void SyncAllTransforms(float dt)
        {
            CrowdTransformSyncUtility.SyncModeTransforms(World, LocomotionMode.Ground, GroundTransforms, dt);
            CrowdTransformSyncUtility.SyncModeTransforms(World, LocomotionMode.Surface, SurfaceTransforms, dt);
            CrowdTransformSyncUtility.SyncModeTransforms(World, LocomotionMode.Air, AirTransforms, dt);
        }

        private void SpawnAgentsAndTransforms(int groundCount, int surfaceCount, int airCount, int seed)
        {
            var rng = new System.Random(seed);
            var gTransforms = new Transform[groundCount];
            var sTransforms = new Transform[surfaceCount];
            var aTransforms = new Transform[airCount];

            for (var i = 0; i < groundCount; i++)
            {
                var x = 4f + (float)rng.NextDouble() * (WorldExtentX - 8f);
                var z = 4f + (float)rng.NextDouble() * (WorldExtentZ - 8f);
                var pos = new NavVec3(x, 1.5f, z);
                var desc = CrowdAgentDescriptor.Create(AgentProfile.Ground(), pos).WithGoalId((i % 4) + 1);
                World.AddAgent(desc);
                var go = new GameObject($"G_{i}");
                go.transform.SetParent(RootObject.transform);
                go.transform.position = new Vector3(x, 1.5f, z);
                SpawnedObjects.Add(go);
                gTransforms[i] = go.transform;
            }

            for (var i = 0; i < surfaceCount; i++)
            {
                var x = 4f + (float)rng.NextDouble() * (WorldExtentX - 8f);
                var z = 4f + (float)rng.NextDouble() * (WorldExtentZ - 8f);
                var pos = new NavVec3(x, 1.5f, z);
                var desc = CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), pos)
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId((i % 4) + 1);
                World.AddAgent(desc);
                var go = new GameObject($"S_{i}");
                go.transform.SetParent(RootObject.transform);
                go.transform.position = new Vector3(x, 1.5f, z);
                SpawnedObjects.Add(go);
                sTransforms[i] = go.transform;
            }

            for (var i = 0; i < airCount; i++)
            {
                var x = 6f + (float)rng.NextDouble() * (WorldExtentX - 12f);
                var z = 6f + (float)rng.NextDouble() * (WorldExtentZ - 12f);
                var y = 14f + (float)rng.NextDouble() * 10f;
                var pos = new NavVec3(x, y, z);
                var desc = CrowdAgentDescriptor.Create(AgentProfile.Air(), pos).WithGoalId((i % 4) + 1);
                World.AddAgent(desc);
                var go = new GameObject($"A_{i}");
                go.transform.SetParent(RootObject.transform);
                go.transform.position = new Vector3(x, y, z);
                SpawnedObjects.Add(go);
                aTransforms[i] = go.transform;
            }

            GroundCount = groundCount;
            SurfaceCount = surfaceCount;
            AirCount = airCount;
            GroundTransforms = new TransformAccessArray(gTransforms);
            SurfaceTransforms = new TransformAccessArray(sTransforms);
            AirTransforms = new TransformAccessArray(aTransforms);

            RecordExpectedBindings(LocomotionMode.Ground, gTransforms);
            RecordExpectedBindings(LocomotionMode.Surface, sTransforms);
            RecordExpectedBindings(LocomotionMode.Air, aTransforms);
        }

        private void RecordExpectedBindings(LocomotionMode mode, Transform[] transforms)
        {
            var ids = World.GetModeAgentIdsReadOnly(mode);
            var count = Math.Min(ids.Length, transforms.Length);
            for (var i = 0; i < count; i++)
            {
                ExpectedSyncBindings.Add(
                    new CrowdExpectedSyncBinding
                    {
                        Mode = mode,
                        AgentId = ids[i],
                        LocalIndex = i,
                        ExpectedTransformId = transforms[i].GetEntityId().GetHashCode(),
                    }
                );
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (GroundTransforms.isCreated)
            {
                GroundTransforms.Dispose();
            }

            if (SurfaceTransforms.isCreated)
            {
                SurfaceTransforms.Dispose();
            }

            if (AirTransforms.isCreated)
            {
                AirTransforms.Dispose();
            }

            World.Dispose();
            Volume.Dispose();
            if (RootObject != null)
            {
                UnityEngine.Object.DestroyImmediate(RootObject);
            }
        }
    }

    internal struct CrowdPathAEventRow
    {
        public long Frame;
        public long TimestampNs;
        public ulong ThreadId;
        public long Bytes;
        public bool InTarget;
        public string TopMarker;
    }

    internal static class CrowdPathABoundaryCapture
    {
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

        public static bool IsAvailable()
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

        public static long GetNativeFrameIndex()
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

        public static void Start()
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

        public static void Stop()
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

        public static int GetOverflowCount()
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

        public static List<CrowdPathAEventRow> ReadEvents()
        {
            var result = new List<CrowdPathAEventRow>();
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
                    )
                    {
                        var len = 0;
                        while (len < buf.Length && buf[len] != 0)
                        {
                            len++;
                        }

                        result.Add(
                            new CrowdPathAEventRow
                            {
                                Frame = frame,
                                TimestampNs = ts,
                                ThreadId = tid,
                                Bytes = bytes,
                                InTarget = inTarget != 0,
                                TopMarker = len > 0 ? Encoding.UTF8.GetString(buf, 0, len) : string.Empty,
                            }
                        );
                    }
                }
            }
            catch
            {
                // unavailable
            }
#endif
            return result;
        }
    }
}
