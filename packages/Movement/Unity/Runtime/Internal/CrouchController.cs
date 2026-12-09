namespace UnityKits.Movement
{
    internal sealed class CrouchController
    {
        private bool _desiredCrouch;
        private bool _isCrouching;

        public bool IsCrouching => _isCrouching;

        public void SetDesired(bool crouch)
        {
            _desiredCrouch = crouch;
        }

        public bool ShouldCheckHeadroom(CrouchSettings settings)
        {
            return _isCrouching && (!settings.Enabled || !_desiredCrouch);
        }

        public bool TryEnterCrouch(CrouchSettings settings)
        {
            if (_isCrouching || !settings.Enabled || !_desiredCrouch)
            {
                return false;
            }

            _isCrouching = true;
            return true;
        }

        public bool TryExitCrouch(bool hasStandingHeadroom)
        {
            if (!_isCrouching || !hasStandingHeadroom)
            {
                return false;
            }

            _isCrouching = false;
            return true;
        }
    }
}
