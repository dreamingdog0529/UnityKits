using System;
using System.Collections.Generic;
using R3;
using UnityEngine;

namespace UnityKits.Movement
{
    public sealed class CharacterMotor : MonoBehaviour
    {
        private const float GroundedGraceMaxFallSpeed = 2.5f;
        private const int GroundedGraceMaxSteps = 2;

        private const float FacingMinSpeed = 0.1f;

        private const float GroundNormalThreshold = 0.5f;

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

        internal IMovementBackend Backend => _backend ??= MovementBackendFactory.Create(this);

        internal ISet<Collider> IgnoredColliders => _ignoredColliders;

        internal CapsuleCollider Capsule => _capsule;
        internal Rigidbody Body => _body;

        public bool IsGrounded { get; private set; }

        public bool WasGrounded { get; private set; }

        public ReadOnlyReactiveProperty<bool> IsGroundedState => _groundedState;

        public Observable<LandingInfo> Landed => _landedSubject;

        public ReadOnlyReactiveProperty<GroundInfo> GroundState => _groundState;
        public Vector3 Velocity => _velocity;
        public Transform ReferenceFrame { get; set; }
        public GroundInfo Ground { get; private set; }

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

        public void Crouch()
        {
            GetEnabledCrouchAbility()?.Crouch();
        }

        public void UnCrouch()
        {
            GetEnabledCrouchAbility()?.UnCrouch();
        }

        private CrouchAbility GetEnabledCrouchAbility()
        {
            var crouch = GetAbility<CrouchAbility>();
            return crouch != null && crouch.IsEnabled ? crouch : null;
        }

        internal void ApplyCapsuleHeight(float height)
        {
            _currentPosition.y += (height - _currentHeight) * 0.5f;
            _currentHeight = height;
            _capsule.height = height;

            Backend.UpdatePresence(_currentPosition, _currentHeight);
        }

        public IReadOnlyList<MovementAbility> Abilities => _abilities;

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

