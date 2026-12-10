using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;
using UnityEngine;
using DotsCapsuleCollider = Unity.Physics.CapsuleCollider;
using DotsCollider = Unity.Physics.Collider;
using DotsMaterial = Unity.Physics.Material;

namespace UnityKits.Movement
{
    public sealed partial class CharacterMotor : MonoBehaviour
    {
        private const float GroundNormalThreshold = 0.5f;
        private const float OverlapShrink = 0.02f;
        private const int OverlapBufferSize = 8;
        private const int HitListInitialCapacity = 16;
        private const float MinDynamicPushImpulse = 0.0001f;
        private const float MinPlanarNormalSq = 0.0001f;

        [SerializeField]
        private MotorSettings _settings = new MotorSettings();

        [SerializeReference]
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
        private readonly PendingMotionQueue _pendingMotion = new PendingMotionQueue();
        private readonly JumpController _jump = new JumpController();
        private readonly CrouchController _crouch = new CrouchController();
        private readonly HashSet<GameObject> _ignoredObjects = new HashSet<GameObject>();
        private readonly MotorAbilitySet _abilitySet = new MotorAbilitySet();
        private readonly ContactTracker _contacts = new ContactTracker();

        private static readonly Dictionary<Entity, CharacterMotor> s_MotorsByEntity = new Dictionary<
            Entity,
            CharacterMotor
        >(32);
        private static readonly Dictionary<
            (int radiusMm, int heightMm, int layer),
            BlobAssetReference<DotsCollider>
        > s_PresenceColliders = new Dictionary<(int, int, int), BlobAssetReference<DotsCollider>>(16);
        private static bool s_QuittingHookRegistered;

        private readonly MovementPhysics _physics;
        private ILogger<CharacterMotor> _logger;
        private World _presenceWorld;
        private Entity _presenceEntity;
        private float _presenceRadius;
        private float _presenceHeight;
        private int _presenceLayer;
        private bool _presenceAttached;
        private bool _initialized;
        private bool _hasSteppedOnce;

        [OnEnteringPlayMode]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            s_MotorsByEntity.Clear();
            MovementDynamicPushSystem.CollisionHandler = null;
            ClearPresenceColliderCache();
            if (!s_QuittingHookRegistered)
            {
                s_QuittingHookRegistered = true;
                Application.quitting += ClearPresenceColliderCache;
            }
        }

        [OnExitingPlayMode]
        private static void CleanupOnExitingPlayMode()
        {
            s_MotorsByEntity.Clear();
            MovementDynamicPushSystem.CollisionHandler = null;
            ClearPresenceColliderCache();
        }

        [OnCodeUnloading]
        private static void CleanupOnCodeUnloading()
        {
            CleanupOnExitingPlayMode();
            if (s_QuittingHookRegistered)
            {
                Application.quitting -= ClearPresenceColliderCache;
                s_QuittingHookRegistered = false;
            }
        }

        private static void DispatchCollisionEvent(
            EntityManager em,
            Entity entityA,
            Entity entityB,
            float3 normal,
            float estimatedImpulse
        )
        {
            if (TryGetMotor(entityA, out var motorA) && motorA != null)
            {
                motorA.HandleDotsDynamicBodyPush(em, entityB, normal, estimatedImpulse);
            }

            if (TryGetMotor(entityB, out var motorB) && motorB != null)
            {
                motorB.HandleDotsDynamicBodyPush(em, entityA, -normal, estimatedImpulse);
            }
        }

        private static void ClearPresenceColliderCache()
        {
            foreach (var kv in s_PresenceColliders)
            {
                if (kv.Value.IsCreated)
                {
                    kv.Value.Dispose();
                }
            }

            s_PresenceColliders.Clear();
        }

        internal static bool HasActiveMotors => s_MotorsByEntity.Count > 0;

        internal static bool TryGetMotor(Entity entity, out CharacterMotor motor)
        {
            if (entity != Entity.Null && s_MotorsByEntity.TryGetValue(entity, out motor))
            {
                if (motor != null)
                {
                    return true;
                }

                s_MotorsByEntity.Remove(entity);
            }

            motor = null;
            return false;
        }

