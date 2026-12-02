using UnityEngine;

namespace UnityKits.Movement
{
    // 台の姿勢はハンドルの位置と回転だけから取る。スクリプトで動かすキネマティックな剛体は linearVelocity が 0 のままであるため、そちらからは台の動きが分からない
    internal sealed class PlatformTracker
    {
        private IPlatformBody _body;
        private Vector3 _position;
        private Quaternion _rotation;

        public bool HasPlatform => _body != null;

        public Vector3 PointVelocity { get; private set; }

        public void Track(IPlatformBody body)
        {
            _body = body;
            _position = body.Position;
            _rotation = body.Rotation;
        }

        public void Clear()
        {
            _body = null;
            PointVelocity = Vector3.zero;
        }

        public Vector3 Carry(Vector3 characterPosition, float dt, out float yawDeltaDegrees)
        {
            yawDeltaDegrees = 0f;
            if (_body == null)
            {
                return characterPosition;
            }

            var newPosition = _body.Position;
            var newRotation = _body.Rotation;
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
