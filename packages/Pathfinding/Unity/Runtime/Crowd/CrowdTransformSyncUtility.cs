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
    }
}
