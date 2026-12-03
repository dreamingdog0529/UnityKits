using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class PhysXMovementBackend : IMovementBackend
    {
        private const int SmallBufferSize = 8;

        private const float InitialOverlapDistance = 0.0001f;
        private const int LargeBufferSize = 16;

        private readonly CapsuleCollider _self;
        private readonly ISet<Collider> _ignoreSet;
        private readonly Dictionary<Collider, PhysXSurface> _surfaces = new Dictionary<Collider, PhysXSurface>();
        private readonly RaycastHit[] _rawSmall = new RaycastHit[SmallBufferSize];
        private readonly RaycastHit[] _rawLarge = new RaycastHit[LargeBufferSize];
        private readonly Collider[] _rawOverlaps = new Collider[SmallBufferSize];

        public PhysXMovementBackend(CapsuleCollider self, ISet<Collider> ignoreSet)
        {
            _self = self;
            _ignoreSet = ignoreSet;
        }

        public int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MotorSettings settings, MotorHit[] hits)
        {
            var written = 0;

            // 開始時点でめり込んでいる相手は分離方向を距離0のヒットとして先に置く。掃引だけでは法線が進行方向の逆向きになり、分離方向として信用できないため
            if (hits.Length > 0 && TryComputePenetrationHit(top, bottom, radius, settings, out var penetrationHit))
            {
                hits[written++] = penetrationHit;
            }

            var raw = RawFor(hits.Length);
            var count = Physics.CapsuleCastNonAlloc(top, bottom, radius, direction, raw, distance, settings.CollisionLayers, QueryTriggerInteraction.Ignore);
            return Convert(raw, count, hits, written, written > 0);
        }

        // 使うのは分離方向だけである。自己形状には実物のコライダーを使うため、計算はキャスト形状より一回り大きい形状での近似になる
        private bool TryComputePenetrationHit(Vector3 top, Vector3 bottom, float radius, MotorSettings settings, out MotorHit hit)
        {
            hit = default;
            var overlapCount = Physics.OverlapCapsuleNonAlloc(top, bottom, radius, _rawOverlaps, settings.CollisionLayers, QueryTriggerInteraction.Ignore);
            var center = (top + bottom) * 0.5f;
            var selfRotation = _self.transform.rotation;
            Collider deepestCollider = null;
            var deepestDirection = Vector3.zero;
            var deepestDistance = 0f;
            for (var i = 0; i < overlapCount; i++)
            {
                var other = _rawOverlaps[i];
                if (other == _self || _ignoreSet.Contains(other))
                {
                    continue;
                }

                if (!Physics.ComputePenetration(_self, center, selfRotation, other, other.transform.position, other.transform.rotation, out var separationDirection, out var separationDistance))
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

            hit = new MotorHit(deepestCollider.ClosestPoint(center), deepestDirection, 0f, ResolveSurface(deepestCollider));
            return true;
        }

        public int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, MotorSettings settings, MotorHit[] hits)
        {
            var raw = RawFor(hits.Length);
            var count = Physics.SphereCastNonAlloc(center, radius, direction, raw, distance, settings.CollisionLayers, QueryTriggerInteraction.Ignore);
            return Convert(raw, count, hits, 0, false);
        }

        public int CastRay(Vector3 origin, Vector3 direction, float distance, MotorSettings settings, MotorHit[] hits)
        {
            var raw = RawFor(hits.Length);
            var count = Physics.RaycastNonAlloc(new Ray(origin, direction), raw, distance, settings.CollisionLayers, QueryTriggerInteraction.Ignore);
            return Convert(raw, count, hits, 0, false);
        }

        public int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MotorSettings settings, IMotorSurface[] surfaces)
        {
            var count = Physics.OverlapCapsuleNonAlloc(top, bottom, radius, _rawOverlaps, settings.CollisionLayers, QueryTriggerInteraction.Ignore);
            var written = 0;
            for (var i = 0; i < count && written < surfaces.Length; i++)
            {
                var collider = _rawOverlaps[i];
                if (collider == _self || _ignoreSet.Contains(collider))
                {
                    continue;
                }

                surfaces[written++] = ResolveSurface(collider);
            }

            return written;
        }

        public void AttachPresence(Vector3 position, float radius, float capsuleHeight) { }

        public void UpdatePresence(Vector3 position, float capsuleHeight) { }

        public void DetachPresence() { }

        private RaycastHit[] RawFor(int destinationLength)
        {
            return destinationLength <= SmallBufferSize ? _rawSmall : _rawLarge;
        }

        private int Convert(RaycastHit[] raw, int count, MotorHit[] hits, int offset, bool skipInitialOverlap)
        {
            var written = offset;
            for (var i = 0; i < count && written < hits.Length; i++)
            {
                var hit = raw[i];
                if (hit.collider == _self || _ignoreSet.Contains(hit.collider))
                {
                    continue;
                }

                // めり込みの合成ヒットがある場合、掃引側の距離0ヒットは法線が信用できないため捨てる
                if (skipInitialOverlap && hit.distance <= InitialOverlapDistance)
                {
                    continue;
                }

                hits[written++] = new MotorHit(hit.point, hit.normal, hit.distance, ResolveSurface(hit.collider));
            }

            return written;
        }

        private PhysXSurface ResolveSurface(Collider collider)
        {
            if (!_surfaces.TryGetValue(collider, out var surface))
            {
                surface = new PhysXSurface(collider);
                _surfaces.Add(collider, surface);
            }

            return surface;
        }
    }

    internal sealed class PhysXSurface : IMotorSurface
    {
        private readonly Collider _collider;
        private SlopeThresholdCache _slopeThreshold;
        private Rigidbody _platformBody;
        private PhysXPlatformBody _platform;

        public PhysXSurface(Collider collider)
        {
            _collider = collider;
        }

        public Collider Collider => _collider;

        // 解決結果は抱え込まず毎回解決する。モーターが後から付いた場合にも追随するため
        public CharacterMotor OtherMotor => _collider != null ? _collider.GetComponent<CharacterMotor>() : null;

        public float GetSlopeLimitDegrees(MotorSettings settings)
        {
            return GroundProbe.EffectiveLimit(_collider, settings);
        }

        public float GetSlopeLimitCos(MotorSettings settings)
        {
            return _slopeThreshold.Cos(GetSlopeLimitDegrees(settings));
        }

        public bool IsWithinSlopeLimit(Vector3 normal, MotorSettings settings)
        {
            return MotorMath.IsWithinSlopeLimit(normal, GetSlopeLimitCos(settings));
        }

        public IPlatformBody Platform
        {
            get
            {
                var body = _collider != null ? _collider.attachedRigidbody : null;
                if (body == null)
                {
                    return null;
                }

                if (_platform == null || _platformBody != body)
                {
                    _platformBody = body;
                    _platform = new PhysXPlatformBody(body);
                }

                return _platform;
            }
        }

        public bool HasDynamicBody
        {
            get
            {
                var body = _collider != null ? _collider.attachedRigidbody : null;
                return body != null && !body.isKinematic;
            }
        }

        public float BodyMass => _collider.attachedRigidbody.mass;

        public Vector3 GetPointVelocity(Vector3 point)
        {
            return _collider.attachedRigidbody.GetPointVelocity(point);
        }

        public void ApplyImpulseAtPoint(Vector3 impulse, Vector3 point)
        {
            _collider.attachedRigidbody.AddForceAtPosition(impulse, point, ForceMode.Impulse);
        }

        public void ApplyForce(Vector3 force)
        {
            _collider.attachedRigidbody.AddForce(force, ForceMode.Force);
        }
    }

    internal sealed class PhysXPlatformBody : IPlatformBody
    {
        private readonly Rigidbody _body;

        public PhysXPlatformBody(Rigidbody body)
        {
            _body = body;
        }

        public Vector3 Position => _body.position;
        public Quaternion Rotation => _body.rotation;
    }
}
