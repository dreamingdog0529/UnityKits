using R3;
using UnityEngine;
using UnityEngine.AI;

namespace UnityKits.Movement.NavMesh
{
    // NavMesh の経路に沿ってモーターを歩かせる運転手。
    // FixedUpdate で現在の角への方向をモーターの入力へ変換する。
    public sealed class NavMeshDriver : MonoBehaviour
    {
        // ゼロとみなす長さの二乗。方向や区間が潰れている場合の判定に使う。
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

        public float RemainingDistance =>
            IsNavigating && _motor != null
                ? _follower.RemainingDistance(_motor.transform.position)
                : 0f;

        private void Awake()
        {
            // NavMeshPath は MonoBehaviour のコンストラクタやフィールド初期化では作れない。
            _path = new NavMeshPath();
            _navigatingSource = new ReactiveProperty<bool>(false);
            _navigatingState = _navigatingSource.ToReadOnlyReactiveProperty();
        }

        private void OnDestroy()
        {
            _navigatingState?.Dispose();
            _navigatingSource?.Dispose();
        }

        // 目的地への経路が引けたら移動を始める。引けなければ false を返し、
        // 移動状態には入らない。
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

            // 引けなかったら、前の移動も含めて止める。入力が残ると
            // 目的地が無いまま歩き続けてしまうため。
            Stop();
            return false;
        }

        // 移動を取りやめ、入力もゼロに戻す。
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

            // 現在の区間から外れすぎていたら、目的地へ経路を引き直す。
            // 引き直しに失敗したらそこで取りやめる。
            if (
                DistanceFromCurrentSegment(position) > OffPathDistance
                && !CalculatePathTo(_destination)
            )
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

            // モーターの入力空間へ戻す（基準フレームのヨーの逆回転）。
            if (_motor.ReferenceFrame != null)
            {
                direction =
                    Quaternion.Euler(0f, -_motor.ReferenceFrame.eulerAngles.y, 0f) * direction;
            }

            _motor.Move(new Vector2(direction.x, direction.z));
        }

        private bool CalculatePathTo(Vector3 target)
        {
            // Awake 前に SetDestination が呼ばれた場合の保険。
            _path ??= new NavMeshPath();
            var start = _motor.transform.position;
            if (
                UnityEngine.AI.NavMesh.CalculatePath(
                    start,
                    target,
                    UnityEngine.AI.NavMesh.AllAreas,
                    _path
                )
                && _path.status == NavMeshPathStatus.PathComplete
            )
            {
                _follower.SetPath(_path.corners);
                return true;
            }

            // 端点がメッシュから外れている場合は、近い点へ寄せて1回だけ引き直す。
            var radius = _motor.Settings.Height;
            if (
                !UnityEngine.AI.NavMesh.SamplePosition(
                    start,
                    out var startHit,
                    radius,
                    UnityEngine.AI.NavMesh.AllAreas
                )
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
