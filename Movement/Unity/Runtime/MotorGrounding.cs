namespace UnityKits.Movement
{
    internal sealed class MotorGrounding
    {
        private const float GraceMaxFallSpeed = 2.5f;
        private const int GraceMaxSteps = 2;

        private int _graceSteps;

        public bool ConstraintEnabled { get; set; } = true;

        public void Reset()
        {
            _graceSteps = 0;
        }

        public bool Decide(bool probeGrounded, bool wasGrounded, bool jumpAscending, float velocityY)
        {
            if (probeGrounded)
            {
                _graceSteps = 0;
                return true;
            }

            if (wasGrounded && !jumpAscending && velocityY >= -GraceMaxFallSpeed && _graceSteps < GraceMaxSteps)
            {
                _graceSteps++;
                return true;
            }

            return false;
        }
    }
}
