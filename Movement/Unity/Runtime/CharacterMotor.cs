using System;
using System.Collections.Generic;
using R3;
using UnityEngine;
using UnityKits.Movement.Physics;

namespace UnityKits.Movement
{
    public sealed class CharacterMotor : MonoBehaviour
    {
        private const float FacingMinSpeed = 0.1f;
        private const float GroundNormalThreshold = 0.5f;
        private const float OverlapShrink = 0.02f;
        private const int OverlapBufferSize = 8;
        private const int HitListInitialCapacity = 16;

        [SerializeField]
        private MotorSettings _settings = new MotorSettings();

        private readonly GroundProbe _groundProbe = new GroundProbe();
        private readonly MovementSolver _solver;
        private readonly List<MovementHit> _hits = new List<MovementHit>(HitListInitialCapacity);
        private readonly MovementSurface[] _overlapBuffer = new MovementSurface[OverlapBufferSize];
        private readonly PlatformTracker _platform = new PlatformTracker();
        private readonly MotorGrounding _grounding = new MotorGrounding();
        private readonly MotorForces _forces = new MotorForces();
        private readonly MotorPendingMotion _pendingMotion = new MotorPendingMotion();
        private readonly JumpController _jump = new JumpController();
        private readonly CrouchController _crouch = new CrouchController();
        private readonly HashSet<GameObject> _ignoredObjects = new HashSet<GameObject>();
        private readonly MotorAbilitySet _abilitySet = new MotorAbilitySet();

        private Vector3 _currentPosition;
        private float _yaw;
        private float _currentHeight;
        private Vector3 _velocity;
        private bool _isGrounded;
        private GroundInfo _ground = GroundInfo.None;
        private Vector2 _input;
        private Vector3 _worldInput;
        private bool _useWorldInput;
        private float _impactVelocityY;
        private Vector3 _platformVelocity;
        private bool _jumpAscending;
        private Vector3 _rootMotionDelta;
        private float _rootMotionYaw;
        private bool _rootMotionHasYaw;

        private readonly MovementPhysics _physics;
        private Rigidbody _body;
        private CapsuleCollider _capsule;
        private bool _presenceAttached;
        private bool _initialized;

        private Subject<bool> _groundedChanged;
        private Subject<bool> _crouchingChanged;
        private Subject<int> _remainingJumpsChanged;
        private Subject<LandingInfo> _landed;

        public CharacterMotor()
        {
            _physics = new MovementPhysics(this);
            _solver = new MovementSolver(_groundProbe);
        }

        public MotorSettings Settings => _settings;

        public Transform ReferenceFrame { get; set; }

        public bool GroundConstraintEnabled
        {
            get => _grounding.ConstraintEnabled;
            set => _grounding.ConstraintEnabled = value;
        }

        public bool IsGrounded => _isGrounded;

        public bool IsCrouching => _crouch.IsCrouching;

        public int RemainingJumps => _jump.RemainingJumps;

        public Vector3 Velocity => _velocity;

        public Vector3 Position => _initialized ? _currentPosition : transform.position;

        public Quaternion Rotation => _initialized ? Quaternion.Euler(0f, _yaw, 0f) : transform.rotation;

        public GroundInfo Ground => _ground;

        public Observable<bool> GroundedChanged => _groundedChanged ??= new Subject<bool>();

        public Observable<bool> CrouchingChanged => _crouchingChanged ??= new Subject<bool>();

        public Observable<int> RemainingJumpsChanged => _remainingJumpsChanged ??= new Subject<int>();

        public Observable<LandingInfo> Landed => _landed ??= new Subject<LandingInfo>();

        public IReadOnlyList<MovementAbility> Abilities => _abilitySet.Abilities;

        internal CapsuleCollider PresenceCapsule => _capsule;

        public void Move(Vector2 input)
        {
            _useWorldInput = false;
            _input = Vector2.ClampMagnitude(input, 1f);
        }

        public void MoveWorld(Vector3 worldDirection)
        {
            _useWorldInput = true;
            var planar = new Vector3(worldDirection.x, 0f, worldDirection.z);
            _worldInput = Vector3.ClampMagnitude(planar, 1f);
        }

        public void Jump()
        {
            if (_abilitySet.Count > 0 && _abilitySet.ResolveVelocityOwner() != null)
            {
                return;
            }

            if (_jump.PressJump(_settings.Jump))
            {
                _remainingJumpsChanged?.OnNext(_jump.RemainingJumps);
            }
        }

