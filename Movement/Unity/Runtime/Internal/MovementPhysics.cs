using System;
using System.Collections.Generic;
using UnityEngine;
using UnityPhysics = UnityEngine.Physics;

namespace UnityKits.Movement
{
    internal sealed class MovementPhysics
    {
        private const int SmallBufferSize = 8;
        private const int LargeBufferSize = 16;
        private const int OverlapBufferSize = 16;
        private const int SurfacePruneThreshold = 64;
        private const int MaxDepenetrationIterations = 4;
        private const float InitialOverlapDistance = 0.0001f;
        private const float PenetrationOffset = 0.00125f;
        private const float EdgeNormalInwardOffset = 0.005f;
        private const float EdgeNormalRayLift = 0.05f;
        private const float EdgeNormalRayDistance = 0.12f;
        private const float MinHorizontalNormalSq = 0.0001f;

        private readonly CharacterMotor _motor;
        private readonly Dictionary<Collider, MovementSurface> _surfaces = new Dictionary<Collider, MovementSurface>();
        private readonly List<Collider> _staleKeys = new List<Collider>();
        private readonly RaycastHit[] _rawSmall = new RaycastHit[SmallBufferSize];
        private readonly RaycastHit[] _rawLarge = new RaycastHit[LargeBufferSize];
        private readonly Collider[] _rawOverlaps = new Collider[OverlapBufferSize];

        public MovementPhysics(CharacterMotor motor)
        {
            _motor = motor;
        }

        public void ClearSurfaces()
        {
            _surfaces.Clear();
        }

        public bool TryResolvePenetration(Vector3 position, float radius, float capsuleHeight, MovementQueryFilter filter, out Vector3 resolvedPosition)
        {
            resolvedPosition = position;
            var selfCapsule = _motor != null ? _motor.PresenceCapsule : null;
            if (selfCapsule == null || !selfCapsule.enabled)
            {
                return false;
            }

            var halfSegment = Mathf.Max(0f, capsuleHeight * 0.5f - radius);
            var selfRotation = selfCapsule.transform.rotation;
            var current = position;
            var resolved = false;

            for (var iteration = 0; iteration < MaxDepenetrationIterations; iteration++)
            {
                var top = current + Vector3.up * halfSegment;
                var bottom = current - Vector3.up * halfSegment;
                var overlapCount = UnityPhysics.OverlapCapsuleNonAlloc(top, bottom, radius, _rawOverlaps, filter.CollisionLayers, QueryTriggerInteraction.Ignore);
                if (overlapCount <= 0)
                {
                    break;
                }

                var deepestDirection = Vector3.zero;
                var deepestDistance = 0f;
                for (var i = 0; i < overlapCount; i++)
                {
                    var other = _rawOverlaps[i];
                    if (IsIgnoredOrSelf(other))
                    {
                        continue;
                    }

                    if (!UnityPhysics.ComputePenetration(selfCapsule, current, selfRotation, other, other.transform.position, other.transform.rotation, out var separationDirection, out var separationDistance))
                    {
                        continue;
                    }

                    if (separationDistance > deepestDistance)
                    {
                        deepestDistance = separationDistance;
                        deepestDirection = separationDirection;
                    }
                }

                // キャスト形状は SkinWidth 分だけ小さいため、SkinWidth 以内の接触は正常な密着として押し戻さない（壁への継続接触が Enter/Exit に割れるのを防ぐ）
                var excess = deepestDistance - MovementSolver.SkinWidth;
                if (excess <= 0f)
                {
                    break;
                }

                current += deepestDirection * (excess + PenetrationOffset);
                resolved = true;
            }

            resolvedPosition = current;
            return resolved;
        }

        public int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var raw = RawFor(hits.Length);
            var count = UnityPhysics.CapsuleCastNonAlloc(top, bottom, radius, direction, raw, distance, filter.CollisionLayers, QueryTriggerInteraction.Ignore);

