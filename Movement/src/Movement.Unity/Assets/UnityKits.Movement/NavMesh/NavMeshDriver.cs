using R3;
using UnityEngine;
using UnityEngine.AI;

namespace UnityKits.Movement.NavMesh
{
    public sealed class NavMeshDriver : MonoBehaviour
    {
        private const float MinLengthSquared = 0.0001f;

        [SerializeField]
        private CharacterMotor _motor;

        public float StoppingDistance = 0.3f;
        public float CornerReachDistance = 0.3f;
        public float OffPathDistance = 1.5f;

        private readonly PathFollower _follower = new PathFollower();
        private NavMeshPath _path;
        private Vector3 _destination;
        private ReactiveProperty<bool> _navigatingSource;
        private ReadOnlyReactiveProperty<bool> _navigatingState;

        public CharacterMotor Motor
        {
            get => _motor;
            set => _motor = value;
        }

        public bool IsNavigating { get; private set; }

        public ReadOnlyReactiveProperty<bool> IsNavigatingState => _navigatingState;

        public float RemainingDistance => IsNavigating && _motor != null ? _follower.RemainingDistance(_motor.transform.position) : 0f;

        private void Awake()
        {
            // NavMeshPath は MonoBehaviour のコンストラクタやフィールド初期化では作れないため、そこでは作らない
            _path = new NavMeshPath();
            _navigatingSource = new ReactiveProperty<bool>(false);
            _navigatingState = _navigatingSource.ToReadOnlyReactiveProperty();
        }

        private void OnDestroy()
        {
            _navigatingState?.Dispose();
            _navigatingSource?.Dispose();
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
                _motor.Move(Vector2.zero);
            }
        }

        private void FixedUpdate()
        {
            if (!IsNavigating || _motor == null)
            {
                return;
            }

            var position = _motor.transform.position;
            if (_follower.Advance(position, CornerReachDistance, StoppingDistance))
            {
                Stop();
                return;
            }

            if (DistanceFromCurrentSegment(position) > OffPathDistance && !CalculatePathTo(_destination))
            {
                Stop();
                return;
            }

            var corner = _follower.CurrentCorner;
            var direction = new Vector3(corner.x - position.x, 0f, corner.z - position.z);
            if (direction.sqrMagnitude > MinLengthSquared)
            {
                direction.Normalize();
            }

            if (_motor.ReferenceFrame != null)
            {
                direction = Quaternion.Euler(0f, -_motor.ReferenceFrame.eulerAngles.y, 0f) * direction;
            }

            _motor.Move(new Vector2(direction.x, direction.z));
        }

        private bool CalculatePathTo(Vector3 target)
        {
            _path ??= new NavMeshPath();
            var start = _motor.transform.position;
            if (UnityEngine.AI.NavMesh.CalculatePath(start, target, UnityEngine.AI.NavMesh.AllAreas, _path) && _path.status == NavMeshPathStatus.PathComplete)
            {
                _follower.SetPath(_path.corners);
                return true;
            }

            var radius = _motor.Settings.Height;
            if (!UnityEngine.AI.NavMesh.SamplePosition(start, out var startHit, radius, UnityEngine.AI.NavMesh.AllAreas) || !UnityEngine.AI.NavMesh.SamplePosition(target, out var targetHit, radius, UnityEngine.AI.NavMesh.AllAreas))
            {
                return false;
            }

            if (UnityEngine.AI.NavMesh.CalculatePath(startHit.position, targetHit.position, UnityEngine.AI.NavMesh.AllAreas, _path) && _path.status == NavMeshPathStatus.PathComplete)
            {
                _follower.SetPath(_path.corners);
                return true;
            }

            return false;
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
            IsNavigating = value;
            if (_navigatingSource != null)
            {
                _navigatingSource.Value = value;
            }
        }

        private static float PlanarDistance(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
