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
        private const float DefaultRadius = 0.5f;
        private const float DefaultStandingHeight = 2.0f;
        private const float DefaultBoxWidth = 1.0f;
        private const float DefaultBoxHeight = 2.0f;
        private const float DefaultBoxDepth = 1.0f;
        private const float DefaultBoxBevelRadius = 0.01f;
        private const float DefaultCrouchHeight = 1.25f;
        private const float DefaultMaxSpeed = 5f;
        private const float DefaultAcceleration = 20f;
        private const float DefaultGroundFriction = 8f;
        private const float DefaultGravity = -9.81f;
        private const float DefaultMaxStepHeight = 0.45f;
        private const float DefaultSlopeLimitDegrees = 50f;
        private const float DefaultMass = 1f;

        public MotorShapeType ShapeType = MotorShapeType.Capsule;
        public float Radius = DefaultRadius;
        public float StandingHeight = DefaultStandingHeight;
        public Vector3 BoxSize = new Vector3(DefaultBoxWidth, DefaultBoxHeight, DefaultBoxDepth);
        public float BoxBevelRadius = DefaultBoxBevelRadius;
        public bool CrouchEnabled = true;
        public float CrouchHeight = DefaultCrouchHeight;
        public float MaxSpeed = DefaultMaxSpeed;
        public float Acceleration = DefaultAcceleration;
        public float GroundFriction = DefaultGroundFriction;
        public float Gravity = DefaultGravity;
        public float MaxStepHeight = DefaultMaxStepHeight;
        public float SlopeLimitDegrees = DefaultSlopeLimitDegrees;
        public float Mass = DefaultMass;
        public bool LightweightCrowdMode;
        public bool SimulateDynamicBody = true;

        internal readonly struct SanitizedValues
        {
            public readonly float Radius;
            public readonly float StandingHeight;
            public readonly float3 BoxSize;
            public readonly float BoxBevelRadius;
            public readonly float CrouchHeight;
            public readonly float MaxSpeed;
            public readonly float Acceleration;
            public readonly float GroundFriction;
            public readonly float Gravity;
            public readonly float MaxStepHeight;
            public readonly float SlopeLimitDegrees;
            public readonly float Mass;

            public SanitizedValues(
                float radius,
                float standingHeight,
                float3 boxSize,
                float boxBevelRadius,
                float crouchHeight,
                float maxSpeed,
                float acceleration,
                float groundFriction,
                float gravity,
                float maxStepHeight,
                float slopeLimitDegrees,
                float mass
            )
            {
                Radius = radius;
                StandingHeight = standingHeight;
                BoxSize = boxSize;
                BoxBevelRadius = boxBevelRadius;
                CrouchHeight = crouchHeight;
                MaxSpeed = maxSpeed;
                Acceleration = acceleration;
                GroundFriction = groundFriction;
                Gravity = gravity;
                MaxStepHeight = maxStepHeight;
                SlopeLimitDegrees = slopeLimitDegrees;
                Mass = mass;
            }
        }

        private void OnValidate()
        {
            var sanitized = ComputeSanitized();
            Radius = sanitized.Radius;
            StandingHeight = sanitized.StandingHeight;
            BoxSize = new Vector3(sanitized.BoxSize.x, sanitized.BoxSize.y, sanitized.BoxSize.z);
            BoxBevelRadius = sanitized.BoxBevelRadius;
            CrouchHeight = sanitized.CrouchHeight;
            MaxSpeed = sanitized.MaxSpeed;
            Acceleration = sanitized.Acceleration;
            GroundFriction = sanitized.GroundFriction;
            Gravity = sanitized.Gravity;
            MaxStepHeight = sanitized.MaxStepHeight;
            SlopeLimitDegrees = sanitized.SlopeLimitDegrees;
            Mass = sanitized.Mass;
        }

        internal SanitizedValues ComputeSanitized()
        {
            var radius = SanitizeMin(Radius, 0.01f, DefaultRadius);
            var minCapsuleHeight = radius * 2f;
            var standingHeight = SanitizeMin(
                StandingHeight,
                minCapsuleHeight,
                math.max(minCapsuleHeight, DefaultStandingHeight)
            );

            var boxSize = new float3(
                SanitizeMin(BoxSize.x, 0.02f, DefaultBoxWidth),
                SanitizeMin(BoxSize.y, 0.02f, DefaultBoxHeight),
                SanitizeMin(BoxSize.z, 0.02f, DefaultBoxDepth)
            );
            var maxBevel = math.min(math.min(boxSize.x, boxSize.y), boxSize.z) * 0.25f;
            var boxBevel = SanitizeRange(BoxBevelRadius, 0f, maxBevel, math.min(DefaultBoxBevelRadius, maxBevel));

            float crouchHeight;
            switch (ShapeType)
            {
                case MotorShapeType.Sphere:
                    crouchHeight = radius * 2f;
                    break;
                case MotorShapeType.Box:
                    crouchHeight = SanitizeRange(
                        CrouchHeight,
                        0.02f,
                        boxSize.y,
                        math.clamp(DefaultCrouchHeight, 0.02f, boxSize.y)
                    );
                    break;
                default:
                    crouchHeight = SanitizeRange(
                        CrouchHeight,
                        minCapsuleHeight,
                        standingHeight,
                        math.clamp(DefaultCrouchHeight, minCapsuleHeight, standingHeight)
                    );
                    break;
            }

            return new SanitizedValues(
                radius,
                standingHeight,
                boxSize,
                boxBevel,
                crouchHeight,
                SanitizeMin(MaxSpeed, 0f, DefaultMaxSpeed),
                SanitizeMin(Acceleration, 0f, DefaultAcceleration),
                SanitizeMin(GroundFriction, 0f, DefaultGroundFriction),
                SanitizeMax(Gravity, 0f, DefaultGravity),
                SanitizeMin(MaxStepHeight, 0f, DefaultMaxStepHeight),
                SanitizeRange(SlopeLimitDegrees, 0f, 90f, DefaultSlopeLimitDegrees),
                SanitizeMin(Mass, 0.001f, DefaultMass)
            );
        }

        private static float SanitizeMin(float value, float min, float fallback)
        {
            if (!math.isfinite(value))
            {
                return math.max(min, fallback);
            }

            return math.max(min, value);
        }

        private static float SanitizeMax(float value, float max, float fallback)
        {
            if (!math.isfinite(value))
            {
                return math.min(max, fallback);
            }

            return math.min(max, value);
        }

        private static float SanitizeRange(float value, float min, float max, float fallback)
        {
            if (!math.isfinite(value))
            {
                return math.clamp(fallback, min, max);
            }

            return math.clamp(value, min, max);
        }
    }

    public sealed class MotorAuthoringBaker : Baker<MotorAuthoring>
    {
        public override void Bake(MotorAuthoring authoring)
        {
            var entity = GetEntity(TransformUsageFlags.Dynamic);
            var sanitized = authoring.ComputeSanitized();

            var shape = authoring.ShapeType switch
            {
                MotorShapeType.Sphere => MotorShapeMeta.CreateSphere(sanitized.Radius),
                MotorShapeType.Box => MotorShapeMeta.CreateBox(
                    sanitized.BoxSize,
                    sanitized.CrouchHeight,
                    sanitized.BoxBevelRadius,
                    authoring.CrouchEnabled
                ),
                _ => MotorShapeMeta.CreateCapsule(
                    sanitized.Radius,
                    sanitized.StandingHeight,
                    sanitized.CrouchHeight,
                    authoring.CrouchEnabled
                ),
            };

            var settings = MotorSettingsBlob.CreateDefault();
            settings.Radius = shape.Radius;
            settings.Height = shape.StandingHeight;
            settings.Locomotion.MaxSpeed = sanitized.MaxSpeed;
            settings.Locomotion.Acceleration = sanitized.Acceleration;
            settings.Locomotion.GroundFriction = sanitized.GroundFriction;
            settings.Gravity = sanitized.Gravity;
            settings.Step.MaxStepHeight = sanitized.MaxStepHeight;
            settings.SlopeLimitDegrees = sanitized.SlopeLimitDegrees;
            settings.SlopeLimitCos = MotorMathBurst.SlopeLimitCos(settings.SlopeLimitDegrees);
            settings.Mass = sanitized.Mass;
            settings.Crouch.Enabled = (byte)(authoring.CrouchEnabled ? 1 : 0);
            settings.Crouch.Height = shape.CrouchHeight;

            var settingsBlob = MotorSettingsBlob.CreateBlob(in settings, Allocator.Persistent);
            AddBlobAsset(ref settingsBlob, out _);

            var standingCollider = MotorColliderCache.CreateColliderBlob(
                shape.Type,
                shape.HalfExtents,
                shape.Radius,
                shape.StandingHeight,
                shape.BevelRadius,
                CollisionFilter.Default
            );
            AddBlobAsset(ref standingCollider, out _);

            var crouchingCollider = standingCollider;
            if (shape.CanCrouch)
            {
                crouchingCollider = MotorColliderCache.CreateColliderBlob(
                    shape.Type,
                    new float3(shape.HalfExtents.x, shape.CrouchHeight * 0.5f, shape.HalfExtents.z),
                    shape.Radius,
                    shape.CrouchHeight,
                    shape.BevelRadius,
                    CollisionFilter.Default
                );
                AddBlobAsset(ref crouchingCollider, out _);
            }

            var colliderSet = new MotorColliderSet
            {
                StandingCollider = standingCollider,
                CrouchingCollider = crouchingCollider,
            };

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
