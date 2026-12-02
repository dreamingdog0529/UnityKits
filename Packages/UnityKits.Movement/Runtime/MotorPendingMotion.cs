using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class MotorPendingMotion
    {
        private Vector3 _velocityOverride;
        private bool _hasVelocityOverride;
        private bool _overrideSetsLeftByJump;
        private Vector3 _queuedPosition;
        private bool _hasQueuedPosition;
        private bool _queuedPositionIsTeleport;
        private float _queuedYaw;
        private bool _hasQueuedYaw;

        public void SetVelocityOverride(Vector3 velocity, bool setsLeftByJump)
        {
            _velocityOverride = velocity;
            _hasVelocityOverride = true;
            _overrideSetsLeftByJump = setsLeftByJump;
        }

        public void ClearVelocityOverride()
        {
            _hasVelocityOverride = false;
        }

        public bool TryConsumeVelocityOverride(out Vector3 velocity, out bool setsLeftByJump)
        {
            velocity = _velocityOverride;
            setsLeftByJump = _overrideSetsLeftByJump;
            if (!_hasVelocityOverride)
            {
                return false;
            }

            _hasVelocityOverride = false;
            return true;
        }

        public void QueuePosition(Vector3 position, bool isTeleport)
        {
            _queuedPosition = position;
            _hasQueuedPosition = true;
            _queuedPositionIsTeleport = isTeleport;
        }

        public bool TryConsumePosition(out Vector3 position, out bool isTeleport)
        {
            position = _queuedPosition;
            isTeleport = _queuedPositionIsTeleport;
            if (!_hasQueuedPosition)
            {
                return false;
            }

            _hasQueuedPosition = false;
            _queuedPositionIsTeleport = false;
            return true;
        }

        public void QueueYaw(float yaw)
        {
            _queuedYaw = yaw;
            _hasQueuedYaw = true;
        }

        public bool TryConsumeYaw(out float yaw)
        {
            yaw = _queuedYaw;
            if (!_hasQueuedYaw)
            {
                return false;
            }

            _hasQueuedYaw = false;
            return true;
        }
    }
}
