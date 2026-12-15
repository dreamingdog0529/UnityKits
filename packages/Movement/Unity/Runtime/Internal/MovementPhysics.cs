using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;
using DotsCollider = Unity.Physics.Collider;
using DotsRaycastHit = Unity.Physics.RaycastHit;

namespace UnityKits.Movement
{
    internal sealed unsafe class MovementPhysics : IDisposable
    {
        private const int BufferSize = 16;
        private const int SurfacePruneThreshold = 64;
        private const int MaxDepenetrationIterations = 4;
        private const float InitialOverlapDistance = 0.0001f;
        private const float PenetrationOffset = 0.00125f;
        private const float EdgeNormalInwardOffset = 0.005f;
        private const float EdgeNormalRayLift = 0.05f;
        private const float EdgeNormalRayDistance = 0.12f;
        private const float MinHorizontalNormalSq = 0.0001f;

        private readonly CharacterMotor _motor;
        private readonly Dictionary<Entity, MovementSurface> _surfaces = new Dictionary<Entity, MovementSurface>(32);
        private readonly List<Entity> _staleKeys = new List<Entity>(16);
        private World _cachedWorld;
        private EntityQuery _physicsWorldQuery;
        private bool _hasPhysicsWorldQuery;
        private int _nextSurfacePruneCount = SurfacePruneThreshold;

        public MovementPhysics(CharacterMotor motor)
        {
            _motor = motor;
        }

        public void Dispose()
        {
            DisposePhysicsWorldQuery();
            _surfaces.Clear();
            _staleKeys.Clear();
            _nextSurfacePruneCount = SurfacePruneThreshold;
        }

        public void ClearSurfaces()
        {
            _surfaces.Clear();
            _nextSurfacePruneCount = SurfacePruneThreshold;
        }

        private void DisposePhysicsWorldQuery()
        {
            if (_hasPhysicsWorldQuery)
            {
                if (_cachedWorld != null && _cachedWorld.IsCreated)
                {
                    _physicsWorldQuery.Dispose();
                }

                _physicsWorldQuery = default;
                _hasPhysicsWorldQuery = false;
            }

            _cachedWorld = null;
        }

        private static CollisionFilter CreateFilter(int layerMask)
        {
            return new CollisionFilter
            {
                BelongsTo = ~0u,
                CollidesWith = unchecked((uint)layerMask),
                GroupIndex = 0,
            };
        }

        private bool TryGetCollisionWorld(out CollisionWorld collisionWorld, out World world)
        {
            world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                DisposePhysicsWorldQuery();
                collisionWorld = default;
                return false;
            }

            if (_cachedWorld != world)
            {
                DisposePhysicsWorldQuery();
                _cachedWorld = world;
                _physicsWorldQuery = world.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<PhysicsWorldSingleton>()
                );
                _hasPhysicsWorldQuery = true;
            }

            if (_physicsWorldQuery.IsEmptyIgnoreFilter)
            {
                collisionWorld = default;
                return false;
            }

