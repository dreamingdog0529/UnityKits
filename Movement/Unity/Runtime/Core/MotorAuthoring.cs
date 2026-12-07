using Unity.CharacterController;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

namespace UnityKits.Movement
{
    public sealed class MotorAuthoring : MonoBehaviour
    {
        public MotorShapeType ShapeType = MotorShapeType.Capsule;
        public float Radius = 0.5f;
        public float StandingHeight = 2.0f;
        public Vector3 BoxSize = new Vector3(1.0f, 2.0f, 1.0f);
        public float BoxBevelRadius = 0.01f;
        public bool CrouchEnabled = true;
        public float CrouchHeight = 1.25f;
        public float MaxSpeed = 5f;
        public float Acceleration = 20f;
        public float GroundFriction = 8f;
        public float Gravity = -9.81f;
        public float MaxStepHeight = 0.45f;
        public float SlopeLimitDegrees = 50f;
        public float Mass = 1f;
        public bool LightweightCrowdMode;
        public bool SimulateDynamicBody = true;
    }

    public sealed class MotorAuthoringBaker : Baker<MotorAuthoring>
    {
        public override void Bake(MotorAuthoring authoring)
        {
            var entity = GetEntity(TransformUsageFlags.Dynamic);

            var shape = authoring.ShapeType switch
            {
                MotorShapeType.Sphere => MotorShapeMeta.CreateSphere(authoring.Radius),
                MotorShapeType.Box => MotorShapeMeta.CreateBox(
                    authoring.BoxSize,
                    authoring.CrouchHeight,
                    authoring.BoxBevelRadius,
                    authoring.CrouchEnabled
                ),
                _ => MotorShapeMeta.CreateCapsule(
                    authoring.Radius,
                    authoring.StandingHeight,
                    authoring.CrouchHeight,
                    authoring.CrouchEnabled
                ),
            };

            var settings = MotorSettingsBlob.CreateDefault();
            settings.Radius = shape.Radius;
            settings.Height = shape.StandingHeight;
            settings.Locomotion.MaxSpeed = math.max(0f, authoring.MaxSpeed);
            settings.Locomotion.Acceleration = math.max(0f, authoring.Acceleration);
            settings.Locomotion.GroundFriction = math.max(0f, authoring.GroundFriction);
            settings.Gravity = authoring.Gravity;
            settings.Step.MaxStepHeight = math.max(0f, authoring.MaxStepHeight);
            settings.SlopeLimitDegrees = math.clamp(authoring.SlopeLimitDegrees, 0f, 90f);
            settings.SlopeLimitCos = MotorMathBurst.SlopeLimitCos(settings.SlopeLimitDegrees);
            settings.Mass = math.max(0.001f, authoring.Mass);
            settings.Crouch.Enabled = (byte)(authoring.CrouchEnabled ? 1 : 0);
            settings.Crouch.Height = shape.CrouchHeight;

            var settingsBlob = MotorSettingsBlob.CreateBlob(in settings, Allocator.Persistent);
            AddBlobAsset(ref settingsBlob, out _);

            var colliderSet = MotorColliderCache.GetOrCreateSet(in shape, CollisionFilter.Default);

            var authoringProps = AuthoringKinematicCharacterProperties.GetDefault();
            authoringProps.EvaluateGrounding = true;
            authoringProps.SnapToGround = settings.Grounding.SnapDistance > 0.01f;
            authoringProps.GroundSnappingDistance = settings.Grounding.SnapDistance;
            authoringProps.MaxGroundedSlopeAngle = settings.SlopeLimitDegrees;
            authoringProps.DetectMovementCollisions = true;
            authoringProps.DecollideFromOverlaps = true;
            authoringProps.MaxContinuousCollisionsIterations = (byte)(authoring.LightweightCrowdMode ? 3 : 5);
            authoringProps.MaxOverlapDecollisionIterations = (byte)(authoring.LightweightCrowdMode ? 2 : 4);
            authoringProps.SimulateDynamicBody = !authoring.LightweightCrowdMode && authoring.SimulateDynamicBody;
            authoringProps.Mass = settings.Mass;

            AddComponent(entity, new KinematicCharacterProperties(authoringProps));
            AddComponent(entity, KinematicCharacterBody.GetDefault());
            AddComponent(entity, new StoredKinematicCharacterData());
            AddBuffer<KinematicCharacterHit>(entity);
            AddBuffer<KinematicCharacterDeferredImpulse>(entity);
            AddBuffer<StatefulKinematicCharacterHit>(entity);
            AddBuffer<KinematicVelocityProjectionHit>(entity);
            AddComponent(entity, new PhysicsVelocity());
            AddComponent(entity, PhysicsMass.CreateKinematic(MassProperties.UnitSphere));
            AddComponent(entity, new PhysicsGravityFactor { Value = 0f });
            AddComponent(entity, new PhysicsCustomTags { Value = 0 });

            AddComponent(entity, new PhysicsCollider { Value = colliderSet.StandingCollider });
            AddComponent(entity, new MotorConfig { Settings = settingsBlob });
            AddComponent(entity, shape);
            AddComponent(entity, colliderSet);
            AddComponent(entity, new MotorInput());
            AddComponent(
                entity,
                MotorGameplayState.CreateDefault(authoring.transform.eulerAngles.y, shape.StandingHeight)
            );

            if (!authoring.LightweightCrowdMode)
            {
                var jumpState = default(MotorJumpState);
                jumpState.Reset(settings.Jump.MaxJumps);
                AddComponent(entity, jumpState);
                AddComponent(entity, new MotorCrouchState());
                AddComponent(entity, new MotorRootMotion());
                AddComponent(entity, new MotorPendingMotion());
                SetComponentEnabled<MotorPendingMotion>(entity, false);
                AddComponent(entity, new MotorExternalForce());
                SetComponentEnabled<MotorExternalForce>(entity, false);
                AddComponent(entity, new MotorEventFlags());
                SetComponentEnabled<MotorEventFlags>(entity, false);
                AddBuffer<MotorIgnoredEntity>(entity);
            }
        }
    }
}
