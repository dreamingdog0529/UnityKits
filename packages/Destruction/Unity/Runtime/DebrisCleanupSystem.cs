using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace UnityKits.Destruction
{
    [BurstCompile]
    [UpdateInGroup(typeof(DestructionSystemGroup))]
    [UpdateAfter(typeof(ChunkDetachmentSystem))]
    public partial struct DebrisCleanupSystem : ISystem
    {
        private ComponentLookup<PhysicsVelocity> _velocityLookup;
        private ComponentLookup<PhysicsMass> _massLookup;
        private BufferLookup<ClusterChunkElement> _chunkBufferLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _velocityLookup = state.GetComponentLookup<PhysicsVelocity>(true);
            _massLookup = state.GetComponentLookup<PhysicsMass>(true);
            _chunkBufferLookup = state.GetBufferLookup<ClusterChunkElement>(true);
            state.RequireForUpdate<DebrisLifetime>();
            state.RequireForUpdate<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            _velocityLookup.Update(ref state);
            _massLookup.Update(ref state);
            _chunkBufferLookup.Update(ref state);

            var ecbSingleton = SystemAPI.GetSingleton<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>();
            var ecb = ecbSingleton.CreateCommandBuffer(state.WorldUnmanaged).AsParallelWriter();

            var job = new DebrisCleanupJob
            {
                DeltaTime = SystemAPI.Time.DeltaTime,
                VelocityLookup = _velocityLookup,
                MassLookup = _massLookup,
                ChunkBufferLookup = _chunkBufferLookup,
                Ecb = ecb,
            };

            state.Dependency = job.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        private partial struct DebrisCleanupJob : IJobEntity
        {
            public float DeltaTime;

            [ReadOnly]
            public ComponentLookup<PhysicsVelocity> VelocityLookup;

            [ReadOnly]
            public ComponentLookup<PhysicsMass> MassLookup;

            [ReadOnly]
            public BufferLookup<ClusterChunkElement> ChunkBufferLookup;

            public EntityCommandBuffer.ParallelWriter Ecb;

            private void Execute([ChunkIndexInQuery] int chunkIndex, Entity entity, ref DebrisLifetime lifetime)
            {
                lifetime.ElapsedTime += DeltaTime;

                if (lifetime.MaxLifetime > 0f && lifetime.ElapsedTime >= lifetime.MaxLifetime)
                {
                    DestroyDebrisEntity(chunkIndex, entity);
                    return;
                }

                if (lifetime.IsSettled != 0 || !VelocityLookup.TryGetComponent(entity, out var velocity))
                {
                    return;
                }

                var linearThresholdSq = lifetime.SleepSpeedThreshold * lifetime.SleepSpeedThreshold;
                var angularThresholdSq = lifetime.SleepAngularSpeedThreshold * lifetime.SleepAngularSpeedThreshold;

                if (
                    math.lengthsq(velocity.Linear) <= linearThresholdSq
                    && math.lengthsq(velocity.Angular) <= angularThresholdSq
                )
                {
                    lifetime.LowSpeedElapsed += DeltaTime;
                }
                else
                {
                    lifetime.LowSpeedElapsed = 0f;
                    return;
                }

                if (lifetime.SleepDuration > 0f && lifetime.LowSpeedElapsed >= lifetime.SleepDuration)
                {
                    if (lifetime.RestBehavior == DebrisRestBehavior.Destroy)
                    {
                        DestroyDebrisEntity(chunkIndex, entity);
                    }
                    else
                    {
                        lifetime.IsSettled = 1;
                        Ecb.RemoveComponent<PhysicsVelocity>(chunkIndex, entity);
                        if (MassLookup.HasComponent(entity))
                        {
                            Ecb.RemoveComponent<PhysicsMass>(chunkIndex, entity);
                        }

                        if (lifetime.MaxLifetime <= 0f)
                        {
                            Ecb.RemoveComponent<DebrisLifetime>(chunkIndex, entity);
                        }
                    }
                }
            }

            private void DestroyDebrisEntity(int sortKey, Entity entity)
            {
                if (ChunkBufferLookup.TryGetBuffer(entity, out var chunks))
                {
                    for (var i = 0; i < chunks.Length; i++)
                    {
                        var chunk = chunks[i];
                        if (chunk.State == ChunkState.Attached && chunk.ChunkEntity != Entity.Null)
                        {
                            Ecb.DestroyEntity(sortKey, chunk.ChunkEntity);
                        }
                    }
                }

                Ecb.DestroyEntity(sortKey, entity);
            }
        }
    }
}