            collisionWorld = _physicsWorldQuery.GetSingleton<PhysicsWorldSingleton>().CollisionWorld;
            return true;
        }

        public bool TryResolvePenetration(
            Vector3 position,
            float radius,
            float capsuleHeight,
            MovementQueryFilter filter,
            out Vector3 resolvedPosition
        )
        {
            resolvedPosition = position;
            if (_motor == null || !_motor.HasPresence)
            {
                return false;
            }

            if (!TryGetCollisionWorld(out var collisionWorld, out var world))
            {
                return false;
            }

            var current = position;
            var resolved = false;
            var colFilter = CreateFilter(filter.CollisionLayers.value);
            var blob = MotorColliderCache.GetOrCreateCollider(
                world,
                MotorShapeType.Capsule,
                new float3(radius, capsuleHeight * 0.5f, radius),
                radius,
                capsuleHeight,
                0f,
                colFilter
            );
            if (!blob.IsCreated)
            {
                return false;
            }

            for (var iteration = 0; iteration < MaxDepenetrationIterations; iteration++)
            {
                var input = new ColliderDistanceInput
                {
                    Collider = (DotsCollider*)blob.GetUnsafePtr(),
                    Transform = new RigidTransform(quaternion.identity, (float3)current),
                    MaxDistance = 0f,
                };

                var collector = new FixedDistanceCollector(0f);
                collisionWorld.CalculateDistance(input, ref collector);
                if (collector.NumHits <= 0)
                {
                    break;
                }

                var deepestDirection = Vector3.zero;
                var deepestDistance = 0f;
                for (var i = 0; i < collector.NumHits; i++)
                {
                    var hit = collector.Hits[i];
                    if (hit.Distance >= 0f || IsIgnoredOrSelf(hit.Entity, world))
                    {
                        continue;
                    }

                    var penetration = -hit.Distance;
                    if (penetration > deepestDistance)
                    {
                        deepestDistance = penetration;
                        deepestDirection = hit.SurfaceNormal;
                    }
                }

                var excess = deepestDistance - MovementSolver.SkinWidth;
                if (excess <= 0f || deepestDirection.sqrMagnitude < 1e-6f)
                {
                    break;
                }

                current += deepestDirection.normalized * (excess + PenetrationOffset);
                resolved = true;
            }

            resolvedPosition = current;
            return resolved;
        }

        public int CastCapsule(
            Vector3 top,
            Vector3 bottom,
            float radius,
            Vector3 direction,
            float distance,
            MovementQueryFilter filter,
            Span<MovementHit> hits
        )
        {
            if (distance <= 0f || hits.Length == 0 || !TryGetCollisionWorld(out var collisionWorld, out var world))
            {
                return 0;
            }

            var center = (top + bottom) * 0.5f;
            var height = Vector3.Distance(top, bottom) + radius * 2f;
            var mask = filter.CollisionLayers.value;
            var colFilter = CreateFilter(mask);
            var blob = MotorColliderCache.GetOrCreateCollider(
                world,
                MotorShapeType.Capsule,
                new float3(radius, height * 0.5f, radius),
                radius,
                height,
                0f,
                colFilter
            );
            if (!blob.IsCreated)
            {
                return 0;
            }

            var start = (float3)center;
            var input = new ColliderCastInput
            {
                Collider = (DotsCollider*)blob.GetUnsafePtr(),
                Orientation = quaternion.identity,
                Start = start,
                End = start + (float3)direction * distance,
            };

            var collector = new FixedCastCollector(1f);
            collisionWorld.CastCollider(input, ref collector);

            var hasInitialOverlap = false;
            for (var i = 0; i < collector.NumHits; i++)
            {
                var raw = collector.Hits[i];
                if (raw.Fraction * distance <= InitialOverlapDistance && !IsIgnoredOrSelf(raw.Entity, world))
                {
                    hasInitialOverlap = true;
                    break;
                }
            }

            var written = 0;
            if (
                hasInitialOverlap
                && TryComputePenetrationHit(collisionWorld, world, center, radius, height, mask, out var penetrationHit)
            )
            {
                hits[written++] = penetrationHit;
            }

            var skipInitial = written > 0;
            for (var i = 0; i < collector.NumHits && written < hits.Length; i++)
            {
                var raw = collector.Hits[i];
                if (IsIgnoredOrSelf(raw.Entity, world))
                {
                    continue;
                }

                var hitDistance = raw.Fraction * distance;
                if (skipInitial && hitDistance <= InitialOverlapDistance)
                {
                    continue;
                }

                hits[written++] = new MovementHit(
                    raw.Position,
                    raw.SurfaceNormal,
                    hitDistance,
                    ResolveSurface(raw.Entity, world)
                );
            }

            return written;
        }

        private bool TryComputePenetrationHit(
            in CollisionWorld collisionWorld,
            World world,
            Vector3 center,
            float radius,
            float height,
            int mask,
            out MovementHit hit
        )
        {
            hit = default;
            var fullRadius = _motor != null ? _motor.Settings.Radius : radius + MovementSolver.SkinWidth;
            var fullHeight = _motor != null ? _motor.State.CurrentHeight : height;
            var colFilter = CreateFilter(mask);
            var blob = MotorColliderCache.GetOrCreateCollider(
                world,
                MotorShapeType.Capsule,
                new float3(fullRadius, fullHeight * 0.5f, fullRadius),
                fullRadius,
                fullHeight,
                0f,
                colFilter
            );
            if (!blob.IsCreated)
            {
                return false;
            }

            var input = new ColliderDistanceInput
            {
                Collider = (DotsCollider*)blob.GetUnsafePtr(),
                Transform = new RigidTransform(quaternion.identity, (float3)center),
                MaxDistance = 0f,
            };

            var collector = new FixedDistanceCollector(0f);
            collisionWorld.CalculateDistance(input, ref collector);

            var deepestEntity = Entity.Null;
            var deepestDist = 0f;
            var deepestNormal = Vector3.zero;
            var deepestPoint = center;

            for (var i = 0; i < collector.NumHits; i++)
            {
                var d = collector.Hits[i];
                if (d.Distance >= 0f || IsIgnoredOrSelf(d.Entity, world))
                {
                    continue;
                }

                var penetration = -d.Distance;
                if (penetration > deepestDist)
                {
                    deepestDist = penetration;
                    deepestEntity = d.Entity;
                    deepestNormal = d.SurfaceNormal;
                    deepestPoint = d.Position;
                }
            }

            if (deepestEntity == Entity.Null)
            {
                return false;
            }

            hit = new MovementHit(deepestPoint, deepestNormal, 0f, ResolveSurface(deepestEntity, world));
            return true;
        }

        public int CastSphere(
            Vector3 center,
            float radius,
            Vector3 direction,
            float distance,
            MovementQueryFilter filter,
            Span<MovementHit> hits
        )
        {
            if (distance <= 0f || hits.Length == 0 || !TryGetCollisionWorld(out var collisionWorld, out var world))
            {
                return 0;
            }

            var colFilter = CreateFilter(filter.CollisionLayers.value);
            var blob = MotorColliderCache.GetOrCreateCollider(
                world,
                MotorShapeType.Sphere,
                new float3(radius),
                radius,
                radius * 2f,
                0f,
                colFilter
            );
            if (!blob.IsCreated)
            {
                return 0;
            }

            var start = (float3)center;
            var input = new ColliderCastInput
            {
                Collider = (DotsCollider*)blob.GetUnsafePtr(),
                Orientation = quaternion.identity,
                Start = start,
                End = start + (float3)direction * distance,
            };

            var collector = new FixedCastCollector(1f);
            collisionWorld.CastCollider(input, ref collector);

            var written = 0;
            for (var i = 0; i < collector.NumHits && written < hits.Length; i++)
            {
                var raw = collector.Hits[i];
                if (IsIgnoredOrSelf(raw.Entity, world))
                {
                    continue;
                }

                hits[written++] = new MovementHit(
                    raw.Position,
                    raw.SurfaceNormal,
                    raw.Fraction * distance,
                    ResolveSurface(raw.Entity, world)
                );
            }

            return written;
        }

        public Vector3 ResolveSurfaceNormal(MovementHit hit, MovementQueryFilter filter)
        {
            var horizontal = new Vector3(hit.Normal.x, 0f, hit.Normal.z);
            if (horizontal.sqrMagnitude < MinHorizontalNormalSq)
            {
                return hit.Normal;
            }

            if (!TryGetCollisionWorld(out var collisionWorld, out var world))
            {
                return hit.Normal;
            }

            var inward = -horizontal.normalized;
            var origin = new Vector3(
                hit.Point.x + inward.x * EdgeNormalInwardOffset,
                hit.Point.y + EdgeNormalRayLift,
                hit.Point.z + inward.z * EdgeNormalInwardOffset
            );
            var start = (float3)origin;
            var input = new RaycastInput
            {
                Start = start,
                End = start + new float3(0f, -EdgeNormalRayDistance, 0f),
                Filter = CreateFilter(filter.CollisionLayers.value),
            };

            var collector = new FixedRayCollector(1f);
            collisionWorld.CastRay(input, ref collector);

            var hitEntity = hit.Surface != null ? hit.Surface.Entity : Entity.Null;
            var bestDistance = float.MaxValue;
            var bestNormal = hit.Normal;
            var found = false;

            for (var i = 0; i < collector.NumHits; i++)
            {
                var candidate = collector.Hits[i];
                if (IsIgnoredOrSelf(candidate.Entity, world))
                {
                    continue;
                }

                if (hitEntity != Entity.Null && candidate.Entity != hitEntity)
                {
                    continue;
                }

                var candidateDistance = candidate.Fraction * EdgeNormalRayDistance;
                if (candidateDistance < bestDistance && candidate.SurfaceNormal.y > bestNormal.y)
                {
                    bestDistance = candidateDistance;
                    bestNormal = candidate.SurfaceNormal;
                    found = true;
                }
            }

            return found ? bestNormal : hit.Normal;
        }

        public int CastRay(
            Vector3 origin,
            Vector3 direction,
            float distance,
            MovementQueryFilter filter,
            Span<MovementHit> hits
        )
        {
            if (distance <= 0f || hits.Length == 0 || !TryGetCollisionWorld(out var collisionWorld, out var world))
            {
                return 0;
            }

            var start = (float3)origin;
            var input = new RaycastInput
            {
                Start = start,
                End = start + (float3)direction * distance,
                Filter = CreateFilter(filter.CollisionLayers.value),
            };

            var collector = new FixedRayCollector(1f);
            collisionWorld.CastRay(input, ref collector);

            var written = 0;
            for (var i = 0; i < collector.NumHits && written < hits.Length; i++)
            {
                var raw = collector.Hits[i];
                if (IsIgnoredOrSelf(raw.Entity, world))
                {
                    continue;
                }

                hits[written++] = new MovementHit(
                    raw.Position,
                    raw.SurfaceNormal,
                    raw.Fraction * distance,
                    ResolveSurface(raw.Entity, world)
                );
            }

            return written;
        }

        public int OverlapCapsule(
            Vector3 top,
            Vector3 bottom,
            float radius,
            MovementQueryFilter filter,
            Span<MovementSurface> surfaces
        )
        {
            if (surfaces.Length == 0 || !TryGetCollisionWorld(out var collisionWorld, out var world))
            {
                return 0;
            }

            var center = (top + bottom) * 0.5f;
            var height = Vector3.Distance(top, bottom) + radius * 2f;
            var colFilter = CreateFilter(filter.CollisionLayers.value);
            var blob = MotorColliderCache.GetOrCreateCollider(
                world,
                MotorShapeType.Capsule,
                new float3(radius, height * 0.5f, radius),
                radius,
                height,
                0f,
                colFilter
            );
            if (!blob.IsCreated)
            {
                return 0;
            }

            var input = new ColliderDistanceInput
            {
                Collider = (DotsCollider*)blob.GetUnsafePtr(),
                Transform = new RigidTransform(quaternion.identity, (float3)center),
                MaxDistance = 0f,
            };

            var collector = new FixedDistanceCollector(0f);
            collisionWorld.CalculateDistance(input, ref collector);

            var written = 0;
            for (var i = 0; i < collector.NumHits && written < surfaces.Length; i++)
            {
                var raw = collector.Hits[i];
                if (raw.Distance >= 0f || IsIgnoredOrSelf(raw.Entity, world))
                {
                    continue;
                }

                surfaces[written++] = ResolveSurface(raw.Entity, world);
            }

            return written;
        }

        private bool IsIgnoredOrSelf(Entity entity, World world)
        {
            if (entity == Entity.Null)
            {
                return true;
            }

            if (_motor == null)
            {
                return false;
            }

            if (entity == _motor.PresenceEntity)
            {
                return true;
            }

            var surface = ResolveSurface(entity, world);
            if (surface.Motor == _motor)
            {
                return true;
            }

            var target = surface.GameObject;
            if (target != null)
            {
                if (target == _motor.gameObject || _motor.IsIgnoringCollision(target))
                {
                    return true;
                }
            }

            var otherMotor = surface.Motor;
            return otherMotor != null && otherMotor.IsIgnoringCollision(_motor.gameObject);
        }

        private MovementSurface ResolveSurface(Entity entity, World world)
        {
            if (_surfaces.TryGetValue(entity, out var surface))
            {
                if (surface.IsAlive)
                {
                    return surface;
                }

                _surfaces.Remove(entity);
            }

            if (_surfaces.Count >= _nextSurfacePruneCount)
            {
                PruneDestroyedSurfaces();
            }

            surface = new MovementSurface(world, entity);
            _surfaces.Add(entity, surface);
            return surface;
        }

        private void PruneDestroyedSurfaces()
        {
            _staleKeys.Clear();
            foreach (var kv in _surfaces)
            {
                if (!kv.Value.IsAlive)
                {
                    _staleKeys.Add(kv.Key);
                }
            }

            for (var i = 0; i < _staleKeys.Count; i++)
            {
                _surfaces.Remove(_staleKeys[i]);
            }

            _staleKeys.Clear();
            _nextSurfacePruneCount = _surfaces.Count + SurfacePruneThreshold;
        }

        private static bool IsNonSolid(in Unity.Physics.Material material)
        {
            return material.CollisionResponse == CollisionResponsePolicy.RaiseTriggerEvents
                || material.CollisionResponse == CollisionResponsePolicy.None;
        }

        private struct FixedCastCollector : ICollector<ColliderCastHit>
        {
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; private set; }
            public int NumHits => Hits.Length;
            public FixedList4096Bytes<ColliderCastHit> Hits;

            public FixedCastCollector(float maxFraction)
            {
                MaxFraction = maxFraction;
                Hits = default;
            }

            public bool AddHit(ColliderCastHit hit)
            {
                if (Hits.Length >= BufferSize || IsNonSolid(hit.Material))
                {
                    return false;
                }

                Hits.Add(hit);
                return true;
            }
        }

        private struct FixedRayCollector : ICollector<DotsRaycastHit>
        {
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; private set; }
            public int NumHits => Hits.Length;
            public FixedList4096Bytes<DotsRaycastHit> Hits;

            public FixedRayCollector(float maxFraction)
            {
                MaxFraction = maxFraction;
                Hits = default;
            }

            public bool AddHit(DotsRaycastHit hit)
            {
                if (Hits.Length >= BufferSize || IsNonSolid(hit.Material))
                {
                    return false;
                }

                Hits.Add(hit);
                return true;
            }
        }

        private struct FixedDistanceCollector : ICollector<DistanceHit>
        {
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; private set; }
            public int NumHits => Hits.Length;
            public FixedList4096Bytes<DistanceHit> Hits;

            public FixedDistanceCollector(float maxDistance)
            {
                MaxFraction = maxDistance;
                Hits = default;
            }

            public bool AddHit(DistanceHit hit)
            {
                if (Hits.Length >= BufferSize || IsNonSolid(hit.Material))
                {
                    return false;
                }

                Hits.Add(hit);
                return true;
            }
        }
    }
}