        public void StopJumping()
        {
            if (_abilitySet.Count > 0 && _abilitySet.ResolveVelocityOwner() != null)
            {
                return;
            }

            _jump.ReleaseJump(_settings.Jump, ref _velocity);
        }

        public void SetCrouching(bool crouch)
        {
            _crouch.SetDesired(crouch);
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

        public void AddForce(Vector3 force, ForceMode mode = ForceMode.Force)
        {
            _forces.AddForce(force, mode);
        }

        public void AddExplosionForce(float force, Vector3 origin, float radius)
        {
            _forces.AddExplosionForce(force, origin, radius, Position, _settings.Mass);
        }

        public void SetVelocity(Vector3 velocity)
        {
            _pendingMotion.SetVelocityOverride(velocity);
        }

        public void SetPosition(Vector3 position)
        {
            _pendingMotion.QueuePosition(position, false);
        }

        public void SetRotation(Quaternion rotation)
        {
            _pendingMotion.QueueYaw(rotation.eulerAngles.y);
        }

        public void Teleport(Vector3 position)
        {
            _jump.CancelPending();
            _forces.Clear();
            _pendingMotion.ClearVelocityOverride();
            _abilitySet.InvokeTeleported();
            _pendingMotion.QueuePosition(position, true);
        }

        public void Teleport(Vector3 position, Quaternion rotation)
        {
            Teleport(position);
            _pendingMotion.QueueYaw(rotation.eulerAngles.y);
        }

        public void ForceUnground()
        {
            _platform.Clear();
            _platformVelocity = Vector3.zero;
            _grounding.Reset();
            _ground = GroundInfo.None;
            SetGrounded(false, ref _velocity);
        }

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
            ability.OnAttached();
            return true;
        }

        public bool RemoveAbility(MovementAbility ability)
        {
            if (!_abilitySet.Remove(ability))
            {
                return false;
            }

            ability.OnDetached();
            ability.Motor = null;
            return true;
        }

        public T GetAbility<T>()
            where T : MovementAbility
        {
            return _abilitySet.Get<T>();
        }

        public bool TryGetAbility<T>(out T ability)
            where T : MovementAbility
        {
            ability = _abilitySet.Get<T>();
            return ability != null;
        }

        public bool TryGetHeightAboveGround(float maxDistance, out float height)
        {
            if (maxDistance <= 0f)
            {
                height = 0f;
                return false;
            }

            var currentPosition = Position;
            var currentHeight = _initialized ? _currentHeight : _settings.Height;
            var info = _groundProbe.Probe(_physics, currentPosition, _settings.Radius, currentHeight, maxDistance, _settings);
            if (!info.Found)
            {
                height = 0f;
                return false;
            }

            height = currentPosition.y - currentHeight * 0.5f - info.Point.y;
            return true;
        }

        public void IgnoreCollision(GameObject target, bool ignore = true)
        {
            if (target == null)
            {
                return;
            }

            if (ignore)
            {
                _ignoredObjects.Add(target);
                if (_ground.GameObject == target)
                {
                    _platform.Clear();
                    _platformVelocity = Vector3.zero;
                }
            }
            else
            {
                _ignoredObjects.Remove(target);
            }
        }

        public bool IsIgnoringCollision(GameObject target)
        {
            return target != null && _ignoredObjects.Contains(target);
        }

        internal void ReceivePush(Vector3 delta)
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

        private void OnValidate()
        {
            if (_settings != null)
            {
                _settings.Validate();
            }
        }

        private void Awake()
        {
            if (_settings == null)
            {
                _settings = new MotorSettings();
            }

            _settings.Validate();
            _currentPosition = transform.position;
            _yaw = transform.eulerAngles.y;
            _currentHeight = _settings.Height;
            _jump.Reset(_settings.Jump.MaxJumps);
            _initialized = true;

            AttachPresence();
        }

        private void OnEnable()
        {
            if (_initialized)
            {
                AttachPresence();
            }
        }

        private void OnDisable()
        {
            DetachPresence();
        }

        private void Start()
        {
            _ground = ProbeGround(GroundProbe.ProbeDistance);
            SetGrounded(_ground.Found && _ground.IsWalkable, ref _velocity);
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

            _groundedChanged?.Dispose();
            _crouchingChanged?.Dispose();
            _remainingJumpsChanged?.Dispose();
            _landed?.Dispose();
        }