            var hasInitialOverlap = false;
            for (var i = 0; i < count; i++)
            {
                if (raw[i].distance <= InitialOverlapDistance && !IsIgnoredOrSelf(raw[i].collider))
                {
                    hasInitialOverlap = true;
                    break;
                }
            }

            var written = 0;

            // 掃引で距離0の初期めり込みが発生した場合のみ、ComputePenetration から信頼できる分離方向を合成する
            if (hasInitialOverlap && hits.Length > 0 && TryComputePenetrationHit(top, bottom, radius, filter, out var penetrationHit))
            {
                hits[written++] = penetrationHit;
            }

            return Convert(raw, count, hits, written, written > 0);
        }

        // 使うのは分離方向だけである。自己形状には実物のコライダーを使うため、計算はキャスト形状より一回り大きい形状での近似になる
        private bool TryComputePenetrationHit(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, out MovementHit hit)
        {
            hit = default;
            var selfCapsule = _motor != null ? _motor.PresenceCapsule : null;
            if (selfCapsule == null || !selfCapsule.enabled)
            {
                return false;
            }

            var overlapCount = UnityPhysics.OverlapCapsuleNonAlloc(top, bottom, radius, _rawOverlaps, filter.CollisionLayers, QueryTriggerInteraction.Ignore);
            var center = (top + bottom) * 0.5f;
            var selfRotation = selfCapsule.transform.rotation;
            Collider deepestCollider = null;
            var deepestDirection = Vector3.zero;
            var deepestDistance = 0f;
            for (var i = 0; i < overlapCount; i++)
            {
                var other = _rawOverlaps[i];
                if (IsIgnoredOrSelf(other))
                {
                    continue;
                }

                if (!UnityPhysics.ComputePenetration(selfCapsule, center, selfRotation, other, other.transform.position, other.transform.rotation, out var separationDirection, out var separationDistance))
                {
                    continue;
                }

                if (separationDistance > deepestDistance)
                {
                    deepestDistance = separationDistance;
                    deepestCollider = other;
                    deepestDirection = separationDirection;
                }
            }

            if (deepestCollider == null)
            {
                return false;
            }

            hit = new MovementHit(ClosestPointOn(deepestCollider, center), deepestDirection, 0f, ResolveSurface(deepestCollider));
            return true;
        }

        private static Vector3 ClosestPointOn(Collider collider, Vector3 position)
        {
            switch (collider)
            {
                case BoxCollider _:
                case SphereCollider _:
                case CapsuleCollider _:
                    return collider.ClosestPoint(position);
                case MeshCollider mesh when mesh.convex:
                    return collider.ClosestPoint(position);
                default:
                    return collider.bounds.ClosestPoint(position);
            }
        }

