using System;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Movement.Core
{
    public enum MotorShapeType : byte
    {
        Capsule = 0,
        Sphere = 1,
        Box = 2,
    }

    public struct MotorShapeMeta : IComponentData, IEquatable<MotorShapeMeta>
    {
        public MotorShapeType Type;
        public float3 HalfExtents;
        public float Radius;
        public float StandingHeight;
        public float CrouchHeight;
        public float BevelRadius;
        public float3 CenterOffset;
        public byte SupportsCrouch;

        public bool CanCrouch => SupportsCrouch != 0 && Type != MotorShapeType.Sphere && CrouchHeight < StandingHeight;

        public float CharacterWidth =>
            Type == MotorShapeType.Box ? math.max(HalfExtents.x, HalfExtents.z) * 2f : Radius * 2f;

        public float StandingFeetOffsetY => Type == MotorShapeType.Sphere ? Radius : StandingHeight * 0.5f;

        public float CrouchingFeetOffsetY => CanCrouch ? CrouchHeight * 0.5f : StandingFeetOffsetY;

        public static MotorShapeMeta CreateCapsule(
            float radius,
            float standingHeight,
            float crouchHeight,
            bool crouchEnabled = true
        )
        {
            var clampedRadius = math.max(0.01f, radius);
            var clampedStanding = math.max(clampedRadius * 2f, standingHeight);
            var clampedCrouch = math.clamp(crouchHeight, clampedRadius * 2f, clampedStanding);
            return new MotorShapeMeta
            {
                Type = MotorShapeType.Capsule,
                HalfExtents = new float3(clampedRadius, clampedStanding * 0.5f, clampedRadius),
                Radius = clampedRadius,
                StandingHeight = clampedStanding,
                CrouchHeight = clampedCrouch,
                BevelRadius = 0f,
                CenterOffset = float3.zero,
                SupportsCrouch = (byte)(crouchEnabled && clampedCrouch < clampedStanding ? 1 : 0),
            };
        }

        public static MotorShapeMeta CreateSphere(float radius)
        {
            var clampedRadius = math.max(0.01f, radius);
            return new MotorShapeMeta
            {
                Type = MotorShapeType.Sphere,
                HalfExtents = new float3(clampedRadius, clampedRadius, clampedRadius),
                Radius = clampedRadius,
                StandingHeight = clampedRadius * 2f,
                CrouchHeight = clampedRadius * 2f,
                BevelRadius = 0f,
                CenterOffset = float3.zero,
                SupportsCrouch = 0,
            };
        }

        public static MotorShapeMeta CreateBox(
            float3 size,
            float crouchHeight,
            float bevelRadius = 0.01f,
            bool crouchEnabled = true
        )
        {
            var clampedSize = math.max(new float3(0.02f), size);
            var standingHeight = clampedSize.y;
            var clampedCrouch = math.clamp(crouchHeight, 0.02f, standingHeight);
            var maxBevel = math.min(math.min(clampedSize.x, clampedSize.y), clampedSize.z) * 0.25f;
            var clampedBevel = math.clamp(bevelRadius, 0f, maxBevel);
            return new MotorShapeMeta
            {
                Type = MotorShapeType.Box,
                HalfExtents = clampedSize * 0.5f,
                Radius = math.max(clampedSize.x, clampedSize.z) * 0.5f,
                StandingHeight = standingHeight,
                CrouchHeight = clampedCrouch,
                BevelRadius = clampedBevel,
                CenterOffset = float3.zero,
                SupportsCrouch = (byte)(crouchEnabled && clampedCrouch < standingHeight ? 1 : 0),
            };
        }

        public bool Equals(MotorShapeMeta other)
        {
            return Type == other.Type
                && HalfExtents.Equals(other.HalfExtents)
                && Radius.Equals(other.Radius)
                && StandingHeight.Equals(other.StandingHeight)
                && CrouchHeight.Equals(other.CrouchHeight)
                && BevelRadius.Equals(other.BevelRadius)
                && CenterOffset.Equals(other.CenterOffset)
                && SupportsCrouch == other.SupportsCrouch;
        }

        public override bool Equals(object obj)
        {
            return obj is MotorShapeMeta other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Type;
                hash = (hash * 397) ^ HalfExtents.GetHashCode();
                hash = (hash * 397) ^ Radius.GetHashCode();
                hash = (hash * 397) ^ StandingHeight.GetHashCode();
                hash = (hash * 397) ^ CrouchHeight.GetHashCode();
                hash = (hash * 397) ^ BevelRadius.GetHashCode();
                hash = (hash * 397) ^ CenterOffset.GetHashCode();
                hash = (hash * 397) ^ SupportsCrouch;
                return hash;
            }
        }
    }
}
