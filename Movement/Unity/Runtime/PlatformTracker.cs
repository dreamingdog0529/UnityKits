using UnityEngine;
using UnityKits.Movement.Physics;

namespace UnityKits.Movement
{
    // 台の姿勢はサーフェスの位置と回転だけから取る。スクリプトで動かすキネマティックな剛体は linearVelocity が 0 のままであるため、そちらからは台の動きが分からない
    internal sealed class PlatformTracker
    {
        private IMovementSurface _surface;
        private Vector3 _position;
        private Quaternion _rotation;

        public bool HasPlatform => _surface != null;

        public Vector3 PointVelocity { get; private set; }

        public bool Track(IMovementSurface surface)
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

        public Vector3 Carry(Vector3 characterPosition, float dt, out float yawDeltaDegrees)
        {
            yawDeltaDegrees = 0f;
            if (_surface == null || !_surface.TryGetPlatformPose(out var newPosition, out var newRotation))
            {
                Clear();
                return characterPosition;
            }

            var linearDelta = newPosition - _position;
            var rotationDelta = newRotation * Quaternion.Inverse(_rotation);

            rotationDelta.ToAngleAxis(out var angleDegrees, out var axis);
            var angularVelocity = axis * (angleDegrees * Mathf.Deg2Rad / dt);
            var carried = newPosition + rotationDelta * (characterPosition - _position);
            PointVelocity = linearDelta / dt + Vector3.Cross(angularVelocity, carried - newPosition);
            var forward = rotationDelta * Vector3.forward;
            yawDeltaDegrees = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;

            _position = newPosition;
            _rotation = newRotation;
            return carried;
        }
    }
}
