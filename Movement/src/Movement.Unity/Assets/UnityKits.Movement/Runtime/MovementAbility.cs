using UnityEngine;

namespace UnityKits.Movement
{
    public readonly struct AbilityStep
    {
        public AbilityStep(float deltaTime, Vector3 desiredDirection, Vector3 currentVelocity, bool isGrounded, GroundInfo ground, MotorSettings settings, bool velocityOverrideActive, bool locomotionOwnedVelocity)
        {
            DeltaTime = deltaTime;
            DesiredDirection = desiredDirection;
            CurrentVelocity = currentVelocity;
            IsGrounded = isGrounded;
            Ground = ground;
            Settings = settings;
            VelocityOverrideActive = velocityOverrideActive;
            LocomotionOwnedVelocity = locomotionOwnedVelocity;
        }

        public float DeltaTime { get; }

        public Vector3 DesiredDirection { get; }

        public Vector3 CurrentVelocity { get; }

        public bool IsGrounded { get; }

        public GroundInfo Ground { get; }

        public MotorSettings Settings { get; }

        public bool VelocityOverrideActive { get; }

        public bool LocomotionOwnedVelocity { get; }
    }

    public readonly struct AbilityFrame
    {
        public AbilityFrame(float deltaTime, Vector3 currentVelocity, Vector3 currentPosition, bool isGrounded, GroundInfo ground, MotorSettings settings, bool velocityOverrideActive, bool locomotionOwnedVelocity)
        {
            DeltaTime = deltaTime;
            CurrentVelocity = currentVelocity;
            CurrentPosition = currentPosition;
            IsGrounded = isGrounded;
            Ground = ground;
            Settings = settings;
            VelocityOverrideActive = velocityOverrideActive;
            LocomotionOwnedVelocity = locomotionOwnedVelocity;
        }

        public float DeltaTime { get; }

        public Vector3 CurrentVelocity { get; }

        public Vector3 CurrentPosition { get; }

        public bool IsGrounded { get; }

        public GroundInfo Ground { get; }

        public MotorSettings Settings { get; }

        public bool VelocityOverrideActive { get; }

        public bool LocomotionOwnedVelocity { get; }
    }

    public readonly struct AbilityVelocity
    {
        public AbilityVelocity(Vector3 value, bool fromGroundStick)
        {
            Value = value;
            FromGroundStick = fromGroundStick;
        }

        public Vector3 Value { get; }

        public bool FromGroundStick { get; }
    }

    public abstract class MovementAbility
    {
        private bool _isEnabled = true;

        public CharacterMotor Motor { get; internal set; }

        public virtual int Priority => 0;

        // 無効の間は所有権の決定とフックと操作の振り分けから外れる。登録自体は残り、OnAttach と OnDetach は呼ばれない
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

        public virtual void OnAttach() { }

        public virtual void OnDetach() { }

        protected virtual void OnEnabled() { }

        protected virtual void OnDisabled() { }

        public virtual bool WantsVelocityOwnership => false;

        public virtual AbilityVelocity ComputeVelocity(in AbilityStep step)
        {
            return new AbilityVelocity(step.CurrentVelocity, false);
        }

        public virtual void OnStepStart(in AbilityFrame frame) { }

        public virtual void AccumulateDisplacement(in AbilityFrame frame, ref Vector3 displacement) { }

        public virtual void OnGroundedChanged(bool grounded) { }

        public virtual void OnTeleported() { }

        public virtual void OnImpulseDeparture() { }

        public virtual void OnStepEnd(in AbilityFrame frame) { }
    }
}