        public int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var raw = RawFor(hits.Length);
            var count = UnityPhysics.SphereCastNonAlloc(center, radius, direction, raw, distance, filter.CollisionLayers, QueryTriggerInteraction.Ignore);
            return Convert(raw, count, hits, 0, false);
        }

        public Vector3 ResolveSurfaceNormal(MovementHit hit, MovementQueryFilter filter)
        {
            var horizontal = new Vector3(hit.Normal.x, 0f, hit.Normal.z);
            if (horizontal.sqrMagnitude < MinHorizontalNormalSq)
            {
                return hit.Normal;
            }

            // エッジ接触で球面法線が傾いた場合、ヒット点からわずかに内側へずらした下向きショートレイで実天面の法線を取得する
            var inward = -horizontal.normalized;
            var origin = new Vector3(hit.Point.x + inward.x * EdgeNormalInwardOffset, hit.Point.y + EdgeNormalRayLift, hit.Point.z + inward.z * EdgeNormalInwardOffset);
            var count = UnityPhysics.RaycastNonAlloc(new Ray(origin, Vector3.down), _rawSmall, EdgeNormalRayDistance, filter.CollisionLayers, QueryTriggerInteraction.Ignore);

            var hitObject = hit.Surface != null ? hit.Surface.GameObject : null;
            var bestDistance = float.MaxValue;
            var bestNormal = hit.Normal;
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var candidate = _rawSmall[i];
                if (IsIgnoredOrSelf(candidate.collider))
                {
                    continue;
                }

                if (hitObject != null && candidate.collider.gameObject != hitObject)
                {
                    continue;
                }

                if (candidate.distance < bestDistance && candidate.normal.y > bestNormal.y)
                {
                    bestDistance = candidate.distance;
                    bestNormal = candidate.normal;
                    found = true;
                }
            }

            return found ? bestNormal : hit.Normal;
        }

        public int CastRay(Vector3 origin, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var raw = RawFor(hits.Length);
            var count = UnityPhysics.RaycastNonAlloc(new Ray(origin, direction), raw, distance, filter.CollisionLayers, QueryTriggerInteraction.Ignore);
            return Convert(raw, count, hits, 0, false);
        }

        public int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, Span<MovementSurface> surfaces)
        {
            var count = UnityPhysics.OverlapCapsuleNonAlloc(top, bottom, radius, _rawOverlaps, filter.CollisionLayers, QueryTriggerInteraction.Ignore);
            var written = 0;
            for (var i = 0; i < count && written < surfaces.Length; i++)
            {
                var collider = _rawOverlaps[i];
                if (IsIgnoredOrSelf(collider))
                {
                    continue;
                }

                surfaces[written++] = ResolveSurface(collider);
            }

            return written;
        }

        private bool IsIgnoredOrSelf(Collider collider)
        {
            var selfCapsule = _motor != null ? _motor.PresenceCapsule : null;
            if (collider == null || collider == selfCapsule)
            {
                return true;
            }

            if (_motor == null)
            {
                return false;
            }

            var target = collider.gameObject;
            if (target == _motor.gameObject)
            {
                return true;
            }

            if (_motor.IsIgnoringCollision(target))
            {
                return true;
            }

            var attachedBody = collider.attachedRigidbody;
            if (attachedBody != null && _motor.IsIgnoringCollision(attachedBody.gameObject))
            {
                return true;
            }

            var otherMotor = ResolveSurface(collider).Motor;
            return otherMotor != null && otherMotor.IsIgnoringCollision(_motor.gameObject);
        }

        private RaycastHit[] RawFor(int destinationLength)
        {
            return destinationLength <= SmallBufferSize ? _rawSmall : _rawLarge;
        }

        private int Convert(RaycastHit[] raw, int count, Span<MovementHit> hits, int offset, bool skipInitialOverlap)
        {
            var written = offset;
            for (var i = 0; i < count && written < hits.Length; i++)
            {
                var hit = raw[i];
                if (IsIgnoredOrSelf(hit.collider))
                {
                    continue;
                }

                // めり込みの合成ヒットがある場合、掃引側の距離0ヒットは法線が信用できないため捨てる
                if (skipInitialOverlap && hit.distance <= InitialOverlapDistance)
                {
                    continue;
                }

                hits[written++] = new MovementHit(hit.point, hit.normal, hit.distance, ResolveSurface(hit.collider));
            }

            return written;
        }

        private MovementSurface ResolveSurface(Collider collider)
        {
            if (!_surfaces.TryGetValue(collider, out var surface))
            {
                if (_surfaces.Count >= SurfacePruneThreshold)
                {
                    PruneDestroyedSurfaces();
                }

                surface = new MovementSurface(collider);
                _surfaces.Add(collider, surface);
            }

            return surface;
        }

        private void PruneDestroyedSurfaces()
        {
            _staleKeys.Clear();
            foreach (var key in _surfaces.Keys)
            {
                if (key == null)
                {
                    _staleKeys.Add(key);
                }
            }

            for (var i = 0; i < _staleKeys.Count; i++)
            {
                _surfaces.Remove(_staleKeys[i]);
            }

            _staleKeys.Clear();
        }
    }
}
