using Unity.Mathematics;
using UnityEngine;

namespace UnityKits.Pathfinding.AStar
{
    public sealed class PathfindingAreaVolume : MonoBehaviour
    {
        [SerializeField]
        private PathfindingHost? _host;

        [SerializeField]
        private AreaVolumeMode _mode = AreaVolumeMode.DynamicRuntime;

        [SerializeField]
        private ObstacleShape _shape = ObstacleShape.Box;

        [SerializeField]
        private Vector3 _centerOffset;

        [SerializeField]
        private Vector3 _size = new(4f, 2f, 4f);

        [SerializeField]
        private float _radius = 2f;

        [SerializeField]
        private float _height = 2f;

        [SerializeField]
        private byte _areaId = 1;

        [SerializeField]
        private int _priority;

        [SerializeField]
        private float _movementThreshold = 0.1f;

        private AreaVolumeHandle _handle;
        private float3 _lastPosition;
        private quaternion _lastRotation;
        private byte _lastAreaId;
        private int _lastPriority;

        public PathfindingHost? Host
        {
            get => _host;
            set => _host = value;
        }

        public AreaVolumeMode Mode
        {
            get => _mode;
            set => _mode = value;
        }

        public byte AreaId
        {
            get => _areaId;
            set => _areaId = value;
        }

        public int Priority
        {
            get => _priority;
            set => _priority = value;
        }

        public ObstacleShape Shape
        {
            get => _shape;
            set => _shape = value;
        }

        public Vector3 Size
        {
            get => _size;
            set => _size = value;
        }

        public float Radius
        {
            get => _radius;
            set => _radius = Mathf.Max(0f, value);
        }

        public float Height
        {
            get => _height;
            set => _height = Mathf.Max(0f, value);
        }

        public AreaVolumeHandle Handle => _handle;

        public AreaVolumeDescriptor BuildDescriptor()
        {
            var worldCenter = ((float3)transform.TransformPoint(_centerOffset)).ToNavVec3();
            var lossy = math.abs((float3)transform.lossyScale);
            var rot = ((quaternion)transform.rotation).ToNavQuat();

            return _shape switch
            {
                ObstacleShape.Sphere => AreaVolumeDescriptor.Sphere(
                    worldCenter,
                    _radius * math.cmax(lossy),
                    _areaId,
                    _priority
                ),
                ObstacleShape.Capsule => AreaVolumeDescriptor.Capsule(
                    worldCenter,
                    _radius * math.max(lossy.x, lossy.z),
                    _height * lossy.y,
                    _areaId,
                    _priority,
                    rot
                ),
                _ => AreaVolumeDescriptor.Box(
                    worldCenter,
                    ((float3)_size * lossy * 0.5f).ToNavVec3(),
                    _areaId,
                    _priority,
                    rot
                ),
            };
        }

        private void OnEnable()
        {
            if (_mode != AreaVolumeMode.DynamicRuntime || _host == null)
            {
                return;
            }

            var desc = BuildDescriptor();
            _handle = _host.World.AddAreaVolume(in desc);
            _lastPosition = desc.Center.ToFloat3();
            _lastRotation = desc.Rotation.ToQuaternion();
            _lastAreaId = desc.AreaId;
            _lastPriority = desc.Priority;
        }

        private void Update()
        {
            if (_mode != AreaVolumeMode.DynamicRuntime || !_handle.IsValid || _host == null || !_host.HasWorld)
            {
                return;
            }

            var desc = BuildDescriptor();
            var curPos = desc.Center.ToFloat3();
            var curRot = desc.Rotation.ToQuaternion();
            var movedSq = math.distancesq(_lastPosition, curPos);
            var rotDiff = 1f - math.abs(math.dot(_lastRotation.value, curRot.value));
            if (
                movedSq >= _movementThreshold * _movementThreshold
                || rotDiff > 1e-3f
                || _lastAreaId != desc.AreaId
                || _lastPriority != desc.Priority
            )
            {
                _host.World.UpdateAreaVolume(_handle, in desc);
                _lastPosition = curPos;
                _lastRotation = curRot;
                _lastAreaId = desc.AreaId;
                _lastPriority = desc.Priority;
            }
        }

        private void OnDisable()
        {
            if (_handle.IsValid && _host != null && _host.HasWorld)
            {
                _host.World.RemoveAreaVolume(_handle);
            }

            _handle = AreaVolumeHandle.Invalid;
        }
    }
}
