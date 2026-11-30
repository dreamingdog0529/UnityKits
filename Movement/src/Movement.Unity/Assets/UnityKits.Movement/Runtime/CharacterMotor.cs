using System;
using System.Collections.Generic;
using R3;
using UnityEngine;

namespace UnityKits.Movement
{
    // キネマティックな Rigidbody を FixedUpdate で駆動するカプセル型モーター。
    // シミュレーション上の姿勢を保持し、物理の適用はステップ末尾の1回だけにまとめている。
    public sealed class CharacterMotor : MonoBehaviour
    {
        // 段差の転がり落ちで探査が一瞬外れても接地を保持する猶予の範囲。
        private const float GroundedGraceMaxFallSpeed = 2.5f;
        private const int GroundedGraceMaxSteps = 2;

        // 自動の向き直しが働き始める水平速度。
        private const float FacingMinSpeed = 0.1f;

        // 押し判定で「地面として踏んでいる面」とみなす法線の Y 成分の下限。
        private const float GroundNormalThreshold = 0.5f;

        // 重なり判定でカプセルを縮める量。移動側と同じ余裕を持たせる。
        private const float OverlapShrink = 0.02f;

        private const int OverlapBufferSize = 8;

        [SerializeField]
        private MotorSettings _settings = new MotorSettings();

        private Rigidbody _body;
        private CapsuleCollider _capsule;
        private Vector3 _currentPosition;
        private float _yaw;
        private Vector2 _input;
        private Vector3 _velocity;
        private readonly List<MotorHit> _hits = new List<MotorHit>();
        private ReactiveProperty<bool> _groundedSource;
        private ReadOnlyReactiveProperty<bool> _groundedState;
        private ReactiveProperty<GroundInfo> _groundSource;
        private ReadOnlyReactiveProperty<GroundInfo> _groundState;
        private Subject<LandingInfo> _landedSubject;
        private float _impactVelocityY;
        private readonly PlatformTracker _platform = new PlatformTracker();
        private Vector3 _platformVelocity;
        private bool _jumpAscending;
        private bool _stepEnteringGrounded;
        private GroundInfo _stepEnteringGround;
        private int _groundedGraceSteps;
        private Vector3 _forceAccumulator;
        private Vector3 _impulseAccumulator;
        private Vector3 _velocityOverride;
        private bool _hasVelocityOverride;
        private bool _overrideSetsLeftByJump;
        private Vector3 _queuedPosition;
        private bool _hasQueuedPosition;
        private bool _queuedPositionIsTeleport;
        private float _queuedYaw;
        private bool _hasQueuedYaw;
        private readonly HashSet<Collider> _ignoredColliders = new HashSet<Collider>();
        private float _currentHeight;
        private readonly IMotorSurface[] _overlapBuffer = new IMotorSurface[OverlapBufferSize];
        private IMovementBackend _backend;
        private bool _presenceAttached;
        private readonly List<MovementAbility> _abilities = new List<MovementAbility>();
        private Vector3 _rootMotionDelta;
        private float _rootMotionYaw;
        private bool _rootMotionHasYaw;

        public MotorSettings Settings => _settings;

        // 物理バックエンド。初回アクセスで決まり、以降は変わらない。
        // Box3D アセンブリが登録した工場があればそちら、無ければ PhysX。
        internal IMovementBackend Backend => _backend ??= MovementBackendFactory.Create(this);

        // 無効化中のコライダーの記録。バックエンドがフィルタに使う。
        internal ISet<Collider> IgnoredColliders => _ignoredColliders;

        // 自前のカプセルと剛体。バックエンドが自分の素性を解決するときに使う。
        internal CapsuleCollider Capsule => _capsule;
        internal Rigidbody Body => _body;

        public bool IsGrounded { get; private set; }

        // このステップに入った時点での接地状態。1ステップ前の IsGrounded と同じ。
        public bool WasGrounded { get; private set; }

        public ReadOnlyReactiveProperty<bool> IsGroundedState => _groundedState;

        // 着地した瞬間に流れる。開始時の接地やテレポートでの接地では流れない。
        public Observable<LandingInfo> Landed => _landedSubject;

        public ReadOnlyReactiveProperty<GroundInfo> GroundState => _groundState;
        public Vector3 Velocity => _velocity;
        public Transform ReferenceFrame { get; set; }
        public GroundInfo Ground { get; private set; }

        // 足元から真下を探査し、地面までの高さを返す。届く範囲に無ければ false。
        public bool TryGetHeightAboveGround(float maxDistance, out float height)
        {
            var info = ProbeGround(maxDistance);
            if (!info.Found)
            {
                height = 0f;
                return false;
            }

            height = _currentPosition.y - _currentHeight * 0.5f - info.Point.y;
            return true;
        }

