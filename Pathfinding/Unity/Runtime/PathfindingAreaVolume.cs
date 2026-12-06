using Unity.Mathematics;
using UnityEngine;

namespace UnityKits.Pathfinding
{
    public sealed class PathfindingAreaVolume : MonoBehaviour
    {
        [SerializeField]
        private PathfindingHost _host;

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

        public PathfindingHost Host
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
            var worldCenter = (float3)transform.TransformPoint(_centerOffset);
            var lossy = (float3)math.abs(transform.lossyScale);
            var rot = (quaternion)transform.rotation;

            return _shape switch
            {
                ObstacleShape.Sphere => AreaVolumeDescriptor.CreateSphere(worldCenter, _radius * math.cmax(lossy), _areaId, _priority),
                ObstacleShape.Capsule => AreaVolumeDescriptor.CreateCapsule(worldCenter, _radius * math.max(lossy.x, lossy.z), _height * lossy.y, _areaId, _priority, rot),
                _ => AreaVolumeDescriptor.CreateBox(worldCenter, (float3)_size * lossy * 0.5f, _areaId, _priority, rot),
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
            _lastPosition = desc.Center;
            _lastRotation = desc.Rotation;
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
            var movedSq = math.distancesq(_lastPosition, desc.Center);
            var rotDiff = 1f - math.abs(math.dot(_lastRotation.value, desc.Rotation.value));
            if (movedSq >= _movementThreshold * _movementThreshold || rotDiff > 1e-3f || _lastAreaId != desc.AreaId || _lastPriority != desc.Priority)
            {
                _host.World.UpdateAreaVolume(_handle, in desc);
                _lastPosition = desc.Center;
                _lastRotation = desc.Rotation;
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
