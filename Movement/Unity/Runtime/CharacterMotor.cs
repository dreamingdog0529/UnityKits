using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.Movement.Inspector;

namespace UnityKits.Movement
{
    public sealed class CharacterMotor : MonoBehaviour
    {
        private const float GroundNormalThreshold = 0.5f;
        private const float OverlapShrink = 0.02f;
        private const int OverlapBufferSize = 8;
        private const int HitListInitialCapacity = 16;
        private const float MinDynamicPushImpulse = 0.0001f;
        private const float MinPlanarNormalSq = 0.0001f;

        [InspectorGroup("設定")]
        [SerializeField]
        private MotorSettings _settings = new MotorSettings();

        [InspectorGroup("アビリティ", DefaultExpanded = false)]
        [SerializeReference]
        [SubclassSelector]
        private List<MovementAbility> _initialAbilities = new List<MovementAbility>();

        private readonly MotorRuntimeState _state = new MotorRuntimeState();
        private readonly MotorStepPipeline _pipeline = new MotorStepPipeline();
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
        private readonly ContactTracker _contacts = new ContactTracker();

        private readonly MovementPhysics _physics;
        private ILogger<CharacterMotor> _logger;
        private Rigidbody _body;
        private CapsuleCollider _capsule;
        private bool _presenceAttached;
        private bool _initialized;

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

        public bool IsGrounded => _state.IsGrounded;

        public bool WasGrounded => _state.WasGrounded;

        public bool IsCrouching => _crouch.IsCrouching;

        public int RemainingJumps => _jump.RemainingJumps;

        public Vector3 Velocity => _state.Velocity;

        public Vector3 KinematicVelocity => _state.KinematicVelocity;

        public Vector3 DynamicVelocity => _state.DynamicVelocity;

        public Vector3 Position => _initialized ? _state.Position : transform.position;

        public Quaternion Rotation => _initialized ? _state.Rotation : transform.rotation;

        public GroundInfo Ground => _state.Ground;

        public event Action<bool> GroundedChanged;

        public event Action<bool> CrouchingChanged;

        public event Action<int> RemainingJumpsChanged;

        public event Action<LandingInfo> Landed;

        public event Action<MotorContact> ContactChanged;

        public IReadOnlyList<MovementAbility> Abilities => _abilitySet.Abilities;

        internal CapsuleCollider PresenceCapsule => _capsule;

        internal ILogger<CharacterMotor> Logger => _logger;

        internal MotorRuntimeState State => _state;

        internal MovementPhysics Physics => _physics;

        internal MovementSolver Solver => _solver;

        internal GroundProbe GroundProbeInstance => _groundProbe;

        internal List<MovementHit> Hits => _hits;

        internal PlatformTracker Platform => _platform;

        internal MotorGrounding Grounding => _grounding;

        internal MotorForces Forces => _forces;

        internal MotorPendingMotion PendingMotion => _pendingMotion;

        internal JumpController JumpController => _jump;

        internal CrouchController Crouch => _crouch;

        internal MotorAbilitySet AbilitySet => _abilitySet;

        public void Construct(ILogger<CharacterMotor> logger)
        {
            _logger = logger;
        }

        public void Move(Vector2 input)
        {
            _state.UseWorldInput = false;
            _state.Input = Vector2.ClampMagnitude(input, 1f);
        }

        public void MoveWorld(Vector3 worldDirection)
        {
            _state.UseWorldInput = true;
            var planar = new Vector3(worldDirection.x, 0f, worldDirection.z);
            _state.WorldInput = Vector3.ClampMagnitude(planar, 1f);
        }

        public void Jump()
        {
            if (_abilitySet.Count > 0 && _abilitySet.ResolveVelocityOwner() != null)
            {
                return;
            }

            if (_jump.PressJump(_settings.Jump))
            {
                RemainingJumpsChanged?.Invoke(_jump.RemainingJumps);
            }
        }