        // しゃがみを予約する。CrouchAbility へ振り分ける。次の物理ステップの先頭で、
        // 足元を保ったまま背が低くなる。
        public void Crouch()
        {
            GetEnabledCrouchAbility()?.Crouch();
        }

        // 立ち上がりを予約する。CrouchAbility へ振り分ける。頭上に余裕が無ければ
        // 要求は捨てられ、しゃがんだままになる。
        public void UnCrouch()
        {
            GetEnabledCrouchAbility()?.UnCrouch();
        }

        // 登録されていて有効な CrouchAbility。無ければ null。
        private CrouchAbility GetEnabledCrouchAbility()
        {
            var crouch = GetAbility<CrouchAbility>();
            return crouch != null && crouch.IsEnabled ? crouch : null;
        }

        // カプセルの背丈を変える。中心を差分の半分だけずらし、足元は保つ。
        internal void ApplyCapsuleHeight(float height)
        {
            _currentPosition.y += (height - _currentHeight) * 0.5f;
            _currentHeight = height;
            _capsule.height = height;

            // プレゼンスの背丈も今の姿勢に合わせる。他のモーターがこのステップの
            // 後半で探査しても、古い背丈を見ないようにするため。
            Backend.UpdatePresence(_currentPosition, _currentHeight);
        }

        // 登録されているアビリティ。登録した順に並ぶ。
        public IReadOnlyList<MovementAbility> Abilities => _abilities;

        // アビリティを取り付ける。OnAttach はこの呼び出しの中で同期的に走る。
        // 同じインスタンスの二重登録は受け付けない。別のモーターに付いている
        // インスタンスも受け付けない（参照が食い違って壊れるため）。
        public bool AddAbility(MovementAbility ability)
        {
            if (ability == null)
            {
                throw new ArgumentNullException(nameof(ability));
            }

            if (ability.Motor != null || _abilities.Contains(ability))
            {
                return false;
            }

            _abilities.Add(ability);
            ability.Motor = this;
            ability.OnAttach();
            return true;
        }

        // アビリティを取り外す。OnDetach はこの呼び出しの中で同期的に走る。
        public bool RemoveAbility(MovementAbility ability)
        {
            if (ability == null || !_abilities.Remove(ability))
            {
                return false;
            }

            ability.OnDetach();
            ability.Motor = null;
            return true;
        }

        // 型で探す。最初に一致したものを返し、無ければ null。
        public T GetAbility<T>()
            where T : MovementAbility
        {
            for (var i = 0; i < _abilities.Count; i++)
            {
                if (_abilities[i] is T match)
                {
                    return match;
                }
            }

            return null;
        }

        // 速度を決めるアビリティを選ぶ。有効で所有権を望むものの中から
        // 優先度が最も高いものを返し、同点なら先に登録した方が勝つ。
        internal MovementAbility ResolveVelocityOwner()
        {
            MovementAbility owner = null;
            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (!ability.IsEnabled || !ability.WantsVelocityOwnership)
                {
                    continue;
                }

                if (owner == null || ability.Priority > owner.Priority)
                {
                    owner = ability;
                }
            }

            return owner;
        }

        // フックへ渡す1ステップぶんの材料を、その時点の速度で組み立てる。
        // 接地と地面は、ステップに入った時点で確定した値を全フックで共有する。
        private AbilityStep CreateStep(
            float deltaTime,
            Vector3 desiredDirection,
            bool locomotionOwnedVelocity,
            bool velocityOverrideActive = false
        )
        {
            return new AbilityStep(
                deltaTime,
                _input,
                desiredDirection,
                _velocity,
                _currentPosition,
                _stepEnteringGrounded,
                WasGrounded,
                _stepEnteringGround,
                _settings,
                velocityOverrideActive,
                locomotionOwnedVelocity
            );
        }

