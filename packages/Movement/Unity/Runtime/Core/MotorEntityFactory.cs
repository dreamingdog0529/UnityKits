using System;
using Unity.CharacterController;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace UnityKits.Movement
{
    public static class MotorEntityFactory
    {
        public static Entity CreateCharacter(
            EntityManager entityManager,
            float3 position,
            float yawDegrees,
            in MotorShapeMeta shape,
            BlobAssetReference<MotorSettingsBlob> settingsBlob,
            bool simulateDynamicBody = true,
            CollisionFilter? filterOverride = null
        )
        {
            if (!settingsBlob.IsCreated)
            {
                throw new ArgumentException("MotorSettingsBlob reference must be created.", nameof(settingsBlob));
            }

            ref var settings = ref settingsBlob.Value;
            var filter = filterOverride ?? CreateFilter(settings.CollisionLayers);
            var colliderSet = MotorColliderCache.GetOrCreateSet(entityManager.World, in shape, filter);

            var entity = entityManager.CreateEntity();
            var rotation = quaternion.RotateY(math.radians(yawDegrees));
            entityManager.AddComponentData(entity, LocalTransform.FromPositionRotation(position, rotation));
            entityManager.AddComponentData(
                entity,
                new LocalToWorld { Value = float4x4.TRS(position, rotation, new float3(1f)) }
            );
            entityManager.AddComponentData(entity, new PhysicsCollider { Value = colliderSet.StandingCollider });
            entityManager.AddSharedComponent(entity, new PhysicsWorldIndex());
            entityManager.AddComponent<Simulate>(entity);

            var authoringProps = BuildAuthoringProperties(in settings, simulateDynamicBody, 5, 4);
            KinematicCharacterUtilities.CreateCharacter(entityManager, entity, authoringProps);

            entityManager.AddComponentData(entity, new MotorConfig { Settings = settingsBlob });
            entityManager.AddComponentData(entity, shape);
            entityManager.AddComponentData(entity, colliderSet);
            entityManager.AddComponentData(entity, new MotorInput());
            entityManager.AddComponentData(entity, MotorGameplayState.CreateDefault(yawDegrees, shape.StandingHeight));

            var jumpState = default(MotorJumpState);
            jumpState.Reset(settings.Jump.MaxJumps);
            entityManager.AddComponentData(entity, jumpState);
            entityManager.AddComponentData(entity, new MotorCrouchState());
            entityManager.AddComponentData(entity, new MotorRootMotion());

            entityManager.AddComponentData(entity, new MotorPendingMotion());
            entityManager.SetComponentEnabled<MotorPendingMotion>(entity, false);
            entityManager.AddComponentData(entity, new MotorExternalForce());
            entityManager.SetComponentEnabled<MotorExternalForce>(entity, false);
            entityManager.AddComponentData(entity, new MotorEventFlags());
            entityManager.SetComponentEnabled<MotorEventFlags>(entity, false);

            entityManager.AddBuffer<MotorIgnoredEntity>(entity);
            return entity;
        }

        public static Entity CreateCrowdCharacter(
            EntityManager entityManager,
            float3 position,
            float yawDegrees,
            in MotorShapeMeta shape,
            BlobAssetReference<MotorSettingsBlob> settingsBlob,
            CollisionFilter? filterOverride = null
        )
        {
            if (!settingsBlob.IsCreated)
            {
                throw new ArgumentException("MotorSettingsBlob reference must be created.", nameof(settingsBlob));
            }

            ref var settings = ref settingsBlob.Value;
            var filter = filterOverride ?? CreateFilter(settings.CollisionLayers);
            var colliderSet = MotorColliderCache.GetOrCreateSet(entityManager.World, in shape, filter);

            var entity = entityManager.CreateEntity();
            var rotation = quaternion.RotateY(math.radians(yawDegrees));
            entityManager.AddComponentData(entity, LocalTransform.FromPositionRotation(position, rotation));
            entityManager.AddComponentData(
                entity,
                new LocalToWorld { Value = float4x4.TRS(position, rotation, new float3(1f)) }
            );
            entityManager.AddComponentData(entity, new PhysicsCollider { Value = colliderSet.StandingCollider });
            entityManager.AddSharedComponent(entity, new PhysicsWorldIndex());
            entityManager.AddComponent<Simulate>(entity);

            var authoringProps = BuildAuthoringProperties(
                in settings,
                simulateDynamicBody: false,
                maxCollisionIterations: 3,
                maxDepenetrationIterations: 2
            );
            KinematicCharacterUtilities.CreateCharacter(entityManager, entity, authoringProps);

            entityManager.AddComponentData(entity, new MotorConfig { Settings = settingsBlob });
            entityManager.AddComponentData(entity, shape);
            entityManager.AddComponentData(entity, colliderSet);
            entityManager.AddComponentData(entity, new MotorInput());
            entityManager.AddComponentData(entity, MotorGameplayState.CreateDefault(yawDegrees, shape.StandingHeight));
            return entity;
        }

        private static CollisionFilter CreateFilter(uint collisionLayers)
        {
            var mask = collisionLayers != 0u ? collisionLayers : ~0u;
            return new CollisionFilter
            {
                BelongsTo = mask,
                CollidesWith = mask,
                GroupIndex = 0,
            };
        }

        private static AuthoringKinematicCharacterProperties BuildAuthoringProperties(
            in MotorSettingsBlob settings,
            bool simulateDynamicBody,
            byte maxCollisionIterations,
            byte maxDepenetrationIterations
        )
        {
            var props = AuthoringKinematicCharacterProperties.GetDefault();
            props.EvaluateGrounding = true;
            props.SnapToGround = settings.Grounding.SnapDistance > 0.01f;
            props.GroundSnappingDistance = settings.Grounding.SnapDistance;
            props.MaxGroundedSlopeAngle = settings.SlopeLimitDegrees;
            props.DetectMovementCollisions = true;
            props.DecollideFromOverlaps = true;
            props.MaxContinuousCollisionsIterations = maxCollisionIterations;
            props.MaxOverlapDecollisionIterations = maxDepenetrationIterations;
            props.SimulateDynamicBody = simulateDynamicBody;
            props.Mass = math.max(0.001f, settings.Mass);
            props.InterpolatePosition = false;
            props.InterpolateRotation = false;
            return props;
        }
    }
}
