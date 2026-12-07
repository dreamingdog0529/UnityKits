using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Movement.Core
{
    public struct LocomotionBlob
    {
        public float MaxSpeed;
        public float Acceleration;
        public float GroundFriction;
        public float BrakingDeceleration;
        public float AirControl;
        public float AirFriction;
    }

    public struct JumpBlob
    {
        public float Impulse;
        public int MaxJumps;
        public float ReleaseVelocityScale;
        public float CoyoteTime;
        public float BufferTime;
    }

    public struct CrouchBlob
    {
        public byte Enabled;
        public float Height;
        public float MaxSpeed;
    }

    public struct GroundingBlob
    {
        public float SnapDistance;
        public float PerchOffset;
        public float PerchAdditionalHeight;
        public float MaxDownwardSlopeChangeDegrees;
        public byte CancelGroundingWhenMovingOffLedge;
        public byte UseFlatBaseForGroundCheck;
    }

    public struct StepBlob
    {
        public float MaxStepHeight;
        public float ExtraStepCheckDistance;
        public float StepGroundingRadiusScale;
    }

    public struct PlatformBlob
    {
        public byte FollowMovement;
        public byte FollowRotation;
        public byte InheritVelocityOnLeave;
    }

    public struct MotorSettingsBlob
    {
        public LocomotionBlob Locomotion;
        public JumpBlob Jump;
        public CrouchBlob Crouch;
        public GroundingBlob Grounding;
        public StepBlob Step;
        public PlatformBlob Platform;

        public float Radius;
        public float Height;
        public float Gravity;
        public float MaxFallSpeed;
        public float RotationRateDegrees;
        public float SlopeLimitDegrees;
        public float SlopeLimitCos;
        public float Mass;
        public uint CollisionLayers;

        public static MotorSettingsBlob CreateDefault()
        {
            return new MotorSettingsBlob
            {
                Locomotion = new LocomotionBlob
                {
                    MaxSpeed = 5f,
                    Acceleration = 20f,
                    GroundFriction = 8f,
                    BrakingDeceleration = 0f,
                    AirControl = 0.3f,
                    AirFriction = 0f,
                },
                Jump = new JumpBlob
                {
                    Impulse = 6.5f,
                    MaxJumps = 2,
                    ReleaseVelocityScale = 0.5f,
                    CoyoteTime = 0f,
                    BufferTime = 0f,
                },
                Crouch = new CrouchBlob
                {
                    Enabled = 1,
                    Height = 1.25f,
                    MaxSpeed = 3f,
                },
                Grounding = new GroundingBlob
                {
                    SnapDistance = 0.45f,
                    PerchOffset = 0.5f,
                    PerchAdditionalHeight = 0.4f,
                    MaxDownwardSlopeChangeDegrees = 50f,
                    CancelGroundingWhenMovingOffLedge = 1,
                    UseFlatBaseForGroundCheck = 0,
                },
                Step = new StepBlob
                {
                    MaxStepHeight = 0.45f,
                    ExtraStepCheckDistance = 0.15f,
                    StepGroundingRadiusScale = 0.75f,
                },
                Platform = new PlatformBlob
                {
                    FollowMovement = 1,
                    FollowRotation = 1,
                    InheritVelocityOnLeave = 1,
                },
                Radius = 0.5f,
                Height = 2.0f,
                Gravity = -9.81f,
                MaxFallSpeed = 40f,
                RotationRateDegrees = 540f,
                SlopeLimitDegrees = 50f,
                SlopeLimitCos = math.cos(math.radians(50f)),
                Mass = 1f,
                CollisionLayers = 1u,
            };
        }

        public static BlobAssetReference<MotorSettingsBlob> CreateBlob(
            in MotorSettingsBlob data,
            Allocator allocator = Allocator.Persistent
        )
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<MotorSettingsBlob>();
            root = data;
            return builder.CreateBlobAssetReference<MotorSettingsBlob>(allocator);
        }
    }

    public struct MotorConfig : IComponentData
    {
        public BlobAssetReference<MotorSettingsBlob> Settings;
    }
}