        private AbilityStep CreateStep(float deltaTime, Vector3 desiredDirection, bool locomotionOwnedVelocity, bool velocityOverrideActive = false)
        {
            return new AbilityStep(deltaTime, _input, desiredDirection, _velocity, _currentPosition, _stepEnteringGrounded, WasGrounded, _stepEnteringGround, _settings, velocityOverrideActive, locomotionOwnedVelocity);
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

        // テレポートの知らせは有効かどうかに関わらず全アビリティへ届ける。無効の間に残った予約を再有効化したときに発火させないため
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

        public void ApplyRootMotion(Vector3 deltaPosition, float deltaYawDegrees)
        {
            _rootMotionDelta += deltaPosition;
            _rootMotionYaw += deltaYawDegrees;
            if (deltaYawDegrees != 0f)
            {
                _rootMotionHasYaw = true;
            }
        }

        public void Move(Vector2 input)
        {
            _input = Vector2.ClampMagnitude(input, 1f);
        }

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

        public void Jump()
        {
            if (!(ResolveVelocityOwner() is LocomotionAbility))
            {
                return;
            }

            GetEnabledJumpAbility()?.PressJump();
        }

        public void AddForce(Vector3 force)
        {
            _forceAccumulator += force;
        }

        public void AddImpulse(Vector3 impulse)
        {
            _impulseAccumulator += impulse;
        }

        public void AddExplosionForce(float force, Vector3 origin, float radius)
        {
            _impulseAccumulator += MotorMath.ExplosionDeltaVelocity(_currentPosition, origin, force, radius, _settings.Mass) * _settings.Mass;
        }

        public void Launch(Vector3 velocity)
        {
            _velocityOverride = velocity;
            _hasVelocityOverride = true;
            _overrideSetsLeftByJump = true;
        }

        public void SetVelocity(Vector3 velocity)
        {
            _velocityOverride = velocity;
            _hasVelocityOverride = true;
            _overrideSetsLeftByJump = false;
        }

        public void SetPosition(Vector3 position)
        {
            _queuedPosition = position;
            _hasQueuedPosition = true;
            _queuedPositionIsTeleport = false;
        }

        public void Teleport(Vector3 position)
        {
            InvokeTeleportedHooks();
            _hasVelocityOverride = false;
            _queuedPosition = position;
            _hasQueuedPosition = true;
            _queuedPositionIsTeleport = true;
        }

        public void SetRotation(Quaternion rotation)
        {
            _queuedYaw = rotation.eulerAngles.y;
            _hasQueuedYaw = true;
        }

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

        public bool GroundConstraintEnabled { get; private set; } = true;

        public void PauseGroundConstraint()
        {
            GroundConstraintEnabled = false;
        }

        public void ResumeGroundConstraint()
        {
            GroundConstraintEnabled = true;
        }

        public void ClearGround()
        {
            _platform.Clear();
            _platformVelocity = Vector3.zero;
            _groundedGraceSteps = 0;
            SetGround(GroundInfo.None);
            SetGrounded(false);
        }

        public void StopJumping()
        {
            if (!(ResolveVelocityOwner() is LocomotionAbility))
            {
                return;
            }

            GetEnabledJumpAbility()?.ReleaseJump();
        }

        private JumpAbility GetEnabledJumpAbility()
        {
            var jump = GetAbility<JumpAbility>();
            return jump != null && jump.IsEnabled ? jump : null;
        }

        internal void SetVerticalVelocity(float y)
        {
            _velocity = new Vector3(_velocity.x, y, _velocity.z);
        }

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

#pragma warning disable UNT0039 // Rigidbody と CapsuleCollider は、無ければ追加する get-or-add が設計のため RequireComponent は使わない
            _body = GetComponent<Rigidbody>();
            if (_body == null)
            {
                _body = gameObject.AddComponent<Rigidbody>();
            }
#pragma warning restore UNT0039
            _body.isKinematic = true;
            _body.useGravity = false;
            _body.freezeRotation = true;
            _body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            _body.interpolation = RigidbodyInterpolation.None;

#pragma warning disable UNT0039 // Rigidbody と CapsuleCollider は、無ければ追加する get-or-add が設計のため RequireComponent は使わない
            _capsule = GetComponent<CapsuleCollider>();
            if (_capsule == null)
            {
                _capsule = gameObject.AddComponent<CapsuleCollider>();
            }
#pragma warning restore UNT0039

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
            SetGround(ProbeGround(GroundProbe.ProbeDistance));
            SetGrounded(Ground.Found && Ground.IsWalkable);
            WasGrounded = IsGrounded;
        }

