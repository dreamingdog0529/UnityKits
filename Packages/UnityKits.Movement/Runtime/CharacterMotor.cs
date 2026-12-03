using System;
using System.Collections.Generic;
using R3;
using UnityEngine;

namespace UnityKits.Movement
{
    public sealed class CharacterMotor : MonoBehaviour
    {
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
        private Vector3 VelocityValue
        {
            get => _velocitySource.Value;
            set => _velocitySource.Value = value;
        }
        private readonly List<MotorHit> _hits = new List<MotorHit>();
        private readonly ReactiveProperty<bool> _groundedSource = new ReactiveProperty<bool>(false);
        private ReadOnlyReactiveProperty<bool> _groundedState;
        private readonly ReactiveProperty<bool> _wasGroundedSource = new ReactiveProperty<bool>(false);
        private ReadOnlyReactiveProperty<bool> _wasGroundedState;
        private readonly ReactiveProperty<GroundInfo> _groundSource = new ReactiveProperty<GroundInfo>(GroundInfo.None);
        private ReadOnlyReactiveProperty<GroundInfo> _groundState;
        private readonly ReactiveProperty<Vector3> _velocitySource = new ReactiveProperty<Vector3>(Vector3.zero);
        private ReadOnlyReactiveProperty<Vector3> _velocityState;
        private readonly Subject<LandingInfo> _landedSubject = new Subject<LandingInfo>();
        private float _impactVelocityY;
        private readonly PlatformTracker _platform = new PlatformTracker();
        private Vector3 _platformVelocity;
        private bool _jumpAscending;
        private bool _stepEnteringGrounded;
        private GroundInfo _stepEnteringGround;
        private readonly MotorGrounding _grounding = new MotorGrounding();
        private readonly MotorForces _forces = new MotorForces();
        private readonly MotorPendingMotion _pendingMotion = new MotorPendingMotion();
        private readonly HashSet<Collider> _ignoredColliders = new HashSet<Collider>();
        private float _currentHeight;
        private readonly IMotorSurface[] _overlapBuffer = new IMotorSurface[OverlapBufferSize];
        private IMovementBackend _backend;
        private bool _presenceAttached;
        private readonly MotorAbilitySet _abilitySet = new MotorAbilitySet();
        private Vector3 _rootMotionDelta;
        private float _rootMotionYaw;
        private bool _rootMotionHasYaw;

        public MotorSettings Settings => _settings;

        internal IMovementBackend Backend => _backend ??= MovementBackendProvider.Create(this);

        internal ISet<Collider> IgnoredColliders => _ignoredColliders;

        internal CapsuleCollider Capsule => _capsule;
        internal Rigidbody Body => _body;

        public ReadOnlyReactiveProperty<bool> IsGrounded => _groundedState;

        public ReadOnlyReactiveProperty<bool> WasGrounded => _wasGroundedState;

        public ReadOnlyReactiveProperty<GroundInfo> Ground => _groundState;

        public ReadOnlyReactiveProperty<Vector3> Velocity => _velocityState;

        public Observable<LandingInfo> Landed => _landedSubject;

        public Transform ReferenceFrame { get; set; }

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

        public IReadOnlyList<MovementAbility> Abilities => _abilitySet.Abilities;

        public bool AddAbility(MovementAbility ability)
        {
            if (ability == null)
            {
                throw new ArgumentNullException(nameof(ability));
            }

            if (!_abilitySet.Add(ability))
            {
                return false;
            }

            ability.Motor = this;
            ability.OnAttach();
            return true;
        }

        public bool RemoveAbility(MovementAbility ability)
        {
            if (!_abilitySet.Remove(ability))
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
            return _abilitySet.Get<T>();
        }

        internal MovementAbility ResolveVelocityOwner()
        {
            return _abilitySet.ResolveVelocityOwner();
        }

        private AbilityStep CreateStep(float deltaTime, Vector3 desiredDirection, bool locomotionOwnedVelocity, bool velocityOverrideActive = false)
        {
            return new AbilityStep(deltaTime, desiredDirection, VelocityValue, _stepEnteringGrounded, _stepEnteringGround, _settings, velocityOverrideActive, locomotionOwnedVelocity);
        }