        private static BlobAssetReference<DotsCollider> GetOrCreatePresenceCollider(
            float radius,
            float height,
            int layer
        )
        {
            var r = math.max(0.01f, radius);
            var h = math.max(r * 2f, height);
            var key = ((int)math.round(r * 1000f), (int)math.round(h * 1000f), layer & 31);
            if (s_PresenceColliders.TryGetValue(key, out var existing) && existing.IsCreated)
            {
                return existing;
            }

            var halfSegment = math.max(0f, h * 0.5f - r);
            var filter = new CollisionFilter
            {
                BelongsTo = 1u << (layer & 31),
                CollidesWith = ~0u,
                GroupIndex = 0,
            };
            var material = DotsMaterial.Default;
            material.CollisionResponse = CollisionResponsePolicy.CollideRaiseCollisionEvents;

            var created = DotsCapsuleCollider.Create(
                new CapsuleGeometry
                {
                    Vertex0 = new float3(0f, -halfSegment, 0f),
                    Vertex1 = new float3(0f, halfSegment, 0f),
                    Radius = r,
                },
                filter,
                material
            );
            s_PresenceColliders[key] = created;
            return created;
        }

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

        public float CurrentHeight => _initialized ? _state.CurrentHeight : _settings.Height;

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

        internal Entity PresenceEntity => _presenceEntity;

        internal bool HasPresence =>
            _presenceAttached
            && _presenceWorld != null
            && _presenceWorld.IsCreated
            && _presenceEntity != Entity.Null
            && _presenceWorld.EntityManager.Exists(_presenceEntity);

        internal ILogger<CharacterMotor> Logger => _logger;

        internal MotorRuntimeState State => _state;

        internal MovementPhysics Physics => _physics;

        internal MovementSolver Solver => _solver;

        internal GroundProbe GroundProbeInstance => _groundProbe;

        internal List<MovementHit> Hits => _hits;

        internal PlatformTracker Platform => _platform;

        internal MotorGrounding Grounding => _grounding;

        internal MotorForces Forces => _forces;

        internal PendingMotionQueue PendingMotion => _pendingMotion;

        internal JumpController JumpController => _jump;

        internal CrouchController Crouch => _crouch;

        internal MotorAbilitySet AbilitySet => _abilitySet;

        public void Construct(ILogger<CharacterMotor> logger)
        {
            _logger = logger;
        }

        public void Move(Vector2 input)
        {
            if (!IsFinite(input))
            {
                return;
            }

            _state.UseWorldInput = false;
            _state.Input = Vector2.ClampMagnitude(input, 1f);
        }

        public void MoveWorld(Vector3 worldDirection)
        {
            if (!IsFinite(worldDirection))
            {
                return;
            }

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
            if (!IsFinite(deltaPosition) || !IsFinite(deltaYawDegrees))
            {
                return;
            }

            _state.RootMotionDelta += deltaPosition;
            _state.RootMotionYaw += deltaYawDegrees;
            if (deltaYawDegrees != 0f)
            {
                _state.RootMotionHasYaw = true;
            }
        }

        public void AddForce(Vector3 force, ForceMode mode = ForceMode.Force)
        {
            if (!IsFinite(force))
            {
                return;
            }

            _forces.AddForce(force, mode);
        }

        public void AddExplosionForce(float force, Vector3 origin, float radius)
        {
            if (!IsFinite(force) || !IsFinite(origin) || !IsFinite(radius))
            {
                return;
            }

            _forces.AddExplosionForce(force, origin, radius, Position, _settings.Mass);
        }

        public void SetVelocity(Vector3 velocity)
        {
            if (!IsFinite(velocity))
            {
                return;
            }

            _pendingMotion.SetVelocityOverride(velocity);
        }

        public void SetPosition(Vector3 position)
        {
            if (!IsFinite(position))
            {
                return;
            }

            _pendingMotion.QueuePosition(position, false);
        }

        public void SetRotation(Quaternion rotation)
        {
            if (!IsFinite(rotation))
            {
                return;
            }

            _pendingMotion.QueueYaw(rotation.eulerAngles.y);
        }

        public void Teleport(Vector3 position)
        {
            if (!IsFinite(position))
            {
                return;
            }

            _jump.CancelPending();
            _forces.Clear();
            _contacts.Clear();
            _pendingMotion.ClearVelocityOverride();
            _abilitySet.InvokeTeleported();
            _pendingMotion.QueuePosition(position, true);
        }

        public void Teleport(Vector3 position, Quaternion rotation)
        {
            if (!IsFinite(position) || !IsFinite(rotation))
            {
                return;
            }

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
            try
            {
                ability.OnAttached();
            }
            catch
            {
                _abilitySet.Remove(ability);
                ability.Motor = null;
                throw;
            }

            return true;
        }

