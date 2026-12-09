using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Movement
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

        public void Validate()
        {
            var defaults = CreateDefault();

            Radius = SanitizeMin(Radius, 0.01f, defaults.Radius);
            var minHeight = Radius * 2f;
            Height = SanitizeMin(Height, minHeight, math.max(minHeight, defaults.Height));
            Gravity = SanitizeMax(Gravity, 0f, defaults.Gravity);
            MaxFallSpeed = SanitizeMin(MaxFallSpeed, 0f, defaults.MaxFallSpeed);
            RotationRateDegrees = SanitizeMin(RotationRateDegrees, 0f, defaults.RotationRateDegrees);
            SlopeLimitDegrees = SanitizeRange(SlopeLimitDegrees, 0f, 90f, defaults.SlopeLimitDegrees);
            SlopeLimitCos = MotorMathBurst.SlopeLimitCos(SlopeLimitDegrees);
            Mass = SanitizeMin(Mass, 0.001f, defaults.Mass);

            Locomotion.MaxSpeed = SanitizeMin(Locomotion.MaxSpeed, 0f, defaults.Locomotion.MaxSpeed);
            Locomotion.Acceleration = SanitizeMin(Locomotion.Acceleration, 0f, defaults.Locomotion.Acceleration);
            Locomotion.GroundFriction = SanitizeMin(Locomotion.GroundFriction, 0f, defaults.Locomotion.GroundFriction);
            Locomotion.BrakingDeceleration = SanitizeMin(
                Locomotion.BrakingDeceleration,
                0f,
                defaults.Locomotion.BrakingDeceleration
            );
            Locomotion.AirControl = SanitizeRange(Locomotion.AirControl, 0f, 1f, defaults.Locomotion.AirControl);
            Locomotion.AirFriction = SanitizeMin(Locomotion.AirFriction, 0f, defaults.Locomotion.AirFriction);

            Jump.Impulse = SanitizeMin(Jump.Impulse, 0f, defaults.Jump.Impulse);
            Jump.MaxJumps = math.max(0, Jump.MaxJumps);
            Jump.ReleaseVelocityScale = SanitizeRange(
                Jump.ReleaseVelocityScale,
                0f,
                1f,
                defaults.Jump.ReleaseVelocityScale
            );
            Jump.CoyoteTime = SanitizeMin(Jump.CoyoteTime, 0f, defaults.Jump.CoyoteTime);
            Jump.BufferTime = SanitizeMin(Jump.BufferTime, 0f, defaults.Jump.BufferTime);

            Crouch.Enabled = (byte)(Crouch.Enabled != 0 ? 1 : 0);
            var minCrouchHeight = math.max(0.02f, minHeight);
            var maxCrouchHeight = math.max(minCrouchHeight, Height);
            Crouch.Height = SanitizeRange(
                Crouch.Height,
                minCrouchHeight,
                maxCrouchHeight,
                math.clamp(defaults.Crouch.Height, minCrouchHeight, maxCrouchHeight)
            );
            Crouch.MaxSpeed = SanitizeMin(Crouch.MaxSpeed, 0f, defaults.Crouch.MaxSpeed);

            Grounding.SnapDistance = SanitizeMin(Grounding.SnapDistance, 0f, defaults.Grounding.SnapDistance);
            Grounding.PerchOffset = SanitizeRange(
                Grounding.PerchOffset,
                0f,
                Radius,
                math.min(defaults.Grounding.PerchOffset, Radius)
            );
            Grounding.PerchAdditionalHeight = SanitizeMin(
                Grounding.PerchAdditionalHeight,
                0f,
                defaults.Grounding.PerchAdditionalHeight
            );
            Grounding.MaxDownwardSlopeChangeDegrees = SanitizeRange(
                Grounding.MaxDownwardSlopeChangeDegrees,
                0f,
                90f,
                defaults.Grounding.MaxDownwardSlopeChangeDegrees
            );
            Grounding.CancelGroundingWhenMovingOffLedge = (byte)(
                Grounding.CancelGroundingWhenMovingOffLedge != 0 ? 1 : 0
            );
            Grounding.UseFlatBaseForGroundCheck = (byte)(Grounding.UseFlatBaseForGroundCheck != 0 ? 1 : 0);

            Step.MaxStepHeight = SanitizeMin(Step.MaxStepHeight, 0f, defaults.Step.MaxStepHeight);
            Step.ExtraStepCheckDistance = SanitizeMin(
                Step.ExtraStepCheckDistance,
                0f,
                defaults.Step.ExtraStepCheckDistance
            );
            Step.StepGroundingRadiusScale = SanitizeRange(
                Step.StepGroundingRadiusScale,
                0.1f,
                1f,
                defaults.Step.StepGroundingRadiusScale
            );

            Platform.FollowMovement = (byte)(Platform.FollowMovement != 0 ? 1 : 0);
            Platform.FollowRotation = (byte)(Platform.FollowRotation != 0 ? 1 : 0);
            Platform.InheritVelocityOnLeave = (byte)(Platform.InheritVelocityOnLeave != 0 ? 1 : 0);
        }

        public static BlobAssetReference<MotorSettingsBlob> CreateBlob(
            in MotorSettingsBlob data,
            Allocator allocator = Allocator.Persistent
        )
        {
            var validated = data;
            validated.Validate();
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<MotorSettingsBlob>();
            root = validated;
            return builder.CreateBlobAssetReference<MotorSettingsBlob>(allocator);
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

    public struct MotorConfig : IComponentData
    {
        public BlobAssetReference<MotorSettingsBlob> Settings;
    }
}
