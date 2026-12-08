using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

namespace UnityKits.Projectiles
{
    public sealed class ProjectileAuthoring : MonoBehaviour
    {
        [Header("Motion")]
        public float InitialSpeed = 40f;

        public Vector3 Gravity = Vector3.zero;

        public float Drag;

        public float MaxSpeed;

        public bool OrientToVelocity = true;

        [Header("Shape")]
        public float Radius = 0.05f;

        public float TargetRadius = 0.05f;

        public float RadiusGrowthRate;

        public bool SyncTransformScale;

        [Header("Lifetime")]
        public float MaxLifetime = 3f;

        public float MaxDistance;

        [Header("Collision")]
        public uint BelongsTo = ~0u;

        public uint CollidesWith = ~0u;

        public int MaxBounces;

        public float Restitution = 0.8f;

        public float BounceDamping;

        public uint BounceLayerMask;

        public int MaxPierces;

        public float PierceSpeedRetention = 1f;

        public uint PierceLayerMask;

        [Header("Meta")]
        public float IgnoreOwnerDuration = 0.1f;

        public uint Faction;

        public int PayloadId;

        [Header("Homing")]
        public bool EnableHoming;

        public float TurnRateDegrees = 180f;

        public float HomingActivationDelay;

        public float MaxLockAngleDegrees = 120f;

        public HomingLostBehavior LoseTargetBehavior = HomingLostBehavior.ContinueStraight;

        [Header("Detonation")]
        public bool EnableDetonation;

        public DetonationTrigger DetonationTrigger = DetonationTrigger.OnExpire;

        public float DetonationRadius = 5f;

        public uint DetonationCollidesWith = ~0u;

        public bool RequireLineOfSight;

        public uint LineOfSightCollidesWith = ~0u;

        public ProjectileDesc ToDesc(float3 position, float3 direction)
        {
            var safePos = ProjectileSweepKernel.SanitizeFinite(position, float3.zero);
            var safeDir = ProjectileSweepKernel.SanitizeFinite(direction, new float3(0f, 0f, 1f));
            var dir = math.normalizesafe(safeDir, new float3(0f, 0f, 1f));
            var radius = math.max(0f, ProjectileSweepKernel.SanitizeFinite(Radius, 0f));
            var growthRate = math.max(0f, ProjectileSweepKernel.SanitizeFinite(RadiusGrowthRate, 0f));
            var rawTarget = math.max(0f, ProjectileSweepKernel.SanitizeFinite(TargetRadius, radius));
            var targetRadius = growthRate > 0f ? rawTarget : (rawTarget > 0f ? rawTarget : radius);
            return new ProjectileDesc
            {
                Position = safePos,
                Velocity = dir * math.max(0f, ProjectileSweepKernel.SanitizeFinite(InitialSpeed, 0f)),
                Gravity = ProjectileSweepKernel.SanitizeFinite(Gravity, float3.zero),
                Drag = math.max(0f, ProjectileSweepKernel.SanitizeFinite(Drag, 0f)),
                MaxSpeed = math.max(0f, ProjectileSweepKernel.SanitizeFinite(MaxSpeed, 0f)),
                Radius = radius,
                TargetRadius = targetRadius,
                RadiusGrowthRate = growthRate,
                SyncTransformScale = SyncTransformScale,
                MaxLifetime = math.max(0f, ProjectileSweepKernel.SanitizeFinite(MaxLifetime, 0f)),
                MaxDistance = math.max(0f, ProjectileSweepKernel.SanitizeFinite(MaxDistance, 0f)),
                MaxBounces = math.max(0, MaxBounces),
                Restitution = math.clamp(ProjectileSweepKernel.SanitizeFinite(Restitution, 0f), 0f, 1f),
                BounceDamping = math.clamp(ProjectileSweepKernel.SanitizeFinite(BounceDamping, 0f), 0f, 1f),
                BounceLayerMask = BounceLayerMask,
                MaxPierces = math.max(0, MaxPierces),
                PierceSpeedRetention = math.clamp(
                    ProjectileSweepKernel.SanitizeFinite(PierceSpeedRetention, 1f),
                    0f,
                    1f
                ),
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
                IgnoreOwnerDuration = math.max(0f, ProjectileSweepKernel.SanitizeFinite(IgnoreOwnerDuration, 0f)),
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
            if (collision.RemainingPierces > 0)
            {
                AddBuffer<ProjectileHitHistory>(entity);
            }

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
