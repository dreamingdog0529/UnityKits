using Unity.CharacterController;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;
using UnityKits.Movement.Inspector;

namespace UnityKits.Movement.Core
{
    public sealed class MotorAuthoring : MonoBehaviour
    {
        [InspectorGroup("形状")]
        [InspectorReadOnly(PlayModeOnly = true)]
        public MotorShapeType ShapeType = MotorShapeType.Capsule;

        [InspectorGroup("形状")]
        [ShowIf(nameof(ShapeType), MotorShapeType.Capsule, MotorShapeType.Sphere)]
        public float Radius = 0.5f;

        [InspectorGroup("形状")]
        [ShowIf(nameof(ShapeType), MotorShapeType.Capsule)]
        public float StandingHeight = 2.0f;

        [InspectorGroup("形状")]
        [ShowIf(nameof(ShapeType), MotorShapeType.Box)]
        public Vector3 BoxSize = new Vector3(1.0f, 2.0f, 1.0f);

        [InspectorGroup("形状")]
        [ShowIf(nameof(ShapeType), MotorShapeType.Box)]
        public float BoxBevelRadius = 0.01f;

        [InspectorGroup("形状")]
        [HideIf(nameof(ShapeType), MotorShapeType.Sphere)]
        public bool CrouchEnabled = true;

        [InspectorGroup("形状")]
        [ShowIf(nameof(ShowCrouchHeight))]
        public float CrouchHeight = 1.25f;

        [InspectorGroup("移動")]
        public float MaxSpeed = 5f;

        [InspectorGroup("移動")]
        public float Acceleration = 20f;

        [InspectorGroup("移動")]
        public float GroundFriction = 8f;

        [InspectorGroup("物理")]
        public float Gravity = -9.81f;

        [InspectorGroup("物理")]
        public float MaxStepHeight = 0.45f;

        [InspectorGroup("物理")]
        public float SlopeLimitDegrees = 50f;

        [InspectorGroup("物理")]
        public float Mass = 1f;

        [InspectorGroup("ECS・群衆")]
        [InspectorReadOnly(PlayModeOnly = true)]
        public bool LightweightCrowdMode;

        [InspectorGroup("ECS・群衆")]
        [HideIf(nameof(LightweightCrowdMode))]
        public bool SimulateDynamicBody = true;

        private bool ShowCrouchHeight => ShapeType != MotorShapeType.Sphere && CrouchEnabled;

        [InspectorGroup("操作", Foldable = false)]
        [InspectorButton("既定値に戻す", Mode = InspectorButtonMode.EditModeOnly)]
        private void ResetToDefaults()
        {
            ShapeType = MotorShapeType.Capsule;
            Radius = 0.5f;
            StandingHeight = 2.0f;
            CrouchHeight = 1.25f;
            BoxSize = new Vector3(1.0f, 2.0f, 1.0f);
            BoxBevelRadius = 0.01f;
            CrouchEnabled = true;
            MaxSpeed = 5f;
            Acceleration = 20f;
            GroundFriction = 8f;
            Gravity = -9.81f;
            MaxStepHeight = 0.45f;
            SlopeLimitDegrees = 50f;
            Mass = 1f;
            SimulateDynamicBody = true;
            LightweightCrowdMode = false;
        }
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
