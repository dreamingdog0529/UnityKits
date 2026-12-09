using Unity.Burst;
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

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _velocityLookup = state.GetComponentLookup<PhysicsVelocity>(true);
            _massLookup = state.GetComponentLookup<PhysicsMass>(true);
            state.RequireForUpdate<DebrisLifetime>();
            state.RequireForUpdate<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            _velocityLookup.Update(ref state);
            _massLookup.Update(ref state);

            var ecbSingleton = SystemAPI.GetSingleton<EndFixedStepSimulationEntityCommandBufferSystem.Singleton>();
            var ecb = ecbSingleton.CreateCommandBuffer(state.WorldUnmanaged);
            var dt = SystemAPI.Time.DeltaTime;

            foreach (var (lifetimeRef, entity) in SystemAPI.Query<RefRW<DebrisLifetime>>().WithEntityAccess())
            {
                ref var lifetime = ref lifetimeRef.ValueRW;
                lifetime.ElapsedTime += dt;

                if (lifetime.MaxLifetime > 0f && lifetime.ElapsedTime >= lifetime.MaxLifetime)
                {
                    ecb.DestroyEntity(entity);
                    continue;
                }

                if (lifetime.IsSettled != 0 || !_velocityLookup.TryGetComponent(entity, out var velocity))
                {
                    continue;
                }

                var linearThresholdSq = lifetime.SleepSpeedThreshold * lifetime.SleepSpeedThreshold;
                var angularThresholdSq = lifetime.SleepAngularSpeedThreshold * lifetime.SleepAngularSpeedThreshold;

                if (
                    math.lengthsq(velocity.Linear) <= linearThresholdSq
                    && math.lengthsq(velocity.Angular) <= angularThresholdSq
                )
                {
                    lifetime.LowSpeedElapsed += dt;
                }
                else
                {
                    lifetime.LowSpeedElapsed = 0f;
                    continue;
                }

                if (lifetime.SleepDuration > 0f && lifetime.LowSpeedElapsed >= lifetime.SleepDuration)
                {
                    if (lifetime.RestBehavior == DebrisRestBehavior.Destroy)
                    {
                        ecb.DestroyEntity(entity);
                    }
                    else
                    {
                        lifetime.IsSettled = 1;
                        ecb.RemoveComponent<PhysicsVelocity>(entity);
                        if (_massLookup.HasComponent(entity))
                        {
                            ecb.RemoveComponent<PhysicsMass>(entity);
                        }

                        if (lifetime.MaxLifetime <= 0f)
                        {
                            ecb.RemoveComponent<DebrisLifetime>(entity);
                        }
                    }
                }
            }
        }
    }
}
