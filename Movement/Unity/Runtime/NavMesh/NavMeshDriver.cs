using System;
using UnityEngine;
using UnityEngine.AI;

namespace UnityKits.Movement
{
    public sealed class NavMeshDriver : MonoBehaviour
    {
        private const float DefaultStoppingDistance = 0.3f;
        private const float DefaultCornerReachDistance = 0.3f;
        private const float DefaultOffPathDistance = 1.5f;
        private const float MinLengthSquared = 0.0001f;
        private const int InitialCornerBufferSize = 32;

        [SerializeField]
        private CharacterMotor _motor;

        [SerializeField]
        private float _stoppingDistance = DefaultStoppingDistance;

        [SerializeField]
        private float _cornerReachDistance = DefaultCornerReachDistance;

        [SerializeField]
        private float _offPathDistance = DefaultOffPathDistance;

        private readonly PathFollower _follower = new PathFollower();
        private Vector3[] _cornerBuffer = new Vector3[InitialCornerBufferSize];
        private NavMeshPath _path;
        private Vector3 _destination;
        private bool _isNavigating;

        public CharacterMotor Motor
        {
            get => _motor;
            set => _motor = value;
        }

        public float StoppingDistance
        {
            get => _stoppingDistance;
            set => _stoppingDistance = SanitizeNonNegative(value, DefaultStoppingDistance);
        }

        public float CornerReachDistance
        {
            get => _cornerReachDistance;
            set => _cornerReachDistance = SanitizeNonNegative(value, DefaultCornerReachDistance);
        }

        public float OffPathDistance
        {
            get => _offPathDistance;
            set => _offPathDistance = SanitizeNonNegative(value, DefaultOffPathDistance);
        }

        public bool IsNavigating => _isNavigating;

        public event Action<bool> NavigatingChanged;

        public float RemainingDistance =>
            _isNavigating && _motor != null ? _follower.RemainingDistance(_motor.Position) : 0f;

        private void OnValidate()
        {
            StoppingDistance = _stoppingDistance;
            CornerReachDistance = _cornerReachDistance;
            OffPathDistance = _offPathDistance;
        }

        private void Awake()
        {
            // NavMeshPath は MonoBehaviour のコンストラクタやフィールド初期化では作れないため、そこでは作らない
            _path = new NavMeshPath();
        }

        private void OnDisable()
        {
            if (_isNavigating)
            {
                Stop();
            }
        }

        public bool SetDestination(Vector3 target)
        {
            if (_motor == null)
            {
                return false;
            }

            _destination = target;
            if (CalculatePathTo(target))
            {
                SetNavigating(true);
                return true;
            }

            Stop();
            return false;
        }

        public void Stop()
        {
            _follower.Clear();
            SetNavigating(false);
            if (_motor != null)
            {
                _motor.MoveWorld(Vector3.zero);
            }
        }

        private void FixedUpdate()
        {
            if (!_isNavigating || _motor == null)
            {
                return;
            }

            var position = _motor.Position;
            if (_follower.Advance(position, _cornerReachDistance, _stoppingDistance))
            {
                Stop();
                return;
            }

            if (DistanceFromCurrentSegment(position) > _offPathDistance)
            {
                if (
                    !CalculatePathTo(_destination)
                    || _follower.Advance(position, _cornerReachDistance, _stoppingDistance)
                )
                {
                    Stop();
                    return;
                }
            }

            var corner = _follower.CurrentCorner;
            var direction = new Vector3(corner.x - position.x, 0f, corner.z - position.z);
            if (direction.sqrMagnitude > MinLengthSquared)
            {
                direction.Normalize();
            }

            _motor.MoveWorld(direction);
        }

        private bool CalculatePathTo(Vector3 target)
        {
            _path ??= new NavMeshPath();
            var start = _motor.Position;
            if (
                UnityEngine.AI.NavMesh.CalculatePath(start, target, UnityEngine.AI.NavMesh.AllAreas, _path)
                && _path.status == NavMeshPathStatus.PathComplete
            )
            {
                ApplyCalculatedPath();
                return true;
            }

            var radius = _motor.Settings.Height;
            if (
                !UnityEngine.AI.NavMesh.SamplePosition(start, out var startHit, radius, UnityEngine.AI.NavMesh.AllAreas)
                || !UnityEngine.AI.NavMesh.SamplePosition(
                    target,
                    out var targetHit,
                    radius,
                    UnityEngine.AI.NavMesh.AllAreas
                )
            )
            {
                return false;
            }

            if (
                UnityEngine.AI.NavMesh.CalculatePath(
                    startHit.position,
                    targetHit.position,
                    UnityEngine.AI.NavMesh.AllAreas,
                    _path
                )
                && _path.status == NavMeshPathStatus.PathComplete
            )
            {
                ApplyCalculatedPath();
                return true;
            }

            return false;
        }

        private void ApplyCalculatedPath()
        {
            var count = _path.GetCornersNonAlloc(_cornerBuffer);
            while (count == _cornerBuffer.Length)
            {
                _cornerBuffer = new Vector3[_cornerBuffer.Length * 2];
                count = _path.GetCornersNonAlloc(_cornerBuffer);
            }

            _follower.SetPath(_cornerBuffer, count);
        }

        private float DistanceFromCurrentSegment(Vector3 position)
        {
            if (!_follower.HasPath)
            {
                return 0f;
            }

            var from = _follower.SegmentStart;
            var to = _follower.CurrentCorner;
            var segment = new Vector3(to.x - from.x, 0f, to.z - from.z);
            var lengthSquared = segment.sqrMagnitude;
            if (lengthSquared <= MinLengthSquared)
            {
                return PlanarDistance(position, to);
            }

            var toPosition = new Vector3(position.x - from.x, 0f, position.z - from.z);
            var t = Mathf.Clamp01(Vector3.Dot(toPosition, segment) / lengthSquared);
            var closest = from + segment * t;
            return PlanarDistance(position, closest);
        }

        private void SetNavigating(bool value)
        {
            if (_isNavigating == value)
            {
                return;
            }

            _isNavigating = value;
            NavigatingChanged?.Invoke(value);
        }

        private static float SanitizeNonNegative(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }

            return Mathf.Max(0f, value);
        }

        private static float PlanarDistance(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
