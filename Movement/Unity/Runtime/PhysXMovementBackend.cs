using System;
using System.Collections.Generic;
using UnityEngine;
using UnityPhysics = UnityEngine.Physics;

namespace UnityKits.Movement.Physics
{
    internal sealed class PhysXMovementBackend : IMovementBackend
    {
        private const int SmallBufferSize = 8;
        private const int LargeBufferSize = 16;
        private const int OverlapBufferSize = 16;
        private const int SurfacePruneThreshold = 64;
        private const float InitialOverlapDistance = 0.0001f;

        private readonly CharacterMotor _motor;
        private readonly Dictionary<Collider, PhysXSurface> _surfaces = new Dictionary<Collider, PhysXSurface>();
        private readonly List<Collider> _staleKeys = new List<Collider>();
        private readonly RaycastHit[] _rawSmall = new RaycastHit[SmallBufferSize];
        private readonly RaycastHit[] _rawLarge = new RaycastHit[LargeBufferSize];
        private readonly Collider[] _rawOverlaps = new Collider[OverlapBufferSize];

        private Rigidbody _body;
        private CapsuleCollider _capsule;

        public PhysXMovementBackend(CharacterMotor motor)
        {
            _motor = motor;
        }

        public void AttachPresence(Vector3 position, Quaternion rotation, float radius, float height)
        {
            var host = _motor != null ? _motor.gameObject : null;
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
            _capsule.radius = radius;
            _capsule.height = height;
            _capsule.center = Vector3.zero;
            _capsule.enabled = true;
        }

        public void SyncPose(Vector3 position, Quaternion rotation, float height)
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

        public void DetachPresence()
        {
            if (_capsule != null)
            {
                _capsule.enabled = false;
            }

            _surfaces.Clear();
        }

        public void Dispose()
        {
            DetachPresence();
            _surfaces.Clear();
        }

        public int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var written = 0;

            // 開始時点でめり込んでいる相手は分離方向を距離0のヒットとして先に置く。掃引だけでは法線が進行方向の逆向きになり、分離方向として信用できないため
            if (hits.Length > 0 && TryComputePenetrationHit(top, bottom, radius, filter, out var penetrationHit))
            {
                hits[written++] = penetrationHit;
            }

            var raw = RawFor(hits.Length);
            var count = UnityPhysics.CapsuleCastNonAlloc(top, bottom, radius, direction, raw, distance, filter.CollisionLayers, QueryTriggerInteraction.Ignore);
            return Convert(raw, count, hits, written, written > 0);
        }

        // 使うのは分離方向だけである。自己形状には実物のコライダーを使うため、計算はキャスト形状より一回り大きい形状での近似になる
        private bool TryComputePenetrationHit(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, out MovementHit hit)
        {
            hit = default;
            if (_capsule == null || !_capsule.enabled)
            {
                return false;
            }

            var overlapCount = UnityPhysics.OverlapCapsuleNonAlloc(top, bottom, radius, _rawOverlaps, filter.CollisionLayers, QueryTriggerInteraction.Ignore);
            var center = (top + bottom) * 0.5f;
            var selfRotation = _capsule.transform.rotation;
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

                if (!UnityPhysics.ComputePenetration(_capsule, center, selfRotation, other, other.transform.position, other.transform.rotation, out var separationDirection, out var separationDistance))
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

        public int CastRay(Vector3 origin, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var raw = RawFor(hits.Length);
            var count = UnityPhysics.RaycastNonAlloc(new Ray(origin, direction), raw, distance, filter.CollisionLayers, QueryTriggerInteraction.Ignore);
            return Convert(raw, count, hits, 0, false);
        }

        public int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, Span<IMovementSurface> surfaces)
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
            if (collider == null || collider == _capsule)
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
            return attachedBody != null && _motor.IsIgnoringCollision(attachedBody.gameObject);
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

        private PhysXSurface ResolveSurface(Collider collider)
        {
            if (!_surfaces.TryGetValue(collider, out var surface))
            {
                if (_surfaces.Count >= SurfacePruneThreshold)
                {
                    PruneDestroyedSurfaces();
                }

                surface = new PhysXSurface(collider);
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

    internal sealed class PhysXSurface : IMovementSurface
    {
        private readonly Collider _collider;
        private readonly GameObject _gameObject;
        private readonly CharacterMotor _motor;
        private readonly SlopeLimitOverride _slopeOverride;

        public PhysXSurface(Collider collider)
        {
            _collider = collider;
            if (collider != null)
            {
                _gameObject = collider.gameObject;
                _gameObject.TryGetComponent(out _motor);
                _gameObject.TryGetComponent(out _slopeOverride);
            }
        }

        public GameObject GameObject => _gameObject;

        public CharacterMotor Motor => _motor;

        public float? SlopeLimitOverrideDegrees => _slopeOverride != null ? _slopeOverride.SlopeLimitDegrees : null;

        public bool TryGetPlatformPose(out Vector3 position, out Quaternion rotation)
        {
            var body = _collider != null ? _collider.attachedRigidbody : null;
            if (body == null)
            {
                position = default;
                rotation = Quaternion.identity;
                return false;
            }

            position = body.position;
            rotation = body.rotation;
            return true;
        }

        public bool HasDynamicBody
        {
            get
            {
                var body = _collider != null ? _collider.attachedRigidbody : null;
                return body != null && !body.isKinematic;
            }
        }

        public float BodyMass
        {
            get
            {
                var body = _collider != null ? _collider.attachedRigidbody : null;
                return body != null ? body.mass : 0f;
            }
        }

        public Vector3 GetPointVelocity(Vector3 worldPoint)
        {
            var body = _collider != null ? _collider.attachedRigidbody : null;
            return body != null ? body.GetPointVelocity(worldPoint) : Vector3.zero;
        }

        public void ApplyImpulseAtPoint(Vector3 impulse, Vector3 worldPoint)
        {
            var body = _collider != null ? _collider.attachedRigidbody : null;
            if (body != null)
            {
                body.AddForceAtPosition(impulse, worldPoint, ForceMode.Impulse);
            }
        }

        public void ApplyForce(Vector3 force)
        {
            var body = _collider != null ? _collider.attachedRigidbody : null;
            if (body != null)
            {
                body.AddForce(force, ForceMode.Force);
            }
        }
    }
}
