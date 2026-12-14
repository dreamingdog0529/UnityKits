using System.Diagnostics;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Jobs;
using UnityKits.Pathfinding.Crowd.Internal;

namespace UnityKits.Pathfinding.Crowd
{
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstCrowdTransformSyncJob : IJobParallelForTransform
    {
        private const float MinVelocitySq = 1e-4f;
        private const float ParallelDotLimit = 0.99f;

        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<float3> Velocities;

        [ReadOnly]
        public NativeArray<float3> Normals;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        public byte AlignToSurfaceNormal;
        public float RotationLerpAlpha;

        public void Execute(int index, TransformAccess transform)
        {
            if (index >= Positions.Length || ActiveFlags[index] == 0)
            {
                return;
            }

            transform.position = Positions[index];
            var vel = Velocities[index];
            if (math.lengthsq(vel) <= MinVelocitySq)
            {
                return;
            }

            var up =
                AlignToSurfaceNormal != 0
                    ? math.normalizesafe(Normals[index], new float3(0f, 1f, 0f))
                    : new float3(0f, 1f, 0f);
            var forward =
                AlignToSurfaceNormal != 0
                    ? math.normalizesafe(vel - up * math.dot(vel, up), math.normalize(vel))
                    : math.normalizesafe(new float3(vel.x, 0f, vel.z), math.normalize(vel));
            if (math.lengthsq(forward) <= MinVelocitySq)
            {
                return;
            }

            if (math.abs(math.dot(forward, up)) > ParallelDotLimit)
            {
                up = math.abs(forward.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
            }

            var targetRot = quaternion.LookRotationSafe(forward, up);
            if (RotationLerpAlpha >= 0.999f)
            {
                transform.rotation = targetRot;
            }
            else
            {
                quaternion currentRot = transform.rotation;
                transform.rotation = math.slerp(currentRot, targetRot, RotationLerpAlpha);
            }
        }
    }

    // Non-Entities parallel visual Transform synchronization via TransformAccessArray + ScheduleByRef (Unity 6.3).
    public static class CrowdTransformSyncUtility
    {
        public const float DefaultRotationLerpSpeed = 12.0f;

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
        private static bool _burstWarmedUp;

        internal static void WarmupBurst()
        {
            if (_burstWarmedUp)
            {
                return;
            }

            _burstWarmedUp = true;
            var go = new GameObject("CrowdTransformSyncWarmup");
            var arr = new TransformAccessArray(new[] { go.transform });
            var f3 = new NativeArray<float3>(1, Allocator.TempJob);
            var act = new NativeArray<byte>(1, Allocator.TempJob);
            try
            {
                var job = new BurstCrowdTransformSyncJob
                {
                    Positions = f3,
                    Velocities = f3,
                    Normals = f3,
                    ActiveFlags = act,
                    AlignToSurfaceNormal = 0,
                    RotationLerpAlpha = 1f,
                };
                IJobParallelForTransformExtensions.ScheduleByRef(ref job, arr).Complete();
            }
            finally
            {
                f3.Dispose();
                act.Dispose();
                arr.Dispose();
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// Synchronizes a single locomotion mode's agent poses into <paramref name="transforms"/> via
        /// <see cref="IJobParallelForTransform"/>.
        /// Usage requirement for parallel execution: distribute agent Transforms across multiple independent
        /// root hierarchies (e.g. 8–16 root objects) rather than parenting all agents under a single root
        /// Transform, because Unity executes <see cref="IJobParallelForTransform"/> serially per root hierarchy.
        /// </summary>
        public static double SyncModeTransforms(
            CrowdNavigationWorld world,
            LocomotionMode mode,
            TransformAccessArray transforms,
            float deltaTime,
            float rotationLerpSpeed = DefaultRotationLerpSpeed
        )
        {
            if (world == null || !transforms.isCreated || transforms.length == 0)
            {
                return 0.0;
            }

            var sink = world.MeasurementSink;
            var spanId = sink != null ? sink.NextSpanId() : 0L;
            var frame = sink != null ? Time.frameCount : 0;
            if (sink != null)
            {
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.TransformSyncMarker, spanId);
            }

            var startTicks = Stopwatch.GetTimestamp();
            world.GetModeSoaReadOnly(mode, out var pos, out var vel, out var norm, out var act, out var count);
            var expectedActive = 0;
            var syncedActive = 0;
            var bindingStart = sink != null ? sink.BeginSyncBindings() : 0;
            if (sink != null && count > 0)
            {
                var agentIds = world.GetModeAgentIdsReadOnly(mode);
                var syncBound = math.min(count, transforms.length);
                for (var i = 0; i < count; i++)
                {
                    if (act[i] != 0)
                    {
                        expectedActive++;
                        var actualTransformId = 0;
                        if (i < syncBound)
                        {
                            var tr = transforms[i];
                            if (tr != null)
                            {
                                actualTransformId = tr.GetEntityId().GetHashCode();
                                syncedActive++;
                            }
                        }

                        sink.RecordSyncBinding(agentIds[i], i, actualTransformId);
                    }
                }
            }

            var bindingCount = sink != null ? sink.SyncBindingCount - bindingStart : 0;

            sink?.TryExecuteMainInjection(CrowdTraceSite.TransformSync, world.CurrentStepId, frame);

            if (count > 0 && transforms.length > 0)
            {
                var job = new BurstCrowdTransformSyncJob
                {
                    Positions = pos,
                    Velocities = vel,
                    Normals = norm,
                    ActiveFlags = act,
                    AlignToSurfaceNormal = (byte)(mode == LocomotionMode.Surface ? 1 : 0),
                    RotationLerpAlpha = math.saturate(math.max(0f, deltaTime) * math.max(0f, rotationLerpSpeed)),
                };
                var handle = IJobParallelForTransformExtensions.ScheduleByRef(ref job, transforms);
                handle.Complete();
            }

            var endTicks = Stopwatch.GetTimestamp();
            if (sink != null)
            {
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.TransformSyncMarker);
                sink.RecordSpan(
                    world.WorldId,
                    world.CurrentStepId,
                    frame,
                    spanId,
                    CrowdTraceCategory.TransformSync,
                    CrowdTraceSite.TransformSync,
                    startTicks,
                    endTicks,
                    count
                );
                var tid = System.Threading.Thread.CurrentThread.ManagedThreadId;
                sink.RecordSyncFact(
                    new CrowdSyncFactRow
                    {
                        StepId = world.CurrentStepId,
                        Frame = frame,
                        SpanId = spanId,
                        Mode = mode,
                        ExpectedAgentCount = expectedActive,
                        SyncedAgentCount = syncedActive,
                        TransformArrayLength = transforms.length,
                        BindingStartOffset = bindingStart,
                        BindingCount = bindingCount,
                        BeginTick = startTicks,
                        EndTick = endTicks,
                        Hz = Stopwatch.Frequency,
                        ThreadId = tid,
                    }
                );
            }

            var ms = (endTicks - startTicks) * TicksToMs;
            world.RecordExternalTransformSyncWindow(world.CurrentStepId, startTicks, endTicks);
            return ms;
        }

        /// <summary>
        /// Synchronizes Ground, Surface, and Air agent poses into their respective <see cref="TransformAccessArray"/>s
        /// concurrently via <see cref="IJobParallelForTransform"/>.
        /// Usage requirement for parallel execution: distribute agent Transforms across multiple independent
        /// root hierarchies (e.g. 8–16 root objects) rather than parenting all agents under a single root
        /// Transform, because Unity executes <see cref="IJobParallelForTransform"/> serially per root hierarchy.
        /// </summary>
        public static double SyncAllModesTransforms(
            CrowdNavigationWorld world,
            TransformAccessArray groundTransforms,
            TransformAccessArray surfaceTransforms,
            TransformAccessArray airTransforms,
            float deltaTime,
            float rotationLerpSpeed = DefaultRotationLerpSpeed
        )
        {
            if (world == null)
            {
                return 0.0;
            }

            var sink = world.MeasurementSink;
            var spanId = sink != null ? sink.NextSpanId() : 0L;
            var frame = sink != null ? Time.frameCount : 0;
            if (sink != null)
            {
                CrowdMeasurementMarkers.BeginWithSpanId(CrowdMeasurementMarkers.TransformSyncMarker, spanId);
            }

            var startTicks = Stopwatch.GetTimestamp();
            sink?.TryExecuteMainInjection(CrowdTraceSite.TransformSync, world.CurrentStepId, frame);

            var rotAlpha = math.saturate(math.max(0f, deltaTime) * math.max(0f, rotationLerpSpeed));

            JobHandle hG = default;
            var gCount = 0;
            if (groundTransforms.isCreated && groundTransforms.length > 0)
            {
                world.GetModeSoaReadOnly(
                    LocomotionMode.Ground,
                    out var pos,
                    out var vel,
                    out var norm,
                    out var act,
                    out gCount
                );
                if (gCount > 0)
                {
                    var job = new BurstCrowdTransformSyncJob
                    {
                        Positions = pos,
                        Velocities = vel,
                        Normals = norm,
                        ActiveFlags = act,
                        AlignToSurfaceNormal = 0,
                        RotationLerpAlpha = rotAlpha,
                    };
                    hG = IJobParallelForTransformExtensions.ScheduleByRef(ref job, groundTransforms);
                }
            }

            JobHandle hS = default;
            var sCount = 0;
            if (surfaceTransforms.isCreated && surfaceTransforms.length > 0)
            {
                world.GetModeSoaReadOnly(
                    LocomotionMode.Surface,
                    out var pos,
                    out var vel,
                    out var norm,
                    out var act,
                    out sCount
                );
                if (sCount > 0)
                {
                    var job = new BurstCrowdTransformSyncJob
                    {
                        Positions = pos,
                        Velocities = vel,
                        Normals = norm,
                        ActiveFlags = act,
                        AlignToSurfaceNormal = 1,
                        RotationLerpAlpha = rotAlpha,
                    };
                    hS = IJobParallelForTransformExtensions.ScheduleByRef(ref job, surfaceTransforms);
                }
            }

            JobHandle hA = default;
            var aCount = 0;
            if (airTransforms.isCreated && airTransforms.length > 0)
            {
                world.GetModeSoaReadOnly(
                    LocomotionMode.Air,
                    out var pos,
                    out var vel,
                    out var norm,
                    out var act,
                    out aCount
                );
                if (aCount > 0)
                {
                    var job = new BurstCrowdTransformSyncJob
                    {
                        Positions = pos,
                        Velocities = vel,
                        Normals = norm,
                        ActiveFlags = act,
                        AlignToSurfaceNormal = 0,
                        RotationLerpAlpha = rotAlpha,
                    };
                    hA = IJobParallelForTransformExtensions.ScheduleByRef(ref job, airTransforms);
                }
            }

            JobHandle.ScheduleBatchedJobs();
            JobHandle.CombineDependencies(hG, hS, hA).Complete();

            var endTicks = Stopwatch.GetTimestamp();
            var bindingStartTicks = endTicks;
            var bindingEndTicks = endTicks;
            if (sink != null)
            {
                CrowdMeasurementMarkers.End(CrowdMeasurementMarkers.TransformSyncMarker);
                sink.RecordSpan(
                    world.WorldId,
                    world.CurrentStepId,
                    frame,
                    spanId,
                    CrowdTraceCategory.TransformSync,
                    CrowdTraceSite.TransformSync,
                    startTicks,
                    endTicks,
                    gCount + sCount + aCount
                );
                bindingStartTicks = Stopwatch.GetTimestamp();
                RecordModeSyncFact(
                    sink,
                    world,
                    LocomotionMode.Ground,
                    groundTransforms,
                    frame,
                    spanId,
                    startTicks,
                    endTicks
                );
                RecordModeSyncFact(
                    sink,
                    world,
                    LocomotionMode.Surface,
                    surfaceTransforms,
                    frame,
                    spanId,
                    startTicks,
                    endTicks
                );
                RecordModeSyncFact(sink, world, LocomotionMode.Air, airTransforms, frame, spanId, startTicks, endTicks);
                bindingEndTicks = Stopwatch.GetTimestamp();
            }

            var ms = (endTicks - startTicks) * TicksToMs;
            world.RecordExternalTransformSyncWindow(world.CurrentStepId, startTicks, endTicks);
            world.RecordExternalTransformSyncBindingWindow(world.CurrentStepId, bindingStartTicks, bindingEndTicks);
            return ms;
        }

        internal static void RecordAllModeSyncBindingsForControl(
            CrowdMeasurementSink sink,
            CrowdNavigationWorld world,
            TransformAccessArray groundTransforms,
            TransformAccessArray surfaceTransforms,
            TransformAccessArray airTransforms,
            int frame,
            long spanId,
            long startTicks,
            long endTicks
        )
        {
            RecordModeSyncFact(
                sink,
                world,
                LocomotionMode.Ground,
                groundTransforms,
                frame,
                spanId,
                startTicks,
                endTicks
            );
            RecordModeSyncFact(
                sink,
                world,
                LocomotionMode.Surface,
                surfaceTransforms,
                frame,
                spanId,
                startTicks,
                endTicks
            );
            RecordModeSyncFact(sink, world, LocomotionMode.Air, airTransforms, frame, spanId, startTicks, endTicks);
        }

        private static void RecordModeSyncFact(
            CrowdMeasurementSink sink,
            CrowdNavigationWorld world,
            LocomotionMode mode,
            TransformAccessArray transforms,
            int frame,
            long spanId,
            long startTicks,
            long endTicks
        )
        {
            if (!transforms.isCreated || transforms.length == 0)
            {
                return;
            }

            world.GetModeSoaReadOnly(mode, out _, out _, out _, out var act, out var count);
            var expectedActive = 0;
            var syncedActive = 0;
            var bindingStart = sink.BeginSyncBindings();
            if (count > 0)
            {
                var agentIds = world.GetModeAgentIdsReadOnly(mode);
                var syncBound = math.min(count, transforms.length);
                for (var i = 0; i < count; i++)
                {
                    if (act[i] != 0)
                    {
                        expectedActive++;
                        var actualTransformId = 0;
                        if (i < syncBound)
                        {
                            var tr = transforms[i];
                            if (tr != null)
                            {
                                actualTransformId = tr.GetEntityId().GetHashCode();
                                syncedActive++;
                            }
                        }

                        sink.RecordSyncBinding(agentIds[i], i, actualTransformId);
                    }
                }
            }

            var bindingCount = sink.SyncBindingCount - bindingStart;
            sink.RecordSyncFact(
                new CrowdSyncFactRow
                {
                    StepId = world.CurrentStepId,
                    Frame = frame,
                    SpanId = spanId,
                    Mode = mode,
                    ExpectedAgentCount = expectedActive,
                    SyncedAgentCount = syncedActive,
                    TransformArrayLength = transforms.length,
                    BindingStartOffset = bindingStart,
                    BindingCount = bindingCount,
                    BeginTick = startTicks,
                    EndTick = endTicks,
                    Hz = Stopwatch.Frequency,
                    ThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId,
                }
            );
        }
    }
}
