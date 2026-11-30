using UnityEngine;

namespace UnityKits.Movement.Camera
{
    // 対象を一定の距離・角度から追うカメラ。入力は扱わない。
    // 壁があると球キャストで距離を詰めて、手前に寄る。
    public sealed class FollowCamera : MonoBehaviour
    {
        [SerializeField]
        private Transform _target;

        [SerializeField]
        private float _distance = 5f;

        [SerializeField]
        private float _yawDegrees;

        [SerializeField]
        private float _pitchDegrees = 20f;

        [SerializeField]
        private LayerMask _collisionLayers = Physics.DefaultRaycastLayers;

        [SerializeField]
        private float _collisionRadius = 0.2f;

        [SerializeField]
        private float _collisionMargin = 0.05f;

        public Transform Target
        {
            get => _target;
            set => _target = value;
        }

        public float Distance
        {
            get => _distance;
            set => _distance = value;
        }

        public float YawDegrees
        {
            get => _yawDegrees;
            set => _yawDegrees = value;
        }

        public float PitchDegrees
        {
            get => _pitchDegrees;
            set => _pitchDegrees = value;
        }

        public LayerMask CollisionLayers
        {
            get => _collisionLayers;
            set => _collisionLayers = value;
        }

        public float CollisionRadius
        {
            get => _collisionRadius;
            set => _collisionRadius = value;
        }

        public float CollisionMargin
        {
            get => _collisionMargin;
            set => _collisionMargin = value;
        }

        private void LateUpdate()
        {
            if (_target == null)
            {
                return;
            }

            var offset = FollowCameraMath.Offset(_yawDegrees, _pitchDegrees, _distance);
            var desiredDistance = offset.magnitude;
            var resolvedDistance = desiredDistance;
            if (desiredDistance > 0f)
            {
                // 対象からカメラの望む位置へ球を転がし、ぶつかったら手前に寄せる。
                // キャスト開始時点でめり込んでいる相手は PhysX が無視する。
                var direction = offset / desiredDistance;
                if (
                    Physics.SphereCast(
                        _target.position,
                        _collisionRadius,
                        direction,
                        out var hit,
                        desiredDistance,
                        _collisionLayers,
                        QueryTriggerInteraction.Ignore
                    )
                )
                {
                    resolvedDistance = FollowCameraMath.ResolveDistance(
                        desiredDistance,
                        hit.distance,
                        _collisionMargin
                    );
                }

                transform.position = _target.position + direction * resolvedDistance;
            }
            else
            {
                transform.position = _target.position;
            }

            transform.LookAt(_target.position);
        }
    }
}
