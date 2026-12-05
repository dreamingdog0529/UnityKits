using System;
using R3;

namespace UnityKits.Movement.R3
{
    public static class CharacterMotorR3Extensions
    {
        public static Observable<bool> ObserveIsGrounded(this CharacterMotor motor, bool replayCurrent = true)
        {
            if (motor == null)
            {
                throw new ArgumentNullException(nameof(motor));
            }

            return new MotorIsGroundedObservable(motor, replayCurrent);
        }

        public static Observable<bool> ObserveIsCrouching(this CharacterMotor motor, bool replayCurrent = true)
        {
            if (motor == null)
            {
                throw new ArgumentNullException(nameof(motor));
            }

            return new MotorIsCrouchingObservable(motor, replayCurrent);
        }

        public static Observable<int> ObserveRemainingJumps(this CharacterMotor motor, bool replayCurrent = true)
        {
            if (motor == null)
            {
                throw new ArgumentNullException(nameof(motor));
            }

            return new MotorRemainingJumpsObservable(motor, replayCurrent);
        }

        public static Observable<LandingInfo> ObserveLanded(this CharacterMotor motor)
        {
            if (motor == null)
            {
                throw new ArgumentNullException(nameof(motor));
            }

            return new MotorLandedObservable(motor);
        }

        public static Observable<MotorContact> ObserveContacts(this CharacterMotor motor)
        {
            if (motor == null)
            {
                throw new ArgumentNullException(nameof(motor));
            }

            return new MotorContactsObservable(motor);
        }
    }
}