        private void AttachPresence()
        {
            if (_presenceAttached)
            {
                return;
            }

            var host = gameObject;
            if (host == null)
            {
                return;
            }

#pragma warning disable UNT0039 // Rigidbody と CapsuleCollider は、無ければ追加する get-or-add が設計のため RequireComponent は使わない
            if (_body == null)
            {
                _body = host.GetComponent<Rigidbody>();
                if (_body == null)
                {
                    _body = host.AddComponent<Rigidbody>();
                }
            }
#pragma warning restore UNT0039
            _body.isKinematic = true;
            _body.useGravity = false;
            _body.freezeRotation = true;
            _body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            _body.interpolation = RigidbodyInterpolation.None;

#pragma warning disable UNT0039 // Rigidbody と CapsuleCollider は、無ければ追加する get-or-add が設計のため RequireComponent は使わない
            if (_capsule == null)
            {
                _capsule = host.GetComponent<CapsuleCollider>();
                if (_capsule == null)
                {
                    _capsule = host.AddComponent<CapsuleCollider>();
                }
            }
#pragma warning restore UNT0039
            _capsule.radius = _settings.Radius;
            _capsule.height = _currentHeight;
            _capsule.center = Vector3.zero;
            _capsule.enabled = true;

            _presenceAttached = true;
        }

        private void DetachPresence()
        {
            if (!_presenceAttached)
            {
                return;
            }

            _presenceAttached = false;
            if (_capsule != null)
            {
                _capsule.enabled = false;
            }

            _physics.ClearSurfaces();
        }

        private void SyncPose(Vector3 position, Quaternion rotation, float height)
        {
            if (_capsule != null && _capsule.height != height)
            {
                _capsule.height = height;
            }

            if (_body != null)
            {
                _body.MovePosition(position);
                _body.MoveRotation(rotation);
            }
        }

        private void ApplyCapsuleHeight(float height)
        {
            _currentPosition.y += (height - _currentHeight) * 0.5f;
            _currentHeight = height;
            SyncPose(_currentPosition, Quaternion.Euler(0f, _yaw, 0f), _currentHeight);
        }

        private GroundInfo ProbeGround(float probeDistance)
        {
            return _groundProbe.Probe(_physics, _currentPosition, _settings.Radius, _currentHeight, probeDistance, _settings);
        }

        private void FixedUpdate()
        {
            Step(UnityEngine.Time.fixedDeltaTime);
        }

