using System;
using System.Collections.Generic;
using UnityEngine;
using UnityKits.Movement.PhysXBridge;

namespace UnityKits.Movement
{
    internal sealed class MovementPhysics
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
        private readonly Dictionary<Collider, MovementSurface> _surfaces = new Dictionary<Collider, MovementSurface>(32);
        private readonly List<Collider> _staleKeys = new List<Collider>(16);
        private readonly MirroredHit[] _rawHits = new MirroredHit[BufferSize];
        private readonly MirroredHit[] _rawOverlaps = new MirroredHit[BufferSize];
        private readonly MirroredHit[] _rawRays = new MirroredHit[8];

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

            var current = position;
            var resolved = false;
            var mask = filter.CollisionLayers.value;

            for (var iteration = 0; iteration < MaxDepenetrationIterations; iteration++)
            {
                var count = PhysXMirrorQuery.OverlapCapsuleDistance(current, radius, capsuleHeight, mask, _rawOverlaps);
                if (count <= 0)
                {
                    break;
                }

                var deepestDirection = Vector3.zero;
                var deepestDistance = 0f;
                for (var i = 0; i < count; i++)
                {
                    var hit = _rawOverlaps[i];
                    if (IsIgnoredOrSelf(hit.Collider))
                    {
                        continue;
                    }

                    if (hit.Distance > deepestDistance)
                    {
                        deepestDistance = hit.Distance;
                        deepestDirection = hit.Normal;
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

        public int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var mask = filter.CollisionLayers.value;
            var count = PhysXMirrorQuery.CastCapsule(top, bottom, radius, direction, distance, mask, _rawHits);

            var hasInitialOverlap = false;
            for (var i = 0; i < count; i++)
            {
                if (_rawHits[i].Distance <= InitialOverlapDistance && !IsIgnoredOrSelf(_rawHits[i].Collider))
                {
                    hasInitialOverlap = true;
                    break;
                }
            }

            var written = 0;
            if (hasInitialOverlap && hits.Length > 0 && TryComputePenetrationHit((top + bottom) * 0.5f, radius, Vector3.Distance(top, bottom) + radius * 2f, mask, out var penetrationHit))
            {
                hits[written++] = penetrationHit;
            }

            var skipInitial = written > 0;
            for (var i = 0; i < count && written < hits.Length; i++)
            {
                var raw = _rawHits[i];
                if (IsIgnoredOrSelf(raw.Collider))
                {
                    continue;
                }

                if (skipInitial && raw.Distance <= InitialOverlapDistance)
                {
                    continue;
                }

                hits[written++] = new MovementHit(raw.Point, raw.Normal, raw.Distance, ResolveSurface(raw.Collider));
            }

            return written;
        }

        private bool TryComputePenetrationHit(Vector3 center, float radius, float height, int mask, out MovementHit hit)
        {
            hit = default;
            var fullRadius = _motor != null ? _motor.Settings.Radius : radius + MovementSolver.SkinWidth;
            var fullHeight = _motor != null ? _motor.State.CurrentHeight : height;
            var count = PhysXMirrorQuery.OverlapCapsuleDistance(center, fullRadius, fullHeight, mask, _rawOverlaps);

            Collider deepestCol = null;
            var deepestDist = 0f;
            var deepestNormal = Vector3.zero;
            var deepestPoint = center;

            for (var i = 0; i < count; i++)
            {
                var d = _rawOverlaps[i];
                if (IsIgnoredOrSelf(d.Collider))
                {
                    continue;
                }

                if (d.Distance > deepestDist)
                {
                    deepestDist = d.Distance;
                    deepestCol = d.Collider;
                    deepestNormal = d.Normal;
                    deepestPoint = d.Point;
                }
            }

            if (deepestCol == null)
            {
                return false;
            }

            hit = new MovementHit(deepestPoint, deepestNormal, 0f, ResolveSurface(deepestCol));
            return true;
        }

        public int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var count = PhysXMirrorQuery.CastSphere(center, radius, direction, distance, filter.CollisionLayers.value, _rawHits);
            var written = 0;
            for (var i = 0; i < count && written < hits.Length; i++)
            {
                var raw = _rawHits[i];
                if (IsIgnoredOrSelf(raw.Collider))
                {
                    continue;
                }

                hits[written++] = new MovementHit(raw.Point, raw.Normal, raw.Distance, ResolveSurface(raw.Collider));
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

            var inward = -horizontal.normalized;
            var origin = new Vector3(hit.Point.x + inward.x * EdgeNormalInwardOffset, hit.Point.y + EdgeNormalRayLift, hit.Point.z + inward.z * EdgeNormalInwardOffset);
            var count = PhysXMirrorQuery.CastRay(origin, Vector3.down, EdgeNormalRayDistance, filter.CollisionLayers.value, _rawRays);

            var hitObject = hit.Surface != null ? hit.Surface.GameObject : null;
            var bestDistance = float.MaxValue;
            var bestNormal = hit.Normal;
            var found = false;

            for (var i = 0; i < count; i++)
            {
                var candidate = _rawRays[i];
                if (IsIgnoredOrSelf(candidate.Collider))
                {
                    continue;
                }

                if (hitObject != null && candidate.Collider.gameObject != hitObject)
                {
                    continue;
                }

                if (candidate.Distance < bestDistance && candidate.Normal.y > bestNormal.y)
                {
                    bestDistance = candidate.Distance;
                    bestNormal = candidate.Normal;
                    found = true;
                }
            }

            return found ? bestNormal : hit.Normal;
        }

        public int CastRay(Vector3 origin, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var count = PhysXMirrorQuery.CastRay(origin, direction, distance, filter.CollisionLayers.value, _rawHits);
            var written = 0;
            for (var i = 0; i < count && written < hits.Length; i++)
            {
                var raw = _rawHits[i];
                if (IsIgnoredOrSelf(raw.Collider))
                {
                    continue;
                }

                hits[written++] = new MovementHit(raw.Point, raw.Normal, raw.Distance, ResolveSurface(raw.Collider));
            }

            return written;
        }

        public int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, Span<MovementSurface> surfaces)
        {
            var center = (top + bottom) * 0.5f;
            var height = Vector3.Distance(top, bottom) + radius * 2f;
            var count = PhysXMirrorQuery.OverlapCapsuleDistance(center, radius, height, filter.CollisionLayers.value, _rawOverlaps);
            var written = 0;
            for (var i = 0; i < count && written < surfaces.Length; i++)
            {
                var col = _rawOverlaps[i].Collider;
                if (IsIgnoredOrSelf(col))
                {
                    continue;
                }

                surfaces[written++] = ResolveSurface(col);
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
