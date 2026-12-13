using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Jobs;
using UnityKits.Pathfinding.Crowd;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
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
}
