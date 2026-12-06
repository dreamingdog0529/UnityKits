using UnityKits.Movement.Core;

namespace UnityKits.Movement
{
    internal sealed class MotorGrounding
    {
        public bool ConstraintEnabled { get; set; } = true;

        public void Reset() { }

        public bool Decide(bool probeGrounded, bool wasGrounded, bool jumpAscending, float velocityY)
        {
            return MotorMathBurst.DecideGrounding(probeGrounded, wasGrounded, jumpAscending, velocityY);
        }
    }
}
