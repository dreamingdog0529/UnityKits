using System;
using UnityEngine;

namespace UnityKits.Movement
{
    // 通常移動（歩行・走行）の調整値。
    [Serializable]
    public sealed class LocomotionSettings
    {
        public float MaxSpeed = 5f;
        public float Acceleration = 20f;
        public float GroundFriction = 8f;
        public float BrakingDeceleration = 0f;
        public float AirControl = 0.3f;
        public float AirFriction = 0f;
    }

    // ジャンプの調整値。
    [Serializable]
    public sealed class JumpSettings
    {
        public float JumpImpulse = 6.5f;
        public int MaxJumps = 2;
        public float JumpReleaseVelocityScale = 0.5f;
        public float CoyoteTime = 0f;
        public float JumpBufferTime = 0f;
    }

    // しゃがみの調整値。
    [Serializable]
    public sealed class CrouchSettings
    {
        public float CrouchHeight = 1.25f;
        public float CrouchSpeed = 3f;
    }

    // キャラクター移動の調整値。M4U のデバッグシーンで詰めた値が初期値。
    // 振る舞いごとの値は Locomotion / Jump / Crouch に分かれている。
    [Serializable]
    public sealed class MotorSettings
    {
        public float Radius = 0.5f;
        public float Height = 2.0f;
        public LocomotionSettings Locomotion = new LocomotionSettings();
        public JumpSettings Jump = new JumpSettings();
        public CrouchSettings Crouch = new CrouchSettings();
        public float Gravity = -9.81f;
        public float MaxFallSpeed = 40f;
        public float RotationRateDegrees = 540f;
        public float SlopeLimitDegrees = 50f;
        public float StepOffset = 0.45f;
        public float PerchOffset = 0.5f;
        public float PerchAdditionalHeight = 0.4f;
        public float Mass = 1f;
        public LayerMask CollisionLayers = new LayerMask { value = 1 };
    }
}