        internal void Step(float dt)
        {
            var stepVelocity = _velocity;

            // 希望方向はステップの先頭で一度だけ求め、全経路で同じ値を使う。入力と基準フレームだけから決まる純粋な計算であるため
            Vector3 desiredDirection;
            if (_useWorldInput)
            {
                desiredDirection = _worldInput;
            }
            else
            {
                var frameRotation = ReferenceFrame != null ? Quaternion.Euler(0f, ReferenceFrame.eulerAngles.y, 0f) : Quaternion.identity;
                desiredDirection = frameRotation * new Vector3(_input.x, 0f, _input.y);
            }

            if (_pendingMotion.TryConsumeYaw(out var queuedYaw))
            {
                _yaw = queuedYaw;
            }

            if (_pendingMotion.TryConsumePosition(out var queuedPosition, out var isTeleport))
            {
                _currentPosition = queuedPosition;
                SyncPose(_currentPosition, Quaternion.Euler(0f, _yaw, 0f), _currentHeight);
                _platform.Clear();
                _platformVelocity = Vector3.zero;
                _grounding.Reset();
                if (isTeleport)
                {
                    // ジャンプ予約と速度差し替えの取り消しは Teleport の呼び出し側で済ませる。ここで消すと、テレポートの後に予約された分まで消えてしまうため、ここでは速度を止めるだけにする
                    stepVelocity = Vector3.zero;
                    _velocity = Vector3.zero;
                    _ground = ProbeGround(GroundProbe.ProbeDistance);
                    SetGrounded(_ground.Found && _ground.IsWalkable, ref stepVelocity);
                }
            }

            UpdateCrouchStep();

            var enteringGrounded = _isGrounded;
            var enteringGround = _ground;

            if (_abilitySet.Count > 0)
            {
                var beforeContext = new AbilityContext(dt, _currentPosition, stepVelocity, desiredDirection, enteringGrounded, enteringGround, false, null);
                _abilitySet.InvokeBeforeStep(in beforeContext);
            }

            if (_isGrounded && GroundConstraintEnabled && _platform.HasPlatform)
            {
                var carried = _platform.Carry(_currentPosition, dt, out var platformYawDelta);
                var carryDelta = carried - _currentPosition;
                if (carryDelta.sqrMagnitude > 0f)
                {
                    _hits.Clear();
                    _currentPosition = _solver.SlideMove(_physics, _currentPosition, carryDelta, _currentHeight, _settings, _hits, false, false);
                }

                _yaw += platformYawDelta;
                _platformVelocity = _platform.PointVelocity;
            }

            var owner = _abilitySet.Count > 0 ? _abilitySet.ResolveVelocityOwner() : null;
            var coreOwned = owner == null;

            // 速度の差し替えが予約されている間はその速度をそのまま使う。外力の予約もこのステップでは捨てる
            var overrideActive = false;
            if (_pendingMotion.TryConsumeVelocityOverride(out var overrideVelocity))
            {
                overrideActive = true;
                stepVelocity = overrideVelocity;
                _forces.Clear();
                if (stepVelocity.y > 0f)
                {
                    _jumpAscending = true;
                    _jump.NotifyImpulseDeparture();
                }
            }

            var fromStick = false;
            var lastDesiredVelocity = Vector3.zero;

            if (owner != null)
            {
                var velocityContext = new AbilityContext(dt, _currentPosition, stepVelocity, desiredDirection, enteringGrounded, enteringGround, overrideActive, owner);
                stepVelocity = owner.ComputeVelocity(in velocityContext);
            }
            else
            {
                stepVelocity = LocomotionController.ComputeVelocity(stepVelocity, desiredDirection, enteringGrounded, _crouch.IsCrouching, GroundConstraintEnabled, overrideActive, dt, _settings, _jump, out lastDesiredVelocity, out fromStick, out var jumped);
                if (jumped)
                {
                    _jumpAscending = true;
                }
            }

            if (!overrideActive)
            {
                var deltaVelocity = _forces.ConsumeDelta(dt, _settings.Mass);
                if (deltaVelocity != Vector3.zero)
                {
                    if (coreOwned && _isGrounded && deltaVelocity.y > 0f)
                    {
                        stepVelocity = new Vector3(stepVelocity.x + deltaVelocity.x, deltaVelocity.y, stepVelocity.z + deltaVelocity.z);
                        fromStick = false;
                    }
                    else
                    {
                        stepVelocity += deltaVelocity;
                    }

                    if (stepVelocity.y > 0f)
                    {
                        _jumpAscending = true;
                        _jump.NotifyImpulseDeparture();
                    }
                }
            }

            // 張り付きは移動ではなく接地の維持であるため、スライドには渡さない。斜面で投影されると下り方向の力に化けてしまうため
            _hits.Clear();
            var displacement = stepVelocity * dt;
            if (fromStick)
            {
                displacement.y = 0f;
            }

            // ルートモーションは速度ではなく変位として足す。張り付きの打ち消しは速度ぶんにだけ効くため
            displacement += _rootMotionDelta;
            _rootMotionDelta = Vector3.zero;

            _currentPosition = _solver.SlideMove(_physics, _currentPosition, displacement, _currentHeight, _settings, _hits, _isGrounded, _isGrounded && GroundConstraintEnabled);

            // 押しは衝突コールバックではなくヒットから駆動する。解像は皮膚の手前で止まるため
            var currentPlanar = new Vector3(stepVelocity.x, 0f, stepVelocity.z);
            var pushSource = stepVelocity;
            if (coreOwned && lastDesiredVelocity.sqrMagnitude > currentPlanar.sqrMagnitude)
            {
                pushSource = lastDesiredVelocity;
            }

            ApplyPushes(pushSource);

            // 着地の衝撃は投影の前に控える。次の投影で鉛直速度が消えてしまうため
            _impactVelocityY = stepVelocity.y;

            for (var i = 0; i < _hits.Count; i++)
            {
                var hit = _hits[i];
                if (fromStick)
                {
                    // 張り付きの鉛直成分は投影に混ぜない。斜面で静止していても速度が下り方向へ化けないようにするため
                    var planarOnly = new Vector3(stepVelocity.x, 0f, stepVelocity.z);
                    if (Vector3.Dot(planarOnly, hit.Normal) < 0f)
                    {
                        var projectedPlanarOnly = Vector3.ProjectOnPlane(planarOnly, hit.Normal);
                        stepVelocity = new Vector3(projectedPlanarOnly.x, stepVelocity.y, projectedPlanarOnly.z);
                    }

                    continue;
                }

                if (Vector3.Dot(stepVelocity, hit.Normal) >= 0f)
                {
                    continue;
                }

                var planarSpeed = new Vector3(stepVelocity.x, 0f, stepVelocity.z).magnitude;
                if (hit.Normal.y > 0f && !MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, _settings) && planarSpeed > Mathf.Abs(stepVelocity.y))
                {
                    var horizontalNormal = new Vector3(hit.Normal.x, 0f, hit.Normal.z).normalized;
                    var projectedPlanar = Vector3.ProjectOnPlane(new Vector3(stepVelocity.x, 0f, stepVelocity.z), horizontalNormal);
                    stepVelocity = new Vector3(projectedPlanar.x, stepVelocity.y, projectedPlanar.z);
                }
                else
                {
                    stepVelocity = Vector3.ProjectOnPlane(stepVelocity, hit.Normal);
                }
            }

