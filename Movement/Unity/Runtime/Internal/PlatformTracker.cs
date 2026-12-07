using Unity.Mathematics;
using UnityEngine;
using UnityKits.Movement.Core;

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

            var carried = ComputeCarry(
                characterPosition,
                _position,
                _rotation,
                newPosition,
                newRotation,
                dt,
                settings,
                out yawDeltaDegrees,
                out var pointVelocity
            );
            PointVelocity = pointVelocity;

            _position = newPosition;
            _rotation = newRotation;
            return carried;
        }

        internal static Vector3 ComputeCarry(
            Vector3 characterPosition,
            Vector3 previousPlatformPosition,
            Quaternion previousPlatformRotation,
            Vector3 currentPlatformPosition,
            Quaternion currentPlatformRotation,
            float dt,
            PlatformSettings settings,
            out float yawDeltaDegrees,
            out Vector3 pointVelocity
        )
        {
            var followMovement = settings == null || settings.FollowMovement;
            var followRotation = settings == null || settings.FollowRotation;

            float3 charPos = characterPosition;
            float3 prevPos = previousPlatformPosition;
            quaternion prevRot = previousPlatformRotation;
            float3 curPos = currentPlatformPosition;
            quaternion curRot = currentPlatformRotation;

            MotorMathBurst.ComputePlatformCarry(
                in charPos,
                in prevPos,
                in prevRot,
                in curPos,
                in curRot,
                dt,
                followMovement,
                followRotation,
                out var carried,
                out yawDeltaDegrees,
                out var vel
            );
            pointVelocity = vel;
            return carried;
        }
    }
}
