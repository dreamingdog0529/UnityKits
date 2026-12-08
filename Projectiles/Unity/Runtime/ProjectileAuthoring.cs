using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

namespace UnityKits.Projectiles
{
    public sealed class ProjectileAuthoring : MonoBehaviour
    {
        [Header("Motion")]
        [SerializeField]
        public float InitialSpeed = 40f;

        [SerializeField]
        public Vector3 Gravity = Vector3.zero;

        [SerializeField]
        public float Drag;

        [SerializeField]
        public float MaxSpeed;

        [SerializeField]
        public bool OrientToVelocity = true;

        [Header("Shape")]
        [SerializeField]
        public float Radius = 0.05f;

        [SerializeField]
        public float TargetRadius = 0.05f;

        [SerializeField]
        public float RadiusGrowthRate;

        [SerializeField]
        public bool SyncTransformScale;

        [Header("Lifetime")]
        [SerializeField]
        public float MaxLifetime = 3f;

        [SerializeField]
        public float MaxDistance;

        [Header("Collision")]
        [SerializeField]
        public uint BelongsTo = ~0u;

        [SerializeField]
        public uint CollidesWith = ~0u;

        [SerializeField]
        public int MaxBounces;

        [SerializeField]
        public float Restitution = 0.8f;

        [SerializeField]
        public float BounceDamping;

        [SerializeField]
        public uint BounceLayerMask;

        [SerializeField]
        public int MaxPierces;

        [SerializeField]
        public float PierceSpeedRetention = 1f;

        [SerializeField]
        public uint PierceLayerMask;

        [Header("Meta")]
        [SerializeField]
        public float IgnoreOwnerDuration = 0.1f;

        [SerializeField]
        public uint Faction;

        [SerializeField]
        public int PayloadId;

        [Header("Homing")]
        [SerializeField]
        public bool EnableHoming;

        [SerializeField]
        public float TurnRateDegrees = 180f;

        [SerializeField]
        public float HomingActivationDelay;

        [SerializeField]
        public float MaxLockAngleDegrees = 120f;

        [SerializeField]
        public HomingLostBehavior LoseTargetBehavior = HomingLostBehavior.ContinueStraight;

        [Header("Detonation")]
        [SerializeField]
        public bool EnableDetonation;

        [SerializeField]
        public DetonationTrigger DetonationTrigger = DetonationTrigger.OnExpire;

        [SerializeField]
        public float DetonationRadius = 5f;

        [SerializeField]
        public uint DetonationCollidesWith = ~0u;

        [SerializeField]
        public bool RequireLineOfSight;

        [SerializeField]
        public uint LineOfSightCollidesWith = ~0u;

        public ProjectileDesc ToDesc(float3 position, float3 direction)
        {
            var dir = math.normalizesafe(direction, new float3(0f, 0f, 1f));
            return new ProjectileDesc
            {
                Position = position,
                Velocity = dir * math.max(0f, InitialSpeed),
                Gravity = Gravity,
                Drag = math.max(0f, Drag),
                MaxSpeed = math.max(0f, MaxSpeed),
                Radius = math.max(0f, Radius),
                TargetRadius = TargetRadius > 0f ? TargetRadius : math.max(0f, Radius),
                RadiusGrowthRate = math.max(0f, RadiusGrowthRate),
                SyncTransformScale = SyncTransformScale,
                MaxLifetime = math.max(0f, MaxLifetime),
                MaxDistance = math.max(0f, MaxDistance),
                MaxBounces = math.max(0, MaxBounces),
                Restitution = math.clamp(Restitution, 0f, 2f),
                BounceDamping = math.clamp(BounceDamping, 0f, 1f),
                BounceLayerMask = BounceLayerMask,
                MaxPierces = math.max(0, MaxPierces),
                PierceSpeedRetention = math.clamp(PierceSpeedRetention, 0f, 1f),
                PierceLayerMask = PierceLayerMask,
                CollisionFilter = new CollisionFilter
                {
                    BelongsTo = BelongsTo == 0u ? ~0u : BelongsTo,
                    CollidesWith = CollidesWith == 0u ? ~0u : CollidesWith,
                    GroupIndex = 0,
                },
                QueryInteraction = QueryInteraction.Default,
                Owner = Entity.Null,
                SourceEntity = Entity.Null,
                PayloadEntity = Entity.Null,
                IgnoreOwnerDuration = math.max(0f, IgnoreOwnerDuration),
                Faction = Faction,
                PayloadId = PayloadId,
                OrientToVelocity = OrientToVelocity,
            };
        }
    }

    public sealed class ProjectileAuthoringBaker : Baker<ProjectileAuthoring>
    {
        public override void Bake(ProjectileAuthoring authoring)
        {
            var entity = GetEntity(TransformUsageFlags.Dynamic);
            var desc = authoring.ToDesc(authoring.transform.position, authoring.transform.forward);

            ProjectileFactory.BuildComponents(
                in desc,
                out _,
                out var motion,
                out var shape,
                out var lifetime,
                out var collision,
                out var meta
            );

            AddComponent<ProjectileTag>(entity);
            AddComponent(entity, motion);
            AddComponent(entity, shape);
            AddComponent(entity, lifetime);
            AddComponent(entity, collision);
            AddComponent(entity, meta);
            AddComponent(entity, new ProjectilePendingDestroy { Reason = ProjectileExpireReason.Impacted });
            SetComponentEnabled<ProjectilePendingDestroy>(entity, false);
            AddBuffer<ProjectileHitHistory>(entity);

            if (authoring.EnableHoming)
            {
                AddComponent(
                    entity,
                    new ProjectileHoming
                    {
                        TargetEntity = Entity.Null,
                        TargetPosition = float3.zero,
                        TurnRateRadians = math.radians(math.max(0f, authoring.TurnRateDegrees)),
                        ActivationDelay = math.max(0f, authoring.HomingActivationDelay),
                        MaxLockAngleRadians = math.radians(math.max(0f, authoring.MaxLockAngleDegrees)),
                        LoseTargetBehavior = authoring.LoseTargetBehavior,
                    }
                );
                SetComponentEnabled<ProjectileHoming>(entity, true);
            }

            if (authoring.EnableDetonation)
            {
                AddComponent(
                    entity,
                    new ProjectileDetonation
                    {
                        Trigger = authoring.DetonationTrigger,
                        Radius = math.max(0f, authoring.DetonationRadius),
                        Filter = new CollisionFilter
                        {
                            BelongsTo = ~0u,
                            CollidesWith =
                                authoring.DetonationCollidesWith == 0u ? ~0u : authoring.DetonationCollidesWith,
                            GroupIndex = 0,
                        },
                        RequireLineOfSight = authoring.RequireLineOfSight ? (byte)1 : (byte)0,
                        LineOfSightFilter = new CollisionFilter
                        {
                            BelongsTo = ~0u,
                            CollidesWith =
                                authoring.LineOfSightCollidesWith == 0u ? ~0u : authoring.LineOfSightCollidesWith,
                            GroupIndex = 0,
                        },
                    }
                );
            }
        }
    }
}