            if (stepVelocity.y <= 0f)
            {
                _jumpAscending = false;
            }

            var wasGroundedBeforeProbe = _isGrounded;
            _ground = ProbeGround(GroundProbe.ProbeDistance);
            var grounded = _ground.Found && _ground.IsWalkable;
            if (_jumpAscending && stepVelocity.y > 0f)
            {
                grounded = false;
            }

            grounded = _grounding.Decide(grounded, _isGrounded, _jumpAscending, stepVelocity.y);

            if (!GroundConstraintEnabled)
            {
                grounded = false;
            }

            SetGrounded(grounded, ref stepVelocity);
            _velocity = stepVelocity;

            // 着地の通知はここでだけ出す。SetGrounded の中では出さないため、開始時の接地やテレポートでの接地は通知されない
            if (!wasGroundedBeforeProbe && grounded && _impactVelocityY < 0f)
            {
                _landed?.OnNext(new LandingInfo(-_impactVelocityY, _ground));
            }

            if (!grounded || _ground.Surface == null || !_platform.Track(_ground.Surface))
            {
                _platform.Clear();
                if (grounded)
                {
                    _platformVelocity = Vector3.zero;
                }
            }

            if (grounded && _ground.Surface != null && _ground.Surface.HasDynamicBody)
            {
                _ground.Surface.ApplyForce(Vector3.down * (_settings.Mass * Mathf.Abs(_settings.Gravity)));
            }

            if (coreOwned && _jump.TickAfterStep(dt, _isGrounded, _settings.Jump))
            {
                _remainingJumpsChanged?.OnNext(_jump.RemainingJumps);
            }

            if (_abilitySet.Count > 0)
            {
                var afterContext = new AbilityContext(dt, _currentPosition, _velocity, desiredDirection, _isGrounded, _ground, overrideActive, owner);
                _abilitySet.InvokeAfterStep(in afterContext);
            }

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

            SyncPose(_currentPosition, Quaternion.Euler(0f, _yaw, 0f), _currentHeight);
        }

        private void UpdateCrouchStep()
        {
            if (_crouch.TryEnterCrouch(_settings.Crouch))
            {
                var crouchHeight = Mathf.Clamp(_settings.Crouch.Height, _settings.Radius * 2f, _settings.Height);
                ApplyCapsuleHeight(crouchHeight);
                _crouchingChanged?.OnNext(true);
            }
            else if (_crouch.ShouldCheckHeadroom(_settings.Crouch) && _crouch.TryExitCrouch(HasStandingHeadroom()))
            {
                ApplyCapsuleHeight(_settings.Height);
                _crouchingChanged?.OnNext(false);
            }
        }

        private bool HasStandingHeadroom()
        {
            var center = _currentPosition + Vector3.up * ((_settings.Height - _currentHeight) * 0.5f);
            var halfSegment = _settings.Height * 0.5f - _settings.Radius;
            var filter = new MovementQueryFilter(_settings.CollisionLayers);
            var overlaps = _physics.OverlapCapsule(center + Vector3.up * halfSegment, center - Vector3.up * halfSegment, _settings.Radius - OverlapShrink, filter, _overlapBuffer);
            return overlaps == 0;
        }

        private void ApplyPushes(Vector3 preProjectionVelocity)
        {
            for (var i = 0; i < _hits.Count; i++)
            {
                var hit = _hits[i];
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

                var otherMotor = surface.Motor;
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

        private void SetGrounded(bool value, ref Vector3 velocity)
        {
            if (_isGrounded == value)
            {
                return;
            }

            if (_isGrounded && !value)
            {
                velocity += _platformVelocity;
                _platformVelocity = Vector3.zero;
            }

            _isGrounded = value;
            _velocity = velocity;
            if (value)
            {
                _jumpAscending = false;
            }

            if (_jump.OnGroundedChanged(value, _settings.Jump))
            {
                _remainingJumpsChanged?.OnNext(_jump.RemainingJumps);
            }

            _groundedChanged?.OnNext(value);
            if (_abilitySet.Count > 0)
            {
                _abilitySet.NotifyGroundedChanged(value);
            }
        }
    }
}
