using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;

namespace UnityKits.Pathfinding.FlowField
{
    public struct FlowFieldAgent : IComponentData
    {
        public float MaxSpeed;
        public float Radius;
        public float StoppingDistance;
        public float FlankWeight;
        public float3 SurfaceNormal;

        public static FlowFieldAgent CreateDefault(float maxSpeed = 5f, float radius = 0.4f) =>
            new()
            {
                MaxSpeed = maxSpeed,
                Radius = radius,
                StoppingDistance = 0f,
                FlankWeight = 0f,
                SurfaceNormal = new float3(0f, 1f, 0f),
            };
    }

    public struct FlowFieldVelocity : IComponentData
    {
        public float3 Velocity;
        public float3 DesiredDirection;
        public float3 SeparationForce;
    }

    public struct FlowFieldGoal : IComponentData
    {
        public byte Active;
    }

    /// <summary>
    /// Entities 6.6 準拠のアンマネージド IComponentData。
    /// FlowFieldWorldRegistry に登録した FlowFieldWorld / FlowFieldCrowdSimulation を参照する。
    /// </summary>
    public struct FlowFieldWorldRef : IComponentData
    {
        public int WorldId;
        public byte IntegrateTransform;

        public static FlowFieldWorldRef Create(int worldId, bool integrateTransform = true) =>
            new() { WorldId = worldId, IntegrateTransform = integrateTransform ? (byte)1 : (byte)0 };
    }

    /// <summary>
    /// アンマネージドな FlowFieldWorldRef から FlowFieldWorld と FlowFieldCrowdSimulation を解決するレジストリ。
    /// </summary>
    public static partial class FlowFieldWorldRegistry
    {
        private readonly struct Entry
        {
            public readonly FlowFieldWorld Field;
            public readonly FlowFieldCrowdSimulation Crowd;

            public Entry(FlowFieldWorld field, FlowFieldCrowdSimulation crowd)
            {
                Field = field;
                Crowd = crowd;
            }
        }

        private static readonly object Sync = new();

        [AutoStaticsCleanup]
        private static readonly Dictionary<int, Entry> Entries = new();

        [AutoStaticsCleanup]
        private static int _nextId = 1;

        public static int Register(FlowFieldWorld field, FlowFieldCrowdSimulation crowd)
        {
            if (field is null)
            {
                throw new ArgumentNullException(nameof(field));
            }

            if (crowd is null)
            {
                throw new ArgumentNullException(nameof(crowd));
            }

            lock (Sync)
            {
                var id = _nextId++;
                Entries[id] = new Entry(field, crowd);
                return id;
            }
        }

        public static bool Unregister(int worldId)
        {
            lock (Sync)
            {
                return Entries.Remove(worldId);
            }
        }

        internal static bool TryGet(int worldId, out FlowFieldWorld field, out FlowFieldCrowdSimulation crowd)
        {
            lock (Sync)
            {
                if (Entries.TryGetValue(worldId, out var entry))
                {
                    field = entry.Field;
                    crowd = entry.Crowd;
                    return true;
                }
            }

            field = null!;
            crowd = null!;
            return false;
        }
    }

    public partial struct FlowFieldCrowdSystem : ISystem
    {
        private EntityQuery _agentQuery;
        private EntityQuery _goalQuery;

        public void OnCreate(ref SystemState state)
        {
            _agentQuery = SystemAPI.QueryBuilder().WithAll<LocalTransform, FlowFieldAgent, FlowFieldVelocity>().Build();
            _goalQuery = SystemAPI.QueryBuilder().WithAll<LocalTransform, FlowFieldGoal>().Build();

            state.RequireForUpdate<FlowFieldAgent>();
            state.RequireForUpdate<FlowFieldWorldRef>();
        }

        public void OnUpdate(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingleton<FlowFieldWorldRef>(out var worldRef))
            {
                return;
            }

            if (!FlowFieldWorldRegistry.TryGet(worldRef.WorldId, out var field, out var crowd))
            {
                return;
            }

            // 1. Sync active FlowFieldGoal entities into multi-goal FlowFieldWorld.
            var goalCount = _goalQuery.CalculateEntityCount();
            if (goalCount > 0)
            {
                var goalBuffer = new NativeList<float3>(goalCount, Allocator.Temp);
                try
                {
                    foreach (var (transform, goal) in SystemAPI.Query<RefRO<LocalTransform>, RefRO<FlowFieldGoal>>())
                    {
                        if (goal.ValueRO.Active != 0)
                        {
                            goalBuffer.Add(transform.ValueRO.Position);
                        }
                    }

                    if (goalBuffer.Length > 0)
                    {
                        field.SetGoals(goalBuffer.AsArray().AsReadOnlySpan());
                    }
                }
                finally
                {
                    goalBuffer.Dispose();
                }
            }

            // 2. Sync ECS agents into SoA crowd simulation.
            var agentCount = _agentQuery.CalculateEntityCount();
            if (agentCount == 0)
            {
                return;
            }

            crowd.Clear();
            crowd.EnsureCapacity(agentCount);

            foreach (
                var (transform, agent) in SystemAPI
                    .Query<RefRO<LocalTransform>, RefRO<FlowFieldAgent>>()
                    .WithAll<FlowFieldVelocity>()
            )
            {
                crowd.AddAgent(
                    transform.ValueRO.Position,
                    agent.ValueRO.MaxSpeed,
                    agent.ValueRO.Radius,
                    agent.ValueRO.StoppingDistance,
                    agent.ValueRO.FlankWeight,
                    agent.ValueRO.SurfaceNormal
                );
            }

            // 3. Execute Burst-compiled FlowField + SortJob + Spatial Hashing Separation pipeline.
            var dt = math.max(1e-4f, SystemAPI.Time.DeltaTime);
            var integrate = worldRef.IntegrateTransform != 0;
            crowd.Step(field, dt, integratePositions: integrate);

            // 4. Write results back to ECS components.
            var positions = crowd.Positions;
            var velocities = crowd.Velocities;
            var directions = crowd.DesiredDirections;
            var separations = crowd.SeparationForces;
            var normals = crowd.SurfaceNormals;

            var idx = 0;
            foreach (
                var (transform, agent, velocity) in SystemAPI.Query<
                    RefRW<LocalTransform>,
                    RefRW<FlowFieldAgent>,
                    RefRW<FlowFieldVelocity>
                >()
            )
            {
                if (integrate)
                {
                    transform.ValueRW.Position = positions[idx];
                }

                agent.ValueRW.SurfaceNormal = normals[idx];
                velocity.ValueRW = new FlowFieldVelocity
                {
                    Velocity = velocities[idx],
                    DesiredDirection = directions[idx],
                    SeparationForce = separations[idx],
                };
                idx++;
            }
        }
    }
}
