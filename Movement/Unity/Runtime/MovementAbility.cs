using System;
using UnityEngine;

namespace UnityKits.Movement
{
    public readonly struct AbilityContext
    {
        public AbilityContext(
            float deltaTime,
            Vector3 position,
            Vector3 velocity,
            Vector3 kinematicVelocity,
            Vector3 dynamicVelocity,
            Vector3 desiredDirection,
            bool isGrounded,
            GroundInfo ground,
            bool hasVelocityOverride,
            MovementAbility velocityOwner
        )
        {
            DeltaTime = deltaTime;
            Position = position;
            Velocity = velocity;
            KinematicVelocity = kinematicVelocity;
            DynamicVelocity = dynamicVelocity;
            DesiredDirection = desiredDirection;
            IsGrounded = isGrounded;
            Ground = ground;
            HasVelocityOverride = hasVelocityOverride;
            VelocityOwner = velocityOwner;
        }

        public float DeltaTime { get; }

        public Vector3 Position { get; }

        public Vector3 Velocity { get; }

        public Vector3 KinematicVelocity { get; }

        public Vector3 DynamicVelocity { get; }

        public Vector3 DesiredDirection { get; }

        public bool IsGrounded { get; }

        public GroundInfo Ground { get; }

        public bool HasVelocityOverride { get; }

        public MovementAbility VelocityOwner { get; }
    }

    [Serializable]
    public abstract class MovementAbility
    {
        [SerializeField]
        private bool _isEnabled = true;

        protected MovementAbility() { }

        public CharacterMotor Motor { get; internal set; }

        // 無効の間は所有権の決定とフックから外れる。登録自体は残り、OnAttached と OnDetached は呼ばれない
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled == value)
                {
                    return;
                }

                _isEnabled = value;
                if (Motor == null)
                {
                    return;
                }

                if (value)
                {
                    OnEnabled();
                }
                else
                {
                    OnDisabled();
                }
            }
        }

        public virtual int? VelocityPriority => null;

        public virtual Vector3 ComputeVelocity(in AbilityContext context)
        {
            return context.Velocity;
        }

        public virtual void OnAttached() { }

        public virtual void OnDetached() { }

        protected virtual void OnEnabled() { }

        protected virtual void OnDisabled() { }

        public virtual void OnBeforeStep(in AbilityContext context) { }

        public virtual void OnAfterStep(in AbilityContext context) { }

        public virtual void OnGroundedChanged(bool isGrounded) { }

        public virtual void OnTeleported() { }
    }
}
