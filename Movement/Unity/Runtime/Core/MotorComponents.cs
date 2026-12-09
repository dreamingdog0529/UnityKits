using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace UnityKits.Movement
{
    public struct MotorInput : IComponentData
    {
        public const byte FlagJumpPressed = 1 << 0;
        public const byte FlagJumpReleased = 1 << 1;
        public const byte FlagCrouchDesired = 1 << 2;
        public const byte FlagUseRawWorld = 1 << 3;

        public float3 DesiredDirection;
        public byte Flags;

        public bool JumpPressed
        {
            get => (Flags & FlagJumpPressed) != 0;
            set => Flags = value ? (byte)(Flags | FlagJumpPressed) : (byte)(Flags & ~FlagJumpPressed);
        }

        public bool JumpReleased
        {
            get => (Flags & FlagJumpReleased) != 0;
            set => Flags = value ? (byte)(Flags | FlagJumpReleased) : (byte)(Flags & ~FlagJumpReleased);
        }

        public bool CrouchDesired
        {
            get => (Flags & FlagCrouchDesired) != 0;
            set => Flags = value ? (byte)(Flags | FlagCrouchDesired) : (byte)(Flags & ~FlagCrouchDesired);
        }

        public bool UseRawWorld
        {
            get => (Flags & FlagUseRawWorld) != 0;
            set => Flags = value ? (byte)(Flags | FlagUseRawWorld) : (byte)(Flags & ~FlagUseRawWorld);
        }
    }

    public struct MotorGameplayState : IComponentData
    {
        public const ushort FlagWasGrounded = 1 << 0;
        public const ushort FlagJumpAscending = 1 << 1;
        public const ushort FlagGroundConstraintEnabled = 1 << 2;
        public const ushort FlagPoseWarpedThisStep = 1 << 3;
        public const ushort FlagIsCrouching = 1 << 4;
        public const ushort FlagVelocityOverrideActive = 1 << 5;
        public const ushort FlagManualStepOnly = 1 << 6;

        public float3 KinematicVelocity;
        public float3 DynamicVelocity;
        public float3 PlatformVelocity;
        public float Yaw;
        public float ImpactVelocityY;
        public float CurrentHeight;
        public ushort StateFlags;

        public float3 Velocity => KinematicVelocity + DynamicVelocity;

        public bool WasGrounded
        {
            get => (StateFlags & FlagWasGrounded) != 0;
            set =>
                StateFlags = value ? (ushort)(StateFlags | FlagWasGrounded) : (ushort)(StateFlags & ~FlagWasGrounded);
        }

        public bool JumpAscending
        {
            get => (StateFlags & FlagJumpAscending) != 0;
            set =>
                StateFlags = value
                    ? (ushort)(StateFlags | FlagJumpAscending)
                    : (ushort)(StateFlags & ~FlagJumpAscending);
        }

        public bool GroundConstraintEnabled
        {
            get => (StateFlags & FlagGroundConstraintEnabled) != 0;
            set =>
                StateFlags = value
                    ? (ushort)(StateFlags | FlagGroundConstraintEnabled)
                    : (ushort)(StateFlags & ~FlagGroundConstraintEnabled);
        }

        public bool PoseWarpedThisStep
        {
            get => (StateFlags & FlagPoseWarpedThisStep) != 0;
            set =>
                StateFlags = value
                    ? (ushort)(StateFlags | FlagPoseWarpedThisStep)
                    : (ushort)(StateFlags & ~FlagPoseWarpedThisStep);
        }

        public bool IsCrouching
        {
            get => (StateFlags & FlagIsCrouching) != 0;
            set =>
                StateFlags = value ? (ushort)(StateFlags | FlagIsCrouching) : (ushort)(StateFlags & ~FlagIsCrouching);
        }

        public bool VelocityOverrideActive
        {
            get => (StateFlags & FlagVelocityOverrideActive) != 0;
            set =>
                StateFlags = value
                    ? (ushort)(StateFlags | FlagVelocityOverrideActive)
                    : (ushort)(StateFlags & ~FlagVelocityOverrideActive);
        }

        public bool ManualStepOnly
        {
            get => (StateFlags & FlagManualStepOnly) != 0;
            set =>
                StateFlags = value
                    ? (ushort)(StateFlags | FlagManualStepOnly)
                    : (ushort)(StateFlags & ~FlagManualStepOnly);
        }

        public static MotorGameplayState CreateDefault(float yaw, float standingHeight)
        {
            return new MotorGameplayState
            {
                KinematicVelocity = float3.zero,
                DynamicVelocity = float3.zero,
                PlatformVelocity = float3.zero,
                Yaw = yaw,
                ImpactVelocityY = 0f,
                CurrentHeight = standingHeight,
                StateFlags = FlagGroundConstraintEnabled,
            };
        }
    }

    public struct MotorColliderSet : IComponentData
    {
        public BlobAssetReference<Collider> StandingCollider;
        public BlobAssetReference<Collider> CrouchingCollider;
    }

    public struct MotorCrouchState : IComponentData
    {
        public byte Desired;
        public byte IsCrouching;
    }

    public struct MotorRootMotion : IComponentData
    {
        public float3 DeltaPosition;
        public float DeltaYaw;
        public byte HasYaw;
    }

    public struct MotorPendingMotion : IComponentData, IEnableableComponent
    {
        public const byte FlagHasPosition = 1 << 0;
        public const byte FlagIsTeleport = 1 << 1;
        public const byte FlagHasYaw = 1 << 2;
        public const byte FlagHasVelocityOverride = 1 << 3;

        public float3 QueuedPosition;
        public float QueuedYaw;
        public float3 VelocityOverride;
        public byte Flags;

        public bool HasPosition => (Flags & FlagHasPosition) != 0;
        public bool IsTeleport => (Flags & FlagIsTeleport) != 0;
        public bool HasYaw => (Flags & FlagHasYaw) != 0;
        public bool HasVelocityOverride => (Flags & FlagHasVelocityOverride) != 0;
    }

    public struct MotorExternalForce : IComponentData, IEnableableComponent
    {
        public float3 ForceAccumulator;
        public float3 AccelerationAccumulator;
        public float3 ImpulseAccumulator;
        public float3 VelocityChangeAccumulator;

        public float3 ConsumeDelta(float deltaTime, float mass)
        {
            var invMass = mass > 0f ? 1f / mass : 0f;
            var delta =
                (ForceAccumulator * invMass + AccelerationAccumulator) * deltaTime
                + ImpulseAccumulator * invMass
                + VelocityChangeAccumulator;
            ForceAccumulator = float3.zero;
            AccelerationAccumulator = float3.zero;
            ImpulseAccumulator = float3.zero;
            VelocityChangeAccumulator = float3.zero;
            return delta;
        }
    }

    public struct MotorEventFlags : IComponentData, IEnableableComponent
    {
        public const byte MaskGroundedChanged = 1 << 0;
        public const byte MaskCrouchChanged = 1 << 1;
        public const byte MaskJumpsChanged = 1 << 2;
        public const byte MaskLanded = 1 << 3;
        public const byte MaskContactChanged = 1 << 4;

        public byte ChangedMask;
        public float LandingImpactSpeed;
        public float3 LandingPoint;
        public float3 LandingNormal;
        public Entity LandingSurface;
        public float LandingSlopeDegrees;
    }

    [InternalBufferCapacity(4)]
    public struct MotorIgnoredEntity : IBufferElementData
    {
        public Entity Target;
    }

    public struct SlopeLimitOverrideData : IComponentData
    {
        public float SlopeLimitDegrees;
        public float SlopeLimitCos;

        public static SlopeLimitOverrideData FromDegrees(float degrees)
        {
            var sanitized = math.isfinite(degrees) ? degrees : 50f;
            var clamped = math.clamp(sanitized, 0f, 90f);
            return new SlopeLimitOverrideData
            {
                SlopeLimitDegrees = clamped,
                SlopeLimitCos = MotorMathBurst.SlopeLimitCos(clamped),
            };
        }
    }

    public struct MovementGameObjectRef : IComponentData
    {
        public UnityObjectRef<UnityEngine.GameObject> Value;
    }
}
