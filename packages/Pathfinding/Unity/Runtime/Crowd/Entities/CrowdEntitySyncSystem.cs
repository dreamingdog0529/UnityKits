using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace UnityKits.Pathfinding.Crowd.Entities
{
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    public partial struct SyncCrowdEntityTransformJob : IJobEntity
    {
        private const float MinVelocitySq = 1e-4f;
        private const float ParallelDotLimit = 0.99f;

        public int TargetWorldId;
        public LocomotionMode TargetMode;
        public float RotationLerpAlpha;

        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<float3> Velocities;

        [ReadOnly]
        public NativeArray<float3> Normals;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        public void Execute(
            in CrowdAgentEntityData agentData,
            ref LocalTransform transform,
            ref CrowdAgentEntityVelocity velocity,
            ref CrowdAgentEntityNormal normal
        )
        {
            if (agentData.WorldId != TargetWorldId || agentData.Mode != TargetMode)
            {
                return;
            }

            var idx = agentData.LocalAgentIndex;
            if ((uint)idx >= (uint)Positions.Length || ActiveFlags[idx] == 0)
            {
                return;
            }

            var pos = Positions[idx];
            var vel = Velocities[idx];
            var surfNorm = Normals[idx];

            transform.Position = pos;
            velocity.Value = vel;
            normal.Value = surfNorm;

            if (math.lengthsq(vel) <= MinVelocitySq)
            {
                return;
            }

            var up =
                agentData.AlignToSurfaceNormal != 0
                    ? math.normalizesafe(surfNorm, new float3(0f, 1f, 0f))
                    : new float3(0f, 1f, 0f);
            var forward =
                agentData.AlignToSurfaceNormal != 0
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
            transform.Rotation =
                RotationLerpAlpha >= 0.999f ? targetRot : math.slerp(transform.Rotation, targetRot, RotationLerpAlpha);
        }
    }

    // DOTS Gate 1 sync system pushing unmanaged CrowdNavigationWorld SoA outputs into Entities LocalTransform via Burst IJobEntity.
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial struct CrowdEntitySyncSystem : ISystem
    {
        private const float DefaultRotationLerpSpeed = 12.0f;
        private static readonly List<(int WorldId, CrowdNavigationWorld World)> RegisteredScratch = new(8);
        private EntityQuery _agentQuery;

        public void OnCreate(ref SystemState state)
        {
            _agentQuery = state.GetEntityQuery(
                ComponentType.ReadOnly<CrowdAgentEntityData>(),
                ComponentType.ReadWrite<LocalTransform>(),
                ComponentType.ReadWrite<CrowdAgentEntityVelocity>(),
                ComponentType.ReadWrite<CrowdAgentEntityNormal>()
            );
            state.RequireForUpdate(_agentQuery);
        }

        public void OnUpdate(ref SystemState state)
        {
            CrowdEntityWorldRegistry.CopyRegisteredWorlds(RegisteredScratch);
            if (RegisteredScratch.Count == 0)
            {
                return;
            }

            var dt = math.clamp(SystemAPI.Time.DeltaTime, 0f, 0.1f);
            var lerpAlpha = math.saturate(dt * DefaultRotationLerpSpeed);

            for (var i = 0; i < RegisteredScratch.Count; i++)
            {
                var (worldId, world) = RegisteredScratch[i];
                if (world == null || world.ActiveAgentCount == 0)
                {
                    continue;
                }

                for (var modeIdx = 0; modeIdx < 3; modeIdx++)
                {
                    var mode = (LocomotionMode)modeIdx;
                    world.GetModeSoaReadOnly(mode, out var pos, out var vel, out var norm, out var act, out var len);
                    if (len <= 0)
                    {
                        continue;
                    }

                    var job = new SyncCrowdEntityTransformJob
                    {
                        TargetWorldId = worldId,
                        TargetMode = mode,
                        RotationLerpAlpha = lerpAlpha,
                        Positions = pos,
                        Velocities = vel,
                        Normals = norm,
                        ActiveFlags = act,
                    };
                    state.Dependency = job.ScheduleParallel(state.Dependency);
                }
            }
        }
    }
}
