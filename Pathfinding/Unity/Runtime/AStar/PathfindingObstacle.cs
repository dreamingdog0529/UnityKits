using Unity.Mathematics;
using UnityEngine;

namespace UnityKits.Pathfinding.AStar
{
    public sealed class PathfindingObstacle : MonoBehaviour
    {
        [SerializeField]
        private PathfindingHost? _host;

        [SerializeField]
        private ObstacleShape _shape = ObstacleShape.Box;

        [SerializeField]
        private Vector3 _centerOffset;

        [SerializeField]
        private Vector3 _size = Vector3.one;

        [SerializeField]
        private float _radius = 0.5f;

        [SerializeField]
        private float _height = 2.0f;

        [SerializeField]
        private byte _areaId;

        [SerializeField]
        private bool _isBlocking = true;

        [SerializeField]
        private float _movementThreshold = 0.1f;

        private ObstacleHandle _handle;
        private float3 _lastPosition;
        private quaternion _lastRotation;

        public PathfindingHost? Host
        {
            get => _host;
            set => _host = value;
        }

        public ObstacleHandle Handle => _handle;

        public ObstacleDescriptor BuildDescriptor()
        {
            var worldCenter = ((float3)transform.TransformPoint(_centerOffset)).ToNavVec3();
            var lossy = math.abs((float3)transform.lossyScale);
            var rot = ((quaternion)transform.rotation).ToNavQuat();

            return _shape switch
            {
                ObstacleShape.Sphere => ObstacleDescriptor.Sphere(
                    worldCenter,
                    _radius * math.cmax(lossy),
                    _areaId,
                    _isBlocking
                ),
                ObstacleShape.Capsule => ObstacleDescriptor.Capsule(
                    worldCenter,
                    _radius * math.max(lossy.x, lossy.z),
                    _height * lossy.y,
                    rot,
                    _areaId,
                    _isBlocking
                ),
                _ => ObstacleDescriptor.Box(
                    worldCenter,
                    ((float3)_size * lossy * 0.5f).ToNavVec3(),
                    rot,
                    _areaId,
                    _isBlocking
                ),
            };
        }

        private void OnEnable()
        {
            if (_host == null)
            {
                return;
            }

            var desc = BuildDescriptor();
            _handle = _host.World.AddObstacle(in desc);
            _lastPosition = desc.Center.ToFloat3();
            _lastRotation = desc.Rotation.ToQuaternion();
        }

        private void Update()
        {
            if (!_handle.IsValid || _host == null || !_host.HasWorld)
            {
                return;
            }

            var desc = BuildDescriptor();
            var curPos = desc.Center.ToFloat3();
            var curRot = desc.Rotation.ToQuaternion();
            var movedSq = math.distancesq(_lastPosition, curPos);
            var rotDiff = 1f - math.abs(math.dot(_lastRotation.value, curRot.value));
            if (movedSq >= _movementThreshold * _movementThreshold || rotDiff > 1e-3f)
            {
                _host.World.UpdateObstacle(_handle, in desc);
                _lastPosition = curPos;
                _lastRotation = curRot;
            }
        }

        private void OnDisable()
        {
            if (_handle.IsValid && _host != null && _host.HasWorld)
            {
                _host.World.RemoveObstacle(_handle);
            }

            _handle = ObstacleHandle.Invalid;
        }
    }
}