        private void InvokeStepStartHooks(in AbilityStep step)
        {
            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (ability.IsEnabled)
                {
                    ability.OnStepStart(in step);
                }
            }
        }

        private void AccumulateAbilityDisplacement(in AbilityStep step, ref Vector3 displacement)
        {
            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (ability.IsEnabled)
                {
                    ability.AccumulateDisplacement(in step, ref displacement);
                }
            }
        }

        private void InvokeStepEndHooks(in AbilityStep step)
        {
            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (ability.IsEnabled)
                {
                    ability.OnStepEnd(in step);
                }
            }
        }

        // テレポートの知らせ。有効かどうかに関わらず、全アビリティへ届ける。
        // 無効の間に残った予約を、再有効化したときに発火させないため。
        // 届ける相手は呼び出し時点の登録で固定する。フックの中で登録が
        // 変わっても、途中で外れた相手には届けず、途中で付いた相手にも届けない。
        private void InvokeTeleportedHooks()
        {
            var snapshot = _abilities.ToArray();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var ability = snapshot[i];
                if (_abilities.Contains(ability))
                {
                    ability.OnTeleported();
                }
            }
        }

        // 外力での引き離しの知らせ。有効なアビリティへだけ届ける。
        // 届ける相手の固定の仕方はテレポートと同じで、有効かどうかは
        // 届ける時点で見る。
        private void InvokeImpulseDepartureHooks()
        {
            var snapshot = _abilities.ToArray();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var ability = snapshot[i];
                if (_abilities.Contains(ability) && ability.IsEnabled)
                {
                    ability.OnImpulseDeparture();
                }
            }
        }

        // ルートモーションの差分を溜める。次の物理ステップで、速度とは別枠の
        // 変位として衝突スライドを通し、ヨーは向きへ足す。Velocity には影響しない。
        public void ApplyRootMotion(Vector3 deltaPosition, float deltaYawDegrees)
        {
            _rootMotionDelta += deltaPosition;
            _rootMotionYaw += deltaYawDegrees;
            if (deltaYawDegrees != 0f)
            {
                _rootMotionHasYaw = true;
            }
        }

        // 移動入力を保持する。最後の呼び出しが勝ち、次の呼び出しまで維持される。
        public void Move(Vector2 input)
        {
            _input = Vector2.ClampMagnitude(input, 1f);
        }

        // 他のモーターに押されたときの受け口。水平速度が渡された速度変化に
        // 届いていなければ、その方向へ引き上げる。減速させることはない。
        public void ReceivePush(Vector3 delta)
        {
            var planarDelta = new Vector3(delta.x, 0f, delta.z);
            var speed = planarDelta.magnitude;
            if (speed <= 0f)
            {
                return;
            }

            var direction = planarDelta / speed;
            var planar = new Vector3(_velocity.x, 0f, _velocity.z);
            var along = Vector3.Dot(planar, direction);
            if (along < speed)
            {
                planar += direction * (speed - along);
                _velocity = new Vector3(planar.x, _velocity.y, planar.z);
            }
        }

        // ジャンプを予約する。JumpAbility へ振り分ける。
        // 速度を通常移動以外が担っている間は、ジャンプ系は受け付けない。
        public void Jump()
        {
            if (!(ResolveVelocityOwner() is LocomotionAbility))
            {
                return;
            }

            GetEnabledJumpAbility()?.PressJump();
        }

        // 継続的な力を予約する。次の物理ステップで、質量とステップ時間ぶんの
        // 速度変化として適用され、予約は消える。
        public void AddForce(Vector3 force)
        {
            _forceAccumulator += force;
        }

        // 瞬間的な力積を予約する。次の物理ステップで、質量ぶんの速度変化として適用される。
        public void AddImpulse(Vector3 impulse)
        {
            _impulseAccumulator += impulse;
        }

        // 爆発のような点源からの力積を予約する。現在の位置で計算し、力積として積む。
        public void AddExplosionForce(float force, Vector3 origin, float radius)
        {
            _impulseAccumulator +=
                MotorMath.ExplosionDeltaVelocity(
                    _currentPosition,
                    origin,
                    force,
                    radius,
                    _settings.Mass
                ) * _settings.Mass;
        }

        // 速度そのものを差し替える。次の物理ステップでは通常の速度計算を飛ばし、
        // この速度がそのまま使われる。
        public void Launch(Vector3 velocity)
        {
            _velocityOverride = velocity;
            _hasVelocityOverride = true;
            _overrideSetsLeftByJump = true;
        }

        // 速度を直接入れる。次の1ステップだけ、通常の速度計算（摩擦や接地の
        // 張り付きを含む）を飛ばしてこの速度で動く。Launch と同じ受け口で、
        // 後に呼んだ方が勝つ。ジャンプで離れた扱いにはしないので、
        // コヨーテタイムは通常どおり仕掛かる。
        public void SetVelocity(Vector3 velocity)
        {
            _velocityOverride = velocity;
            _hasVelocityOverride = true;
            _overrideSetsLeftByJump = false;
        }

        // 位置を直接移す。速度とジャンプ回数はそのまま。台の追跡は切り、
        // 接地はそのステップの通常の探査で取り直す。次の物理ステップの先頭で適用される。
        public void SetPosition(Vector3 position)
        {
            _queuedPosition = position;
            _hasQueuedPosition = true;
            _queuedPositionIsTeleport = false;
        }

        // 位置を移し、速度を止め、その場で接地を取り直す。
        // 次の物理ステップの先頭で適用され、そのステップから IsGrounded が正しくなる。
        // テレポートより前に予約されていたジャンプと速度の差し替えは取り消す。
        // テレポートの後に予約されたものは、通常どおり効く。
        public void Teleport(Vector3 position)
        {
            InvokeTeleportedHooks();
            _hasVelocityOverride = false;
            _queuedPosition = position;
            _hasQueuedPosition = true;
            _queuedPositionIsTeleport = true;
        }

        // 向きを直接変える。次の物理ステップの先頭で適用される。
        public void SetRotation(Quaternion rotation)
        {
            _queuedYaw = rotation.eulerAngles.y;
            _hasQueuedYaw = true;
        }

        // 指定したコライダーとの衝突を無効化／有効化する。探査・移動・押しの
        // すべてから外れる。今立っている相手を無効化したら、台の追跡も切る。
        public void IgnoreCollision(Collider other, bool ignore = true)
        {
            if (other == null)
            {
                return;
            }

            if (ignore)
            {
                _ignoredColliders.Add(other);
                if (Ground.Collider == other)
                {
                    _platform.Clear();
                    _platformVelocity = Vector3.zero;
                }
            }
            else
            {
                _ignoredColliders.Remove(other);
            }
        }

        public bool IsIgnoringCollision(Collider other)
        {
            return other != null && _ignoredColliders.Contains(other);
        }

        // 接地の拘束（台の運搬・張り付き・段差の吸着と、接地としての扱い）が
        // 有効かどうか。止めると、物理的な接触は残したまま接地扱いだけが外れる。
        public bool GroundConstraintEnabled { get; private set; } = true;

        public void PauseGroundConstraint()
        {
            GroundConstraintEnabled = false;
        }

        public void ResumeGroundConstraint()
        {
            GroundConstraintEnabled = true;
        }

        // 接地の記録をその場で消す。台の追跡と継承速度も切り、次の探査で取り直す。
        public void ClearGround()
        {
            _platform.Clear();
            _platformVelocity = Vector3.zero;
            _groundedGraceSteps = 0;
            SetGround(GroundInfo.None);
            SetGrounded(false);
        }

        // ジャンプを離したときに呼ぶ。JumpAbility へ振り分ける。
        // 速度を通常移動以外が担っている間は、ジャンプ系は受け付けない。
        public void StopJumping()
        {
            if (!(ResolveVelocityOwner() is LocomotionAbility))
            {
                return;
            }

            GetEnabledJumpAbility()?.ReleaseJump();
        }

        // 登録されていて有効な JumpAbility。無ければ null。
        private JumpAbility GetEnabledJumpAbility()
        {
            var jump = GetAbility<JumpAbility>();
            return jump != null && jump.IsEnabled ? jump : null;
        }

        // 鉛直速度だけを差し替える。アビリティが上昇を打ち切るときに使う。
        internal void SetVerticalVelocity(float y)
        {
            _velocity = new Vector3(_velocity.x, y, _velocity.z);
        }

        // ジャンプの初速が適用されたことを記録する。上昇の間は接地の即時再判定を抑える。
        internal void NoteJumpTakeoff()
        {
            _jumpAscending = true;
        }

        private void Awake()
        {
            if (_settings == null)
            {
                _settings = new MotorSettings();
            }

            _body = GetComponent<Rigidbody>();
            if (_body == null)
            {
                _body = gameObject.AddComponent<Rigidbody>();
            }

            _body.isKinematic = true;
            _body.useGravity = false;
            _body.freezeRotation = true;
            _body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            _body.interpolation = RigidbodyInterpolation.None;

            _capsule = GetComponent<CapsuleCollider>();
            if (_capsule == null)
            {
                _capsule = gameObject.AddComponent<CapsuleCollider>();
            }

            _capsule.radius = _settings.Radius;
            _capsule.height = _settings.Height;
            _capsule.center = Vector3.zero;

            _currentPosition = _body.position;
            _yaw = transform.eulerAngles.y;

            _groundedSource = new ReactiveProperty<bool>(false);
            _groundedState = _groundedSource.ToReadOnlyReactiveProperty();
            _groundSource = new ReactiveProperty<GroundInfo>(GroundInfo.None);
            _groundState = _groundSource.ToReadOnlyReactiveProperty();
            _landedSubject = new Subject<LandingInfo>();
            _currentHeight = _settings.Height;
            AddAbility(new LocomotionAbility(_settings.Locomotion));
            AddAbility(new JumpAbility(_settings.Jump));
            AddAbility(new CrouchAbility(_settings.Crouch));
            AttachPresence();
        }

        // 存在の付け外し。無効化されるとバックエンド側の存在も消え、
        // 有効化で戻る（PhysX ではコライダーが GameObject に追随する）。
        private void AttachPresence()
        {
            if (_presenceAttached)
            {
                return;
            }

            _presenceAttached = true;
            Backend.AttachPresence(_currentPosition, _settings.Radius, _currentHeight);
        }

        private void DetachPresence()
        {
            if (!_presenceAttached)
            {
                return;
            }

            _presenceAttached = false;
            _backend.DetachPresence();
        }

        private void OnEnable()
        {
            AttachPresence();
        }

        private void OnDisable()
        {
            DetachPresence();
        }

        private void Start()
        {
            // 床の上に置かれた場合、最初のステップから接地していることにする。
            SetGround(ProbeGround(GroundProbe.ProbeDistance));
            SetGrounded(Ground.Found && Ground.IsWalkable);
            WasGrounded = IsGrounded;
        }

        private void OnDestroy()
        {
            DetachPresence();

            // アビリティ側が持つ状態も確実に片付くよう、先にすべて取り外す。
            if (_abilities.Count > 0)
            {
                var snapshot = _abilities.ToArray();
                for (var i = snapshot.Length - 1; i >= 0; i--)
                {
                    RemoveAbility(snapshot[i]);
                }
            }

            _groundedState?.Dispose();
            _groundedSource?.Dispose();
            _groundState?.Dispose();
            _groundSource?.Dispose();
            _landedSubject?.Dispose();
        }

        // Ground と GroundState をずらさないよう、代入は必ずここを通す。
        private void SetGround(GroundInfo info)
        {
            Ground = info;
            _groundSource.Value = info;
        }

        // 現在の姿勢での接地探査。段階 (8) と高さ取得で共用する。
        private GroundInfo ProbeGround(float probeDistance)
        {
            return GroundProbe.Probe(
                Backend,
                _currentPosition,
                _settings.Radius,
                _currentHeight,
                probeDistance,
                _settings
            );
        }

        private void FixedUpdate()
        {
            var dt = Time.fixedDeltaTime;
            WasGrounded = IsGrounded;

            // 基準フレームの回転と希望方向は入力だけから決まる純粋な計算なので、
            // ステップの先頭で一度だけ求め、すべてのフックで同じ値を使う。
            var frameRotation =
                ReferenceFrame != null
                    ? Quaternion.Euler(0f, ReferenceFrame.eulerAngles.y, 0f)
                    : Quaternion.identity;
            var desiredDirection = frameRotation * new Vector3(_input.x, 0f, _input.y);

            // (1) 位置と向きの直接変更を先に適用する。運搬より前に済ませ、
            // 移った先の姿勢でこのステップの残りを計算する。
            if (_hasQueuedPosition)
            {
                _hasQueuedPosition = false;
                var isTeleport = _queuedPositionIsTeleport;
                _queuedPositionIsTeleport = false;
                _currentPosition = _queuedPosition;
                Backend.UpdatePresence(_currentPosition, _currentHeight);
                _platform.Clear();
                _platformVelocity = Vector3.zero;
                _groundedGraceSteps = 0;
                if (isTeleport)
                {
                    // ジャンプ予約と速度差し替えの取り消しは Teleport の呼び出し側で
                    // 済んでいる。ここで消すと、テレポートの後に予約された分まで
                    // 消えてしまうため、ここでは速度を止めるだけにする。
                    _velocity = Vector3.zero;
                    SetGround(ProbeGround(GroundProbe.ProbeDistance));
                    SetGrounded(Ground.Found && Ground.IsWalkable);
                }
            }

            if (_hasQueuedYaw)
            {
                _hasQueuedYaw = false;
                _yaw = _queuedYaw;
            }

            // フックへ渡す「ステップに入った時点」の接地と地面はここで確定する。
            // 位置の直接変更の直後なのでテレポート先の状態であり、探知で
            // 更新される前の値が、ステップ終了のフックまで一貫して見える。
            _stepEnteringGrounded = IsGrounded;
            _stepEnteringGround = Ground;

            // (1-2) アビリティのステップ開始フック。位置の直接変更の後なので、
            // 姿勢を変える予約は移った先の姿勢で判定できる。
            var stepStartStep = CreateStep(dt, desiredDirection, false);
            InvokeStepStartHooks(in stepStartStep);

            // (2) 動く床の運搬。接地している台の姿勢変化ぶん、位置と向きを先に進める。
            // 運搬そのものも衝突スライドを通し、台が壁や天井へ押し込まないようにする。
            if (IsGrounded && GroundConstraintEnabled && _platform.HasPlatform)
            {
                var carried = _platform.Carry(_currentPosition, dt, out var platformYawDelta);
                var carryDelta = carried - _currentPosition;
                if (carryDelta.sqrMagnitude > 0f)
                {
                    _hits.Clear();
                    _currentPosition = MovementSolver.SlideMove(
                        Backend,
                        _currentPosition,
                        carryDelta,
                        _currentHeight,
                        _settings,
                        _hits,
                        false,
                        false
                    );
                }

                _yaw += platformYawDelta;
                _platformVelocity = _platform.PointVelocity;
            }

            // (3) 速度を決めるアビリティを選ぶ。
            var owner = ResolveVelocityOwner();
            var locomotionOwned = owner is LocomotionAbility;

            // (4) 速度の差し替えが予約されている間は、その速度をそのまま使う。
            // 外力の予約もこのステップでは捨てる。
            var overrideActive = false;
            if (_hasVelocityOverride)
            {
                _hasVelocityOverride = false;
                overrideActive = true;
                _velocity = _velocityOverride;
                _forceAccumulator = Vector3.zero;
                _impulseAccumulator = Vector3.zero;
                if (_velocity.y > 0f)
                {
                    _jumpAscending = true;
                    if (_overrideSetsLeftByJump)
                    {
                        InvokeImpulseDepartureHooks();
                    }
                }
            }

            var fromStick = false;

            // (5) 速度の決定。所有者がいれば委ね、いなければ速度はそのまま通す
            // （差し替えがあればそれが残る）。
            if (owner != null)
            {
                var velocityStep = CreateStep(
                    dt,
                    desiredDirection,
                    locomotionOwned,
                    overrideActive
                );
                var abilityVelocity = owner.ComputeVelocity(in velocityStep);
                _velocity = abilityVelocity.Value;
                fromStick = abilityVelocity.FromGroundStick;
            }

            // (5-2) 外力の速度変化を足す。差し替えが消費されたステップでは足さない。
            // 接地中に上向きが来たら、通常移動が担うステップでは張り付きに
            // 打ち消されないよう鉛直だけ差し替える。上昇が残ればジャンプと
            // 同じく接地の即時再判定を抑える。
            if (!overrideActive)
            {
                var deltaVelocity = ConsumeForceDelta(dt);
                if (deltaVelocity != Vector3.zero)
                {
                    if (locomotionOwned && IsGrounded && deltaVelocity.y > 0f)
                    {
                        _velocity = new Vector3(
                            _velocity.x + deltaVelocity.x,
                            deltaVelocity.y,
                            _velocity.z + deltaVelocity.z
                        );
                        fromStick = false;
                    }
                    else
                    {
                        _velocity += deltaVelocity;
                    }

                    if (_velocity.y > 0f)
                    {
                        _jumpAscending = true;
                        InvokeImpulseDepartureHooks();
                    }
                }
            }

            // (6) 衝突スライドで移動する。
            // 張り付きは移動ではなく接地の維持なので、スライドには渡さない。
            // 斜面で投影されると下り方向の力に化けてしまうためで、
            // 下向きの追従は段差下りの吸着が担う。
            _hits.Clear();
            var displacement = _velocity * dt;
            if (fromStick)
            {
                displacement.y = 0f;
            }

            // ルートモーションは速度ではなく変位として足す（張り付きの打ち消しは
            // 速度ぶんにだけ効く）。溜まった分はこのステップで使い切る。
            displacement += _rootMotionDelta;
            _rootMotionDelta = Vector3.zero;

            // アビリティの変位も同じ列に足す。
            var displacementStep = CreateStep(
                dt,
                desiredDirection,
                locomotionOwned,
                overrideActive
            );
            AccumulateAbilityDisplacement(in displacementStep, ref displacement);

            _currentPosition = MovementSolver.SlideMove(
                Backend,
                _currentPosition,
                displacement,
                _currentHeight,
                _settings,
                _hits,
                IsGrounded,
                IsGrounded && GroundConstraintEnabled
            );

            // (6-2) ぶつかった相手を押す。投影前の速度で計算する。
            // 解像は皮膚の手前で止まるため、衝突コールバックではなくヒットから駆動する。
            // 接触で速度が投影され続けると押しの元が育たないため、
            // 希望速度の方が大きい場合はそちらを使う（押された側がさらに押す連鎖も保てる）。
            var currentPlanar = new Vector3(_velocity.x, 0f, _velocity.z);
            var pushSource = _velocity;
            if (owner is LocomotionAbility locomotionOwner)
            {
                var desiredVelocity = locomotionOwner.LastDesiredVelocity;
                if (desiredVelocity.sqrMagnitude > currentPlanar.sqrMagnitude)
                {
                    pushSource = desiredVelocity;
                }
            }
            ApplyPushes(pushSource);

            // 着地の衝撃はここで控える。次の投影で鉛直速度が消えてしまうため。
            _impactVelocityY = _velocity.y;

            // (7) ぶつかった面に逆らう速度成分を落とす。天井に頭を打った上昇もこのステップで消える。
            // ただし制限を超える上向きの斜面は壁として扱い、水平成分だけを落とす。
            // 全面投影すると水平速度が上向きに化けて、登れてしまうため。
            foreach (var hit in _hits)
            {
                if (fromStick)
                {
                    // 張り付きの鉛直成分は投影に混ぜない。水平成分だけを面に沿わせ、
                    // 斜面で静止していても速度が下り方向へ化けないようにする。
                    var planarOnly = new Vector3(_velocity.x, 0f, _velocity.z);
                    if (Vector3.Dot(planarOnly, hit.Normal) < 0f)
                    {
                        var projectedPlanarOnly = Vector3.ProjectOnPlane(planarOnly, hit.Normal);
                        _velocity = new Vector3(
                            projectedPlanarOnly.x,
                            _velocity.y,
                            projectedPlanarOnly.z
                        );
                    }

                    continue;
                }

                if (Vector3.Dot(_velocity, hit.Normal) >= 0f)
                {
                    continue;
                }

                var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
                var planarSpeed = new Vector3(_velocity.x, 0f, _velocity.z).magnitude;
                if (
                    hit.Normal.y > 0f
                    && slopeDegrees > hit.Surface.GetSlopeLimitDegrees(_settings)
                    && planarSpeed > Mathf.Abs(_velocity.y)
                )
                {
                    var horizontalNormal = new Vector3(hit.Normal.x, 0f, hit.Normal.z).normalized;
                    var projectedPlanar = Vector3.ProjectOnPlane(
                        new Vector3(_velocity.x, 0f, _velocity.z),
                        horizontalNormal
                    );
                    _velocity = new Vector3(projectedPlanar.x, _velocity.y, projectedPlanar.z);
                }
                else
                {
                    _velocity = Vector3.ProjectOnPlane(_velocity, hit.Normal);
                }
            }

            // (8) 新しい姿勢で接地を探査する。
            // ジャンプで上昇している間は、探査が床を拾っても接地扱いにしない
            // （接地の張り付き速度で上昇が打ち消されてしまうため）。
            if (_velocity.y <= 0f)
            {
                _jumpAscending = false;
            }

            var wasGroundedBeforeProbe = IsGrounded;
            SetGround(ProbeGround(GroundProbe.ProbeDistance));
            var grounded = Ground.Found && Ground.IsWalkable;
            if (_jumpAscending && _velocity.y > 0f)
            {
                grounded = false;
            }

            // 段差を転がり落ちる一瞬だけ探査が地面を見失う。落下速度が小さい
            // 間は接地を少しだけ保持し、吸着が働く余地を残す。本格的な落下
            // （速度が大きい）では猶予を使わない。
            if (grounded)
            {
                _groundedGraceSteps = 0;
            }
            else if (
                IsGrounded
                && !_jumpAscending
                && _velocity.y >= -GroundedGraceMaxFallSpeed
                && _groundedGraceSteps < GroundedGraceMaxSteps
            )
            {
                _groundedGraceSteps++;
                grounded = true;
            }

            // 拘束を止めている間は、探査の結果によらず接地として扱わない。
            // 探査自体は行い、Ground は最新の状態に保つ。
            if (!GroundConstraintEnabled)
            {
                grounded = false;
            }

            SetGrounded(grounded);

            // 着地の通知はここでだけ出す。SetGrounded の中では出さないので、
            // 開始時の接地やテレポートでの接地は通知されない。
            if (!wasGroundedBeforeProbe && grounded && _impactVelocityY < 0f)
            {
                _landedSubject.OnNext(new LandingInfo(-_impactVelocityY, Ground));
            }

            // 台の追跡を更新する。次ステップの運搬と、離脱時の速度継承に使う。
            if (grounded && Ground.Surface?.Platform != null)
            {
                _platform.Track(Ground.Surface.Platform);
            }
            else
            {
                _platform.Clear();
                if (grounded)
                {
                    _platformVelocity = Vector3.zero;
                }
            }

            // 動的な台の上に接地している間は、質量ぶんの荷重を下向きにかけ続ける。
            if (grounded && Ground.Surface != null && Ground.Surface.HasDynamicBody)
            {
                Ground.Surface.ApplyForce(
                    Vector3.down * (_settings.Mass * Mathf.Abs(_settings.Gravity))
                );
            }

            // (8-2) アビリティのステップ終了フック。
            var stepEndStep = CreateStep(dt, desiredDirection, locomotionOwned, overrideActive);
            InvokeStepEndHooks(in stepEndStep);

            // (9) 移動方向へ向き直る。ルートモーションのヨーが来たステップでは、
            // 自動の向き直しよりそちらを優先する。
            if (_rootMotionHasYaw)
            {
                _yaw += _rootMotionYaw;
                _rootMotionYaw = 0f;
                _rootMotionHasYaw = false;
            }
            else
            {
                var planarVelocity = new Vector3(_velocity.x, 0f, _velocity.z);
                if (planarVelocity.magnitude > FacingMinSpeed)
                {
                    var targetYaw = Mathf.Atan2(planarVelocity.x, planarVelocity.z) * Mathf.Rad2Deg;
                    _yaw = Mathf.MoveTowardsAngle(
                        _yaw,
                        targetYaw,
                        _settings.RotationRateDegrees * dt
                    );
                }
            }

            // (10) 物理へはここで1回だけ適用する。
            _body.MovePosition(_currentPosition);
            _body.MoveRotation(Quaternion.Euler(0f, _yaw, 0f));
            Backend.UpdatePresence(_currentPosition, _currentHeight);
        }

        // 予約された力と力積を、このステップの速度変化として取り出す。
        private Vector3 ConsumeForceDelta(float dt)
        {
            var deltaVelocity =
                _forceAccumulator / _settings.Mass * dt + _impulseAccumulator / _settings.Mass;
            _forceAccumulator = Vector3.zero;
            _impulseAccumulator = Vector3.zero;
            return deltaVelocity;
        }

        // 立った姿勢のカプセルが、シミュレーション上の位置から見て
        // 何とも重ならないかを返す。重なるなら立ち上がれない。
        internal bool HasStandingHeadroom()
        {
            var center =
                _currentPosition
                + Vector3.up * ((_settings.Height - _settings.Crouch.CrouchHeight) * 0.5f);
            var halfSegment = _settings.Height * 0.5f - _settings.Radius;
            var overlaps = Backend.OverlapCapsule(
                center + Vector3.up * halfSegment,
                center - Vector3.up * halfSegment,
                _settings.Radius - OverlapShrink,
                _settings,
                _overlapBuffer
            );
            return overlaps == 0;
        }

        private void ApplyPushes(Vector3 preProjectionVelocity)
        {
            foreach (var hit in _hits)
            {
                var surface = hit.Surface;
                if (surface == null || Vector3.Dot(preProjectionVelocity, hit.Normal) >= 0f)
                {
                    continue;
                }

                // 地面として踏んでいる面は押さない（荷重は別系統でかける）。
                if (hit.Normal.y > GroundNormalThreshold)
                {
                    continue;
                }

                var otherMotor = surface.OtherMotor;
                if (otherMotor != null && otherMotor != this)
                {
                    otherMotor.ReceivePush(
                        PhysicsPusher.DeltaVelocityForPush(
                            preProjectionVelocity,
                            _settings.Mass,
                            otherMotor.Settings.Mass
                        )
                    );
                    continue;
                }

                if (!surface.HasDynamicBody)
                {
                    continue;
                }

                var pushDelta = PhysicsPusher.DeltaVelocityForPush(
                    preProjectionVelocity,
                    _settings.Mass,
                    surface.BodyMass
                );
                var pushSpeed = pushDelta.magnitude;
                if (pushSpeed <= 0f)
                {
                    continue;
                }

                // 接触点の速度が押し速度に達するまでだけインパルスで引き上げる。追い越させない。
                var direction = pushDelta / pushSpeed;
                var currentAlong = Vector3.Dot(surface.GetPointVelocity(hit.Point), direction);
                if (currentAlong < pushSpeed)
                {
                    surface.ApplyImpulseAtPoint(
                        direction * ((pushSpeed - currentAlong) * surface.BodyMass),
                        hit.Point
                    );
                }
            }
        }

        private void SetGrounded(bool value)
        {
            if (IsGrounded == value)
            {
                return;
            }

            if (IsGrounded && !value)
            {
                // 台から離れる瞬間、その点における台の速度を引き継ぐ。
                _velocity += _platformVelocity;
                _platformVelocity = Vector3.zero;
            }

            IsGrounded = value;
            _groundedSource.Value = value;
            if (value)
            {
                _jumpAscending = false;
            }

            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (ability.IsEnabled)
                {
                    ability.OnGroundedChanged(value);
                }
            }
        }
    }
}