        private AbilityFrame CreateFrame(float deltaTime, bool locomotionOwnedVelocity, bool velocityOverrideActive = false)
        {
            return new AbilityFrame(deltaTime, VelocityValue, _currentPosition, _stepEnteringGrounded, _stepEnteringGround, _settings, velocityOverrideActive, locomotionOwnedVelocity);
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
            var planar = new Vector3(VelocityValue.x, 0f, VelocityValue.z);
            var along = Vector3.Dot(planar, direction);
            if (along < speed)
            {
                planar += direction * (speed - along);
                VelocityValue = new Vector3(planar.x, VelocityValue.y, planar.z);
            }
        }

        public void Jump()
        {
            GetJumpAbilityWhileLocomotionOwnsVelocity()?.PressJump();
        }

        public void AddForce(Vector3 force)
        {
            _forces.AddForce(force);
        }

        public void AddImpulse(Vector3 impulse)
        {
            _forces.AddImpulse(impulse);
        }

        public void AddExplosionForce(float force, Vector3 origin, float radius)
        {
            _forces.AddExplosionForce(force, origin, radius, _currentPosition, _settings.Mass);
        }

        public void Launch(Vector3 velocity)
        {
            _pendingMotion.SetVelocityOverride(velocity, true);
        }

        public void SetVelocity(Vector3 velocity)
        {
            _pendingMotion.SetVelocityOverride(velocity, false);
        }

        public void SetPosition(Vector3 position)
        {
            _pendingMotion.QueuePosition(position, false);
        }

        public void Teleport(Vector3 position)
        {
            _abilitySet.InvokeTeleported();
            _pendingMotion.ClearVelocityOverride();
            _pendingMotion.QueuePosition(position, true);
        }