        public bool RemoveAbility(MovementAbility ability)
        {
            if (!_abilitySet.Remove(ability))
            {
                return false;
            }

            try
            {
                ability.OnDetached();
            }
            finally
            {
                ability.Motor = null;
            }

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
            if (!IsFinite(maxDistance) || maxDistance <= 0f)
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
            PruneDestroyedIgnoredObjects();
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

        private void PruneDestroyedIgnoredObjects()
        {
            if (_ignoredObjects.Count > 0)
            {
                _ignoredObjects.RemoveWhere(static obj => obj == null);
            }
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool IsFinite(Vector2 value) => IsFinite(value.x) && IsFinite(value.y);

        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        private static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);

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

        private void OnEnable()
        {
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
            _physics.Dispose();
            _ignoredObjects.Clear();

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
            if (HasPresence)
            {
                return;
            }

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                return;
            }

            MovementFixedStepSync.SyncToUnityFixedDeltaTime(world, UnityEngine.Time.fixedDeltaTime);

            var em = world.EntityManager;
            var layer = gameObject.layer;
            var colliderBlob = GetOrCreatePresenceCollider(_settings.Radius, _state.CurrentHeight, layer);
            var pos = (float3)_state.Position;
            var rot = (quaternion)_state.Rotation;

            var entity = em.CreateEntity();
            em.AddComponentData(entity, LocalTransform.FromPositionRotation(pos, rot));
            em.AddComponentData(entity, new LocalToWorld { Value = float4x4.TRS(pos, rot, new float3(1f)) });
            em.AddComponentData(entity, new PhysicsCollider { Value = colliderBlob });
            em.AddComponentData(entity, new PhysicsVelocity { Linear = float3.zero, Angular = float3.zero });
            em.AddComponentData(entity, PhysicsMass.CreateKinematic(MassProperties.UnitSphere));
            em.AddSharedComponent(entity, new PhysicsWorldIndex());

            _presenceWorld = world;
            _presenceEntity = entity;
            _presenceRadius = _settings.Radius;
            _presenceHeight = _state.CurrentHeight;
            _presenceLayer = layer;
            _presenceAttached = true;
            s_MotorsByEntity[entity] = this;
            MovementDynamicPushSystem.CollisionHandler = DispatchCollisionEvent;
        }

        private void DetachPresence()
        {
            if (!_presenceAttached && _presenceEntity == Entity.Null)
            {
                return;
            }

            _presenceAttached = false;
            if (_presenceEntity != Entity.Null)
            {
                s_MotorsByEntity.Remove(_presenceEntity);
                if (s_MotorsByEntity.Count == 0)
                {
                    MovementDynamicPushSystem.CollisionHandler = null;
                }
                if (_presenceWorld != null && _presenceWorld.IsCreated)
                {
                    var em = _presenceWorld.EntityManager;
                    if (em.Exists(_presenceEntity))
                    {
                        em.DestroyEntity(_presenceEntity);
                    }
                }

                _presenceEntity = Entity.Null;
            }

            _presenceWorld = null;
            _physics.ClearSurfaces();
        }

        private void SyncPresenceEntity(Vector3 position, Quaternion rotation, float height)
        {
            if (!HasPresence)
            {
                return;
            }

            var em = _presenceWorld.EntityManager;
            var pos = (float3)position;
            var rot = (quaternion)rotation;
            em.SetComponentData(_presenceEntity, LocalTransform.FromPositionRotation(pos, rot));
            em.SetComponentData(_presenceEntity, new LocalToWorld { Value = float4x4.TRS(pos, rot, new float3(1f)) });

            var layer = gameObject.layer;
            if (
                !Mathf.Approximately(_presenceHeight, height)
                || !Mathf.Approximately(_presenceRadius, _settings.Radius)
                || _presenceLayer != layer
            )
            {
                var blob = GetOrCreatePresenceCollider(_settings.Radius, height, layer);
                em.SetComponentData(_presenceEntity, new PhysicsCollider { Value = blob });
                _presenceRadius = _settings.Radius;
                _presenceHeight = height;
                _presenceLayer = layer;
            }
        }

        internal void ApplyPoseImmediate(Vector3 position, Quaternion rotation, float height)
        {
            transform.SetPositionAndRotation(position, rotation);
            SyncPresenceEntity(position, rotation, height);
        }

