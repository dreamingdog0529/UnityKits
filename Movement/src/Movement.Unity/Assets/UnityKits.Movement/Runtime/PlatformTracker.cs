using UnityEngine;

namespace UnityKits.Movement
{
    // 接地している剛体の姿勢変化を追い、運搬と離脱速度を計算する。
    // 姿勢は台ハンドルの Position / Rotation だけから取る。
    // スクリプトで動かすキネマティックな剛体は linearVelocity が 0 のままなので、
    // そちらからは台の動きが分からない。
    internal sealed class PlatformTracker
    {
        private IPlatformBody _body;
        private Vector3 _position;
        private Quaternion _rotation;

        public bool HasPlatform => _body != null;

        // 追跡中の点（キャラクターの位置）における台の速度。Carry のたびに更新される。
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

        // 台の姿勢変化ぶんキャラクターを運び、新しい位置を返す。ヨーの変化量も返す。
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
            // 接線速度の半径は、運搬後の位置から測る（並進と回転が同時でも正しくなる）。
            PointVelocity =
                linearDelta / dt + Vector3.Cross(angularVelocity, carried - newPosition);
            var forward = rotationDelta * Vector3.forward;
            yawDeltaDegrees = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;

            _position = newPosition;
            _rotation = newRotation;
            return carried;
        }
    }
}