        public void StopJumping()
        {
            if (_abilitySet.Count > 0 && _abilitySet.ResolveVelocityOwner() != null)
            {
                return;
            }

            _jump.ReleaseJump(_settings.Jump, ref _state.DynamicVelocity);
        }

        public void SetCrouching(bool crouch)
        {
            _crouch.SetDesired(crouch);
        }

        public void ApplyRootMotion(Vector3 deltaPosition, float deltaYawDegrees)
        {
            _state.RootMotionDelta += deltaPosition;
            _state.RootMotionYaw += deltaYawDegrees;
            if (deltaYawDegrees != 0f)
            {
                _state.RootMotionHasYaw = true;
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
            _contacts.Clear();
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
            _state.PlatformVelocity = Vector3.zero;
            _grounding.Reset();
            _state.Ground = GroundInfo.None;
            SetGrounded(false, inheritPlatformVelocity: false);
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
            var currentHeight = _initialized ? _state.CurrentHeight : _settings.Height;
            var info = _groundProbe.Probe(
                _physics,
                currentPosition,
                _settings.Radius,
                currentHeight,
                maxDistance,
                _settings
            );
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
                if (_state.Ground.GameObject == target)
                {
                    _platform.Clear();
                    _state.PlatformVelocity = Vector3.zero;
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
            var velocity = _state.Velocity;
            var planar = new Vector3(velocity.x, 0f, velocity.z);
            var along = Vector3.Dot(planar, direction);
            if (along < speed)
            {
                _state.DynamicVelocity += direction * (speed - along);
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
            _state.Initialize(transform.position, transform.eulerAngles.y, _settings.Height);
            _jump.Reset(_settings.Jump.MaxJumps);
            _initialized = true;

            if (_initialAbilities != null)
            {
                for (var i = 0; i < _initialAbilities.Count; i++)
                {
                    var ability = _initialAbilities[i];
                    if (ability != null)
                    {
                        AddAbility(ability);
                    }
                }
            }

            AttachPresence();
        }

        [InspectorGroup("操作", Foldable = false)]
        [InspectorButton("設定を検証")]
        private void ValidateSettingsInInspector()
        {
            _settings ??= new MotorSettings();
            _settings.Validate();
        }

        [InspectorGroup("操作", Foldable = false)]
        [InspectorButton("設定を既定値に戻す", Mode = InspectorButtonMode.EditModeOnly)]
        private void ResetSettingsToDefault()
        {
            _settings = new MotorSettings();
            _settings.Validate();
        }

        private void OnEnable()
        {
            PhysXBridge.PhysXWorldMirrorService.MarkDirty();
            if (_initialized)
            {
                AttachPresence();
            }
        }

        private void OnDisable()
        {
            _contacts.Clear();
            DetachPresence();
        }

        private void Start()
        {
            _state.Ground = ProbeGround(GroundProbe.ProbeDistance);
            SetGrounded(_state.Ground.Found && _state.Ground.IsWalkable, inheritPlatformVelocity: false);
            _state.WasGrounded = _state.IsGrounded;
            _state.PreviousGround = _state.Ground;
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
            _body.interpolation = _settings.Interpolation;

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
            _capsule.height = _state.CurrentHeight;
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

        internal void ApplyPoseImmediate(Vector3 position, Quaternion rotation, float height)
        {
            if (_capsule != null && _capsule.height != height)
            {
                _capsule.height = height;
            }

            if (_body != null)
            {
                if (_body.interpolation != RigidbodyInterpolation.None)
                {
                    _body.interpolation = RigidbodyInterpolation.None;
                }

                _body.position = position;
                _body.rotation = rotation;
            }

            transform.SetPositionAndRotation(position, rotation);
        }

        internal void SyncPose(Vector3 position, Quaternion rotation, float height)
        {
            if (_capsule != null && _capsule.height != height)
            {
                _capsule.height = height;
            }

            if (_body != null)
            {
                if (_body.interpolation != _settings.Interpolation)
                {
                    _body.interpolation = _settings.Interpolation;
                }

                _body.MovePosition(position);
                _body.MoveRotation(rotation);
            }
        }

        private void ApplyCapsuleHeight(float height)
        {
            _state.Position.y += (height - _state.CurrentHeight) * 0.5f;
            _state.CurrentHeight = height;
            if (_state.PoseWarpedThisStep)
            {
                ApplyPoseImmediate(_state.Position, _state.Rotation, _state.CurrentHeight);
            }
            else
            {
                SyncPose(_state.Position, _state.Rotation, _state.CurrentHeight);
            }
        }

        internal GroundInfo ProbeGround(float probeDistance)
        {
            return _groundProbe.Probe(
                _physics,
                _state.Position,
                _settings.Radius,
                _state.CurrentHeight,
                probeDistance,
                _settings
            );
        }

        private void FixedUpdate()
        {
            Step(UnityEngine.Time.fixedDeltaTime);
        }

        private void OnCollisionEnter(Collision collision)
        {
            HandleDynamicBodyCollision(collision);
        }

        private void OnCollisionStay(Collision collision)
        {
            HandleDynamicBodyCollision(collision);
        }

        private void HandleDynamicBodyCollision(Collision collision)
        {
            if (!enabled || !_initialized || !_presenceAttached || collision == null)
            {
                return;
            }

            var otherBody = collision.rigidbody;
            if (otherBody == null || otherBody.isKinematic || otherBody.gameObject == gameObject)
            {
                return;
            }

            var otherCollider = collision.collider;
            if (otherCollider == null)
            {
                return;
            }

            if ((_settings.CollisionLayers.value & (1 << otherCollider.gameObject.layer)) == 0)
            {
                return;
            }

            if (IsIgnoringCollision(otherCollider.gameObject) || IsIgnoringCollision(otherBody.gameObject))
            {
                return;
            }

            var contactCount = collision.contactCount;
            if (contactCount <= 0)
            {
                return;
            }

            var normalSum = Vector3.zero;
            var lateralImpulseSum = Vector3.zero;
            for (var i = 0; i < contactCount; i++)
            {
                var contact = collision.GetContact(i);
                // 床や天井として接している面は横からの押し出し対象外にする
                if (Mathf.Abs(contact.normal.y) > GroundNormalThreshold)
                {
                    continue;
                }

                var planarNormal = new Vector3(contact.normal.x, 0f, contact.normal.z);
                if (planarNormal.sqrMagnitude < MinPlanarNormalSq)
                {
                    continue;
                }

                normalSum += planarNormal.normalized;
                lateralImpulseSum += contact.impulse;
            }

            if (normalSum.sqrMagnitude < MinPlanarNormalSq)
            {
                return;
            }

            var pushDir = normalSum.normalized;
            var normalImpulse = Mathf.Abs(Vector3.Dot(lateralImpulseSum, pushDir));
            if (normalImpulse <= MinDynamicPushImpulse)
            {
                return;
            }

            var otherMass = otherBody.mass;
            var totalMass = otherMass + _settings.Mass;
            if (otherMass <= 0f || totalMass <= 0f)
            {
                return;
            }

            // PhysX はキネマティック剛体を無限質量として箱を止めるため、
            // 衝突後の箱速度と反発力積から衝突前の接近速度を復元し、箱がキャラ側へ押し込んでいた場合のみ反映する
            var bodySpeedAlongPush = Vector3.Dot(otherBody.linearVelocity, pushDir);
            var preCollisionSpeedAlongPush = bodySpeedAlongPush + normalImpulse / otherMass;
            if (preCollisionSpeedAlongPush <= 0f)
            {
                return;
            }

            var effectiveImpulse = Mathf.Min(normalImpulse, otherMass * preCollisionSpeedAlongPush);
            var deltaSpeed = effectiveImpulse / totalMass;
            if (deltaSpeed <= 0f)
            {
                return;
            }

            _forces.AddForce(pushDir * deltaSpeed, ForceMode.VelocityChange);

            // PhysX が無限質量壁として箱から過大に奪った運動量を 2 体衝突相当まで戻し、押し続けを成立させる
            otherBody.AddForce(pushDir * (otherMass * deltaSpeed), ForceMode.Impulse);
        }

        internal void Step(float dt)
        {
            _pipeline.Execute(this, dt);
        }

        internal void UpdateCrouchStep()
        {
            if (_crouch.TryEnterCrouch(_settings.Crouch))
            {
                var crouchHeight = Mathf.Clamp(_settings.Crouch.Height, _settings.Radius * 2f, _settings.Height);
                ApplyCapsuleHeight(crouchHeight);
                CrouchingChanged?.Invoke(true);
            }
            else if (_crouch.ShouldCheckHeadroom(_settings.Crouch) && _crouch.TryExitCrouch(HasStandingHeadroom()))
            {
                ApplyCapsuleHeight(_settings.Height);
                CrouchingChanged?.Invoke(false);
            }
        }

        private bool HasStandingHeadroom()
        {
            var center = _state.Position + Vector3.up * ((_settings.Height - _state.CurrentHeight) * 0.5f);
            var halfSegment = _settings.Height * 0.5f - _settings.Radius;
            var filter = new MovementQueryFilter(_settings.CollisionLayers);
            var overlaps = _physics.OverlapCapsule(
                center + Vector3.up * halfSegment,
                center - Vector3.up * halfSegment,
                _settings.Radius - OverlapShrink,
                filter,
                _overlapBuffer
            );
            return overlaps == 0;
        }

        internal void ApplyPushes(Vector3 preProjectionVelocity)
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

                var direction = pushDelta / pushSpeed;
                var currentAlong = Vector3.Dot(surface.GetPointVelocity(hit.Point), direction);
                if (currentAlong < pushSpeed)
                {
                    surface.ApplyImpulseAtPoint(direction * ((pushSpeed - currentAlong) * surface.BodyMass), hit.Point);
                }
            }
        }

        internal void ApplyTeleportGround(GroundInfo ground, bool grounded)
        {
            var changed = _state.IsGrounded != grounded;
            _state.SyncGroundAfterTeleport(ground, grounded);
            if (!changed)
            {
                return;
            }

            if (_jump.OnGroundedChanged(grounded, _settings.Jump))
            {
                RemainingJumpsChanged?.Invoke(_jump.RemainingJumps);
            }

            GroundedChanged?.Invoke(grounded);
            if (_abilitySet.Count > 0)
            {
                _abilitySet.NotifyGroundedChanged(grounded);
            }
        }

        internal void SetGrounded(bool value, bool inheritPlatformVelocity = true)
        {
            if (_state.IsGrounded == value)
            {
                return;
            }

            if (_state.IsGrounded && !value)
            {
                if (inheritPlatformVelocity && _settings.Platform.InheritVelocityOnLeave)
                {
                    _state.DynamicVelocity += _state.PlatformVelocity;
                }

                _state.PlatformVelocity = Vector3.zero;
            }
            else if (!_state.IsGrounded && value)
            {
                _state.DynamicVelocity = new Vector3(_state.DynamicVelocity.x, 0f, _state.DynamicVelocity.z);
                _state.JumpAscending = false;
            }

            _state.IsGrounded = value;

            if (_jump.OnGroundedChanged(value, _settings.Jump))
            {
                RemainingJumpsChanged?.Invoke(_jump.RemainingJumps);
            }

            GroundedChanged?.Invoke(value);
            if (_abilitySet.Count > 0)
            {
                _abilitySet.NotifyGroundedChanged(value);
            }
        }

        internal void RaiseLanded(LandingInfo info)
        {
            Landed?.Invoke(info);
        }

        internal void RaiseRemainingJumpsChanged()
        {
            RemainingJumpsChanged?.Invoke(_jump.RemainingJumps);
        }

        internal void UpdateStatefulHits()
        {
            _contacts.Update(_hits, ContactChanged);
        }
    }
}