        internal void SyncPose(Vector3 position, Quaternion rotation, float height)
        {
            transform.SetPositionAndRotation(position, rotation);
            SyncPresenceEntity(position, rotation, height);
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

        internal void HandleDotsDynamicBodyPush(
            EntityManager em,
            Entity otherEntity,
            float3 normalTowardMotor,
            float normalImpulse
        )
        {
            if (
                !enabled
                || !_initialized
                || !HasPresence
                || otherEntity == Entity.Null
                || otherEntity == _presenceEntity
                || !em.Exists(otherEntity)
            )
            {
                return;
            }

            if (!em.HasComponent<PhysicsMass>(otherEntity) || !em.HasComponent<PhysicsVelocity>(otherEntity))
            {
                return;
            }

            var otherMassData = em.GetComponentData<PhysicsMass>(otherEntity);
            if (otherMassData.InverseMass <= 0f)
            {
                return;
            }

            if (em.HasComponent<PhysicsCollider>(otherEntity))
            {
                var otherCollider = em.GetComponentData<PhysicsCollider>(otherEntity);
                if (otherCollider.IsValid)
                {
                    var belongsTo = otherCollider.Value.Value.GetCollisionFilter().BelongsTo;
                    if ((belongsTo & unchecked((uint)_settings.CollisionLayers.value)) == 0u)
                    {
                        return;
                    }
                }
            }

            if (em.HasComponent<MovementGameObjectRef>(otherEntity))
            {
                GameObject otherGo = em.GetComponentData<MovementGameObjectRef>(otherEntity).Value;
                if (otherGo != null && (otherGo == gameObject || IsIgnoringCollision(otherGo)))
                {
                    return;
                }
            }

            // 床や天井として接している面は横からの押し出し対象外にする
            if (Mathf.Abs(normalTowardMotor.y) > GroundNormalThreshold)
            {
                return;
            }

            var planarNormal = new Vector3(normalTowardMotor.x, 0f, normalTowardMotor.z);
            if (planarNormal.sqrMagnitude < MinPlanarNormalSq)
            {
                return;
            }

            var pushDir = planarNormal.normalized;
            if (em.HasComponent<LocalTransform>(otherEntity))
            {
                var otherPos = (Vector3)em.GetComponentData<LocalTransform>(otherEntity).Position;
                var toMotor = new Vector3(_state.Position.x - otherPos.x, 0f, _state.Position.z - otherPos.z);
                if (toMotor.sqrMagnitude > MinPlanarNormalSq && Vector3.Dot(pushDir, toMotor) < 0f)
                {
                    pushDir = -pushDir;
                }
            }

            var absImpulse = Mathf.Abs(normalImpulse);
            if (absImpulse <= MinDynamicPushImpulse)
            {
                return;
            }

            var otherMass = 1f / otherMassData.InverseMass;
            var totalMass = otherMass + _settings.Mass;
            if (otherMass <= 0f || totalMass <= 0f)
            {
                return;
            }

            var otherVel = em.GetComponentData<PhysicsVelocity>(otherEntity);
            var bodySpeedAlongPush = Vector3.Dot(otherVel.Linear, pushDir);
            var motorSpeedAlongPush = Vector3.Dot(_state.Velocity, pushDir);
            // Unity Physics の EstimatedImpulse は衝突前の接近速度全体に基づくため、加算ではなく最大値で復元する
            var preCollisionSpeedAlongPush = Mathf.Max(bodySpeedAlongPush, absImpulse / otherMass);
            if (preCollisionSpeedAlongPush <= motorSpeedAlongPush)
            {
                return;
            }

            var targetSpeed =
                (otherMass * preCollisionSpeedAlongPush + _settings.Mass * motorSpeedAlongPush) / totalMass;
            var charDelta = targetSpeed - motorSpeedAlongPush;
            if (charDelta > 0f)
            {
                _forces.AddForce(pushDir * charDelta, ForceMode.VelocityChange);
            }

            // キネマティック剛体を無限質量として箱から過大に奪った運動量を 2 体衝突相当まで戻し、押し続けを成立させる
            var boxRestore = targetSpeed - bodySpeedAlongPush;
            if (boxRestore > 0f)
            {
                otherVel.Linear += (float3)pushDir * boxRestore;
                em.SetComponentData(otherEntity, otherVel);
            }
        }

        internal void Step(float dt)
        {
            if (!IsFinite(dt) || dt <= 0f)
            {
                return;
            }

            if (!_hasSteppedOnce)
            {
                _hasSteppedOnce = true;
                if (!_state.IsGrounded)
                {
                    var initialGround = ProbeGround(GroundProbe.ProbeDistance);
                    if (initialGround.Found && initialGround.IsWalkable)
                    {
                        _state.Ground = initialGround;
                        SetGrounded(true, inheritPlatformVelocity: false);
                        _state.WasGrounded = _state.IsGrounded;
                        _state.PreviousGround = initialGround;
                    }
                }
            }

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
            var overlapRadius = _settings.Radius - Mathf.Min(OverlapShrink, _settings.Radius * 0.5f);
            var overlaps = _physics.OverlapCapsule(
                center + Vector3.up * halfSegment,
                center - Vector3.up * halfSegment,
                overlapRadius,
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