        public void SetRotation(Quaternion rotation)
        {
            _pendingMotion.QueueYaw(rotation.eulerAngles.y);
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
                if (_groundSource.Value.Collider == other)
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

        public bool GroundConstraintEnabled => _grounding.ConstraintEnabled;

        public void PauseGroundConstraint()
        {
            _grounding.ConstraintEnabled = false;
        }

        public void ResumeGroundConstraint()
        {
            _grounding.ConstraintEnabled = true;
        }

        public void ClearGround()
        {
            _platform.Clear();
            _platformVelocity = Vector3.zero;
            _grounding.Reset();
            SetGround(GroundInfo.None);
            SetGrounded(false);
        }

        public void StopJumping()
        {
            GetJumpAbilityWhileLocomotionOwnsVelocity()?.ReleaseJump();
        }

        private JumpAbility GetJumpAbilityWhileLocomotionOwnsVelocity()
        {
            return ResolveVelocityOwner() is LocomotionAbility ? GetEnabledJumpAbility() : null;
        }

        private JumpAbility GetEnabledJumpAbility()
        {
            var jump = GetAbility<JumpAbility>();
            return jump != null && jump.IsEnabled ? jump : null;
        }

        internal void SetVerticalVelocity(float y)
        {
            VelocityValue = new Vector3(VelocityValue.x, y, VelocityValue.z);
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

            _groundedState = _groundedSource.ToReadOnlyReactiveProperty();
            _wasGroundedState = _wasGroundedSource.ToReadOnlyReactiveProperty();
            _groundState = _groundSource.ToReadOnlyReactiveProperty();
            _velocityState = _velocitySource.ToReadOnlyReactiveProperty();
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
            SetGrounded(_groundSource.Value.Found && _groundSource.Value.IsWalkable);
            _wasGroundedSource.Value = _groundedSource.Value;
        }

        private void OnDestroy()
        {
            DetachPresence();

            if (_abilitySet.Count > 0)
            {
                var snapshot = _abilitySet.Snapshot();
                for (var i = snapshot.Length - 1; i >= 0; i--)
                {
                    RemoveAbility(snapshot[i]);
                }
            }

            _groundedState?.Dispose();
            _groundedSource.Dispose();
            _wasGroundedState?.Dispose();
            _wasGroundedSource.Dispose();
            _groundState?.Dispose();
            _groundSource.Dispose();
            _velocityState?.Dispose();
            _velocitySource.Dispose();
            _landedSubject.Dispose();
        }

        private void SetGround(GroundInfo info)
        {
            _groundSource.Value = info;
        }

        private GroundInfo ProbeGround(float probeDistance)
        {
            return GroundProbe.Probe(Backend, _currentPosition, _settings.Radius, _currentHeight, probeDistance, _settings);
        }

        private void FixedUpdate()
        {
            var dt = Time.fixedDeltaTime;
            _wasGroundedSource.Value = _groundedSource.Value;

            // 基準フレームの回転と希望方向はステップの先頭で一度だけ求め、すべてのフックで同じ値を使う。入力だけから決まる純粋な計算であるため
            var frameRotation = ReferenceFrame != null ? Quaternion.Euler(0f, ReferenceFrame.eulerAngles.y, 0f) : Quaternion.identity;
            var desiredDirection = frameRotation * new Vector3(_input.x, 0f, _input.y);

            if (_pendingMotion.TryConsumePosition(out var queuedPosition, out var isTeleport))
            {
                _currentPosition = queuedPosition;
                Backend.UpdatePresence(_currentPosition, _currentHeight);
                _platform.Clear();
                _platformVelocity = Vector3.zero;
                _grounding.Reset();
                if (isTeleport)
                {
                    // ジャンプ予約と速度差し替えの取り消しは Teleport の呼び出し側で済ませる。ここで消すと、テレポートの後に予約された分まで消えてしまうため、ここでは速度を止めるだけにする
                    VelocityValue = Vector3.zero;
                    SetGround(ProbeGround(GroundProbe.ProbeDistance));
                    SetGrounded(_groundSource.Value.Found && _groundSource.Value.IsWalkable);
                }
            }

            if (_pendingMotion.TryConsumeYaw(out var queuedYaw))
            {
                _yaw = queuedYaw;
            }

            _stepEnteringGrounded = _groundedSource.Value;
            _stepEnteringGround = _groundSource.Value;

            var stepStartFrame = CreateFrame(dt, false);
            _abilitySet.InvokeStepStart(in stepStartFrame);

            if (_groundedSource.Value && GroundConstraintEnabled && _platform.HasPlatform)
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
            if (_pendingMotion.TryConsumeVelocityOverride(out var overrideVelocity, out var overrideSetsLeftByJump))
            {
                overrideActive = true;
                VelocityValue = overrideVelocity;
                _forces.Clear();
                if (VelocityValue.y > 0f)
                {
                    _jumpAscending = true;
                    if (overrideSetsLeftByJump)
                    {
                        _abilitySet.InvokeImpulseDeparture();
                    }
                }
            }

            var fromStick = false;

            if (owner != null)
            {
                var velocityStep = CreateStep(dt, desiredDirection, locomotionOwned, overrideActive);
                var abilityVelocity = owner.ComputeVelocity(in velocityStep);
                VelocityValue = abilityVelocity.Value;
                fromStick = abilityVelocity.FromGroundStick;
            }

            if (!overrideActive)
            {
                var deltaVelocity = _forces.ConsumeDelta(dt, _settings.Mass);
                if (deltaVelocity != Vector3.zero)
                {
                    if (locomotionOwned && _groundedSource.Value && deltaVelocity.y > 0f)
                    {
                        VelocityValue = new Vector3(VelocityValue.x + deltaVelocity.x, deltaVelocity.y, VelocityValue.z + deltaVelocity.z);
                        fromStick = false;
                    }
                    else
                    {
                        VelocityValue += deltaVelocity;
                    }

                    if (VelocityValue.y > 0f)
                    {
                        _jumpAscending = true;
                        _abilitySet.InvokeImpulseDeparture();
                    }
                }
            }

            // 張り付きは移動ではなく接地の維持であるため、スライドには渡さない。斜面で投影されると下り方向の力に化けてしまうため
            _hits.Clear();
            var displacement = VelocityValue * dt;
            if (fromStick)
            {
                displacement.y = 0f;
            }

            // ルートモーションは速度ではなく変位として足す。張り付きの打ち消しは速度ぶんにだけ効くため
            displacement += _rootMotionDelta;
            _rootMotionDelta = Vector3.zero;

            var displacementFrame = CreateFrame(dt, locomotionOwned, overrideActive);
            _abilitySet.AccumulateDisplacement(in displacementFrame, ref displacement);

            _currentPosition = MovementSolver.SlideMove(Backend, _currentPosition, displacement, _currentHeight, _settings, _hits, _groundedSource.Value, _groundedSource.Value && GroundConstraintEnabled);

            // 押しは衝突コールバックではなくヒットから駆動する。解像は皮膚の手前で止まるため
            var currentPlanar = new Vector3(VelocityValue.x, 0f, VelocityValue.z);
            var pushSource = VelocityValue;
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
            _impactVelocityY = VelocityValue.y;

            foreach (var hit in _hits)
            {
                if (fromStick)
                {
                    // 張り付きの鉛直成分は投影に混ぜない。斜面で静止していても速度が下り方向へ化けないようにするため
                    var planarOnly = new Vector3(VelocityValue.x, 0f, VelocityValue.z);
                    if (Vector3.Dot(planarOnly, hit.Normal) < 0f)
                    {
                        var projectedPlanarOnly = Vector3.ProjectOnPlane(planarOnly, hit.Normal);
                        VelocityValue = new Vector3(projectedPlanarOnly.x, VelocityValue.y, projectedPlanarOnly.z);
                    }

                    continue;
                }

                if (Vector3.Dot(VelocityValue, hit.Normal) >= 0f)
                {
                    continue;
                }

                var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
                var planarSpeed = new Vector3(VelocityValue.x, 0f, VelocityValue.z).magnitude;
                if (hit.Normal.y > 0f && slopeDegrees > hit.Surface.GetSlopeLimitDegrees(_settings) && planarSpeed > Mathf.Abs(VelocityValue.y))
                {
                    var horizontalNormal = new Vector3(hit.Normal.x, 0f, hit.Normal.z).normalized;
                    var projectedPlanar = Vector3.ProjectOnPlane(new Vector3(VelocityValue.x, 0f, VelocityValue.z), horizontalNormal);
                    VelocityValue = new Vector3(projectedPlanar.x, VelocityValue.y, projectedPlanar.z);
                }
                else
                {
                    VelocityValue = Vector3.ProjectOnPlane(VelocityValue, hit.Normal);
                }
            }

            if (VelocityValue.y <= 0f)
            {
                _jumpAscending = false;
            }

            var wasGroundedBeforeProbe = _groundedSource.Value;
            SetGround(ProbeGround(GroundProbe.ProbeDistance));
            var grounded = _groundSource.Value.Found && _groundSource.Value.IsWalkable;
            if (_jumpAscending && VelocityValue.y > 0f)
            {
                grounded = false;
            }

            grounded = _grounding.Decide(grounded, _groundedSource.Value, _jumpAscending, VelocityValue.y);

            if (!GroundConstraintEnabled)
            {
                grounded = false;
            }

            SetGrounded(grounded);

            // 着地の通知はここでだけ出す。SetGrounded の中では出さないため、開始時の接地やテレポートでの接地は通知されない
            if (!wasGroundedBeforeProbe && grounded && _impactVelocityY < 0f)
            {
                _landedSubject.OnNext(new LandingInfo(-_impactVelocityY, _groundSource.Value));
            }

            if (grounded && _groundSource.Value.Surface?.Platform != null)
            {
                _platform.Track(_groundSource.Value.Surface.Platform);
            }
            else
            {
                _platform.Clear();
                if (grounded)
                {
                    _platformVelocity = Vector3.zero;
                }
            }

            if (grounded && _groundSource.Value.Surface != null && _groundSource.Value.Surface.HasDynamicBody)
            {
                _groundSource.Value.Surface.ApplyForce(Vector3.down * (_settings.Mass * Mathf.Abs(_settings.Gravity)));
            }

            var stepEndFrame = CreateFrame(dt, locomotionOwned, overrideActive);
            _abilitySet.InvokeStepEnd(in stepEndFrame);

            if (_rootMotionHasYaw)
            {
                _yaw += _rootMotionYaw;
                _rootMotionYaw = 0f;
                _rootMotionHasYaw = false;
            }
            else
            {
                var planarVelocity = new Vector3(VelocityValue.x, 0f, VelocityValue.z);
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
            if (_groundedSource.Value == value)
            {
                return;
            }

            if (_groundedSource.Value && !value)
            {
                VelocityValue += _platformVelocity;
                _platformVelocity = Vector3.zero;
            }

            _groundedSource.Value = value;
            if (value)
            {
                _jumpAscending = false;
            }

            _abilitySet.NotifyGroundedChanged(value);
        }
    }
}