        private void OnDestroy()
        {
            DetachPresence();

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

        // Ground と GroundState をずらさないよう、代入は必ずここを通す
        private void SetGround(GroundInfo info)
        {
            Ground = info;
            _groundSource.Value = info;
        }

        private GroundInfo ProbeGround(float probeDistance)
        {
            return GroundProbe.Probe(Backend, _currentPosition, _settings.Radius, _currentHeight, probeDistance, _settings);
        }

        private void FixedUpdate()
        {
            var dt = Time.fixedDeltaTime;
            WasGrounded = IsGrounded;

            // 基準フレームの回転と希望方向はステップの先頭で一度だけ求め、すべてのフックで同じ値を使う。入力だけから決まる純粋な計算であるため
            var frameRotation = ReferenceFrame != null ? Quaternion.Euler(0f, ReferenceFrame.eulerAngles.y, 0f) : Quaternion.identity;
            var desiredDirection = frameRotation * new Vector3(_input.x, 0f, _input.y);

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
                    // ジャンプ予約と速度差し替えの取り消しは Teleport の呼び出し側で済ませる。ここで消すと、テレポートの後に予約された分まで消えてしまうため、ここでは速度を止めるだけにする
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

            _stepEnteringGrounded = IsGrounded;
            _stepEnteringGround = Ground;

            var stepStartStep = CreateStep(dt, desiredDirection, false);
            InvokeStepStartHooks(in stepStartStep);

            if (IsGrounded && GroundConstraintEnabled && _platform.HasPlatform)
            {
                var carried = _platform.Carry(_currentPosition, dt, out var platformYawDelta);
                var carryDelta = carried - _currentPosition;
                if (carryDelta.sqrMagnitude > 0f)
                {
                    _hits.Clear();
                    _currentPosition = MovementSolver.SlideMove(Backend, _currentPosition, carryDelta, _currentHeight, _settings, _hits, false, false);
                }

                _yaw += platformYawDelta;
                _platformVelocity = _platform.PointVelocity;
            }

            var owner = ResolveVelocityOwner();
            var locomotionOwned = owner is LocomotionAbility;

            // 速度の差し替えが予約されている間はその速度をそのまま使う。外力の予約もこのステップでは捨てる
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

            if (owner != null)
            {
                var velocityStep = CreateStep(dt, desiredDirection, locomotionOwned, overrideActive);
                var abilityVelocity = owner.ComputeVelocity(in velocityStep);
                _velocity = abilityVelocity.Value;
                fromStick = abilityVelocity.FromGroundStick;
            }

            if (!overrideActive)
            {
                var deltaVelocity = ConsumeForceDelta(dt);
                if (deltaVelocity != Vector3.zero)
                {
                    if (locomotionOwned && IsGrounded && deltaVelocity.y > 0f)
                    {
                        _velocity = new Vector3(_velocity.x + deltaVelocity.x, deltaVelocity.y, _velocity.z + deltaVelocity.z);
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

            // 張り付きは移動ではなく接地の維持であるため、スライドには渡さない。斜面で投影されると下り方向の力に化けてしまうため
            _hits.Clear();
            var displacement = _velocity * dt;
            if (fromStick)
            {
                displacement.y = 0f;
            }

            // ルートモーションは速度ではなく変位として足す。張り付きの打ち消しは速度ぶんにだけ効くため
            displacement += _rootMotionDelta;
            _rootMotionDelta = Vector3.zero;

            var displacementStep = CreateStep(dt, desiredDirection, locomotionOwned, overrideActive);
            AccumulateAbilityDisplacement(in displacementStep, ref displacement);

            _currentPosition = MovementSolver.SlideMove(Backend, _currentPosition, displacement, _currentHeight, _settings, _hits, IsGrounded, IsGrounded && GroundConstraintEnabled);

            // 押しは衝突コールバックではなくヒットから駆動する。解像は皮膚の手前で止まるため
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

            // 着地の衝撃は投影の前に控える。次の投影で鉛直速度が消えてしまうため
            _impactVelocityY = _velocity.y;

            foreach (var hit in _hits)
            {
                if (fromStick)
                {
                    // 張り付きの鉛直成分は投影に混ぜない。斜面で静止していても速度が下り方向へ化けないようにするため
                    var planarOnly = new Vector3(_velocity.x, 0f, _velocity.z);
                    if (Vector3.Dot(planarOnly, hit.Normal) < 0f)
                    {
                        var projectedPlanarOnly = Vector3.ProjectOnPlane(planarOnly, hit.Normal);
                        _velocity = new Vector3(projectedPlanarOnly.x, _velocity.y, projectedPlanarOnly.z);
                    }

                    continue;
                }

                if (Vector3.Dot(_velocity, hit.Normal) >= 0f)
                {
                    continue;
                }

                var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
                var planarSpeed = new Vector3(_velocity.x, 0f, _velocity.z).magnitude;
                if (hit.Normal.y > 0f && slopeDegrees > hit.Surface.GetSlopeLimitDegrees(_settings) && planarSpeed > Mathf.Abs(_velocity.y))
                {
                    var horizontalNormal = new Vector3(hit.Normal.x, 0f, hit.Normal.z).normalized;
                    var projectedPlanar = Vector3.ProjectOnPlane(new Vector3(_velocity.x, 0f, _velocity.z), horizontalNormal);
                    _velocity = new Vector3(projectedPlanar.x, _velocity.y, projectedPlanar.z);
                }
                else
                {
                    _velocity = Vector3.ProjectOnPlane(_velocity, hit.Normal);
                }
            }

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

            if (grounded)
            {
                _groundedGraceSteps = 0;
            }
            else if (IsGrounded && !_jumpAscending && _velocity.y >= -GroundedGraceMaxFallSpeed && _groundedGraceSteps < GroundedGraceMaxSteps)
            {
                _groundedGraceSteps++;
                grounded = true;
            }

            if (!GroundConstraintEnabled)
            {
                grounded = false;
            }

            SetGrounded(grounded);

            // 着地の通知はここでだけ出す。SetGrounded の中では出さないため、開始時の接地やテレポートでの接地は通知されない
            if (!wasGroundedBeforeProbe && grounded && _impactVelocityY < 0f)
            {
                _landedSubject.OnNext(new LandingInfo(-_impactVelocityY, Ground));
            }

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

            if (grounded && Ground.Surface != null && Ground.Surface.HasDynamicBody)
            {
                Ground.Surface.ApplyForce(Vector3.down * (_settings.Mass * Mathf.Abs(_settings.Gravity)));
            }

            var stepEndStep = CreateStep(dt, desiredDirection, locomotionOwned, overrideActive);
            InvokeStepEndHooks(in stepEndStep);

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
                    _yaw = Mathf.MoveTowardsAngle(_yaw, targetYaw, _settings.RotationRateDegrees * dt);
                }
            }

            _body.MovePosition(_currentPosition);
            _body.MoveRotation(Quaternion.Euler(0f, _yaw, 0f));
            Backend.UpdatePresence(_currentPosition, _currentHeight);
        }

        private Vector3 ConsumeForceDelta(float dt)
        {
            var deltaVelocity = _forceAccumulator / _settings.Mass * dt + _impulseAccumulator / _settings.Mass;
            _forceAccumulator = Vector3.zero;
            _impulseAccumulator = Vector3.zero;
            return deltaVelocity;
        }

        internal bool HasStandingHeadroom()
        {
            var center = _currentPosition + Vector3.up * ((_settings.Height - _settings.Crouch.CrouchHeight) * 0.5f);
            var halfSegment = _settings.Height * 0.5f - _settings.Radius;
            var overlaps = Backend.OverlapCapsule(center + Vector3.up * halfSegment, center - Vector3.up * halfSegment, _settings.Radius - OverlapShrink, _settings, _overlapBuffer);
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

                // 地面として踏んでいる面は押さない。荷重は別系統でかけるため
                if (hit.Normal.y > GroundNormalThreshold)
                {
                    continue;
                }

                var otherMotor = surface.OtherMotor;
                if (otherMotor != null && otherMotor != this)
                {
                    otherMotor.ReceivePush(PhysicsPusher.DeltaVelocityForPush(preProjectionVelocity, _settings.Mass, otherMotor.Settings.Mass));
                    continue;
                }

                if (!surface.HasDynamicBody)
                {
                    continue;
                }

                var pushDelta = PhysicsPusher.DeltaVelocityForPush(preProjectionVelocity, _settings.Mass, surface.BodyMass);
                var pushSpeed = pushDelta.magnitude;
                if (pushSpeed <= 0f)
                {
                    continue;
                }

                var direction = pushDelta / pushSpeed;
                var currentAlong = Vector3.Dot(surface.GetPointVelocity(hit.Point), direction);
                if (currentAlong < pushSpeed)
                {
                    surface.ApplyImpulseAtPoint(direction * ((pushSpeed - currentAlong) * surface.BodyMass), hit.Point);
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
