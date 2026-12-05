using UnityEngine;

namespace UnityKits.Movement
{
    // 台の姿勢はサーフェスの位置と回転だけから取る。床ローカル空間のアンカー点差分で変位・ヨー・点速度を算出する
    internal sealed class PlatformTracker
    {
        private MovementSurface _surface;
        private Vector3 _position;
        private Quaternion _rotation;

        public bool HasPlatform => _surface != null;

        public Vector3 PointVelocity { get; private set; }

        public bool Track(MovementSurface surface)
        {
            if (surface == null || !surface.TryGetPlatformPose(out var position, out var rotation))
            {
                return false;
            }

            _surface = surface;
            _position = position;
            _rotation = rotation;
            return true;
        }

        public void Clear()
        {
            _surface = null;
            PointVelocity = Vector3.zero;
        }

        public Vector3 Carry(Vector3 characterPosition, float dt, PlatformSettings settings, out float yawDeltaDegrees)
        {
            yawDeltaDegrees = 0f;
            if (_surface == null || !_surface.TryGetPlatformPose(out var newPosition, out var newRotation))
            {
                Clear();
                return characterPosition;
            }

            var carried = ComputeCarry(characterPosition, _position, _rotation, newPosition, newRotation, dt, settings, out yawDeltaDegrees, out var pointVelocity);
            PointVelocity = pointVelocity;

            _position = newPosition;
            _rotation = newRotation;
            return carried;
        }

        internal static Vector3 ComputeCarry(Vector3 characterPosition, Vector3 previousPlatformPosition, Quaternion previousPlatformRotation, Vector3 currentPlatformPosition, Quaternion currentPlatformRotation, float dt, PlatformSettings settings, out float yawDeltaDegrees, out Vector3 pointVelocity)
        {
            var localAnchor = Quaternion.Inverse(previousPlatformRotation) * (characterPosition - previousPlatformPosition);
            var targetPosition = currentPlatformPosition + currentPlatformRotation * localAnchor;

            var rotationDelta = currentPlatformRotation * Quaternion.Inverse(previousPlatformRotation);
            var linearDelta = currentPlatformPosition - previousPlatformPosition;
            rotationDelta.ToAngleAxis(out var angleDegrees, out var axis);
            var angularVelocity = dt > 0f ? axis * (angleDegrees * Mathf.Deg2Rad / dt) : Vector3.zero;
            pointVelocity = dt > 0f ? linearDelta / dt + Vector3.Cross(angularVelocity, targetPosition - currentPlatformPosition) : Vector3.zero;

            var followMovement = settings == null || settings.FollowMovement;
            var followRotation = settings == null || settings.FollowRotation;

            if (followRotation)
            {
                var forward = rotationDelta * Vector3.forward;
                yawDeltaDegrees = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            }
            else
            {
                yawDeltaDegrees = 0f;
            }

            return followMovement ? targetPosition : characterPosition;
        }
    }
}
