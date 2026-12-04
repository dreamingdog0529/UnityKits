using System;
using UnityEngine;
using UnityKits.Movement.Physics;

namespace UnityKits.Movement
{
    public readonly struct GroundInfo : IEquatable<GroundInfo>
    {
        public GroundInfo(bool found, Vector3 point, Vector3 normal, GameObject gameObject, float slopeDegrees, bool isWalkable)
            : this(found, point, normal, gameObject, slopeDegrees, isWalkable, null) { }

        internal GroundInfo(bool found, Vector3 point, Vector3 normal, GameObject gameObject, float slopeDegrees, bool isWalkable, IMovementSurface surface)
        {
            Found = found;
            Point = point;
            Normal = normal;
            GameObject = gameObject;
            SlopeDegrees = slopeDegrees;
            IsWalkable = isWalkable;
            Surface = surface;
        }

        public bool Found { get; }

        public Vector3 Point { get; }

        public Vector3 Normal { get; }

        public GameObject GameObject { get; }

        public float SlopeDegrees { get; }

        public bool IsWalkable { get; }

        internal IMovementSurface Surface { get; }

        public static GroundInfo None => new GroundInfo(false, Vector3.zero, Vector3.up, null, 0f, false);

        public bool Equals(GroundInfo other)
        {
            return Found == other.Found && Point.Equals(other.Point) && Normal.Equals(other.Normal) && GameObject == other.GameObject && SlopeDegrees.Equals(other.SlopeDegrees) && IsWalkable == other.IsWalkable;
        }

        public override bool Equals(object obj)
        {
            return obj is GroundInfo other && Equals(other);
        }

        public override int GetHashCode()
        {
            var objectHash = GameObject != null ? GameObject.GetHashCode() : 0;
            return HashCode.Combine(Found, Point, Normal, objectHash, SlopeDegrees, IsWalkable);
        }

        public static bool operator ==(GroundInfo left, GroundInfo right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(GroundInfo left, GroundInfo right)
        {
            return !left.Equals(right);
        }
    }

    internal sealed class GroundProbe
    {
        internal const float ProbeDistance = 0.3f;

        private const float Lift = 0.05f;
        private const float RadiusShrink = 0.01f;
        private const float InitialOverlapDistance = 0.0001f;
        private const float AboveFeetBaseMargin = 0.02f;
        private const int HitBufferSize = 8;

        private readonly MovementHit[] _hits = new MovementHit[HitBufferSize];

        public GroundInfo Probe(IMovementBackend backend, Vector3 capsuleCenter, float radius, float height, float probeDistance, MotorSettings settings)
        {
            var filter = new MovementQueryFilter(settings.CollisionLayers);
            var bottomCenter = capsuleCenter - Vector3.up * (height * 0.5f - radius);
            var origin = bottomCenter + Vector3.up * Lift;
            var count = backend.CastSphere(origin, radius - RadiusShrink, Vector3.down, probeDistance + Lift, filter, _hits);

            var feetY = capsuleCenter.y - height * 0.5f;
            var bestWalkable = -1;
            var bestWalkableDistance = float.MaxValue;
            var bestAny = -1;
            var bestAnyDistance = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var candidate = _hits[i];

                // 始点ですでに重なっているヒットは候補にしない。法線も接地点も信用できず、横にいる相手のカプセルを地面と誤認してしまうため
                if (candidate.Distance <= InitialOverlapDistance)
                {
                    continue;
                }

                // 接地点が足元より大きく上にあるヒットは候補にしない。横の角や縁へのめり込み由来であるため
                var slopeLimitCos = MotorMath.EffectiveSlopeLimitCos(candidate.Surface, settings);
                var tolerance = radius * (1f - slopeLimitCos) + AboveFeetBaseMargin;
                if (candidate.Point.y > feetY + tolerance)
                {
                    continue;
                }

                if (candidate.Distance < bestAnyDistance)
                {
                    bestAnyDistance = candidate.Distance;
                    bestAny = i;
                }

                if (MotorMath.IsWithinSlopeLimit(candidate.Normal, slopeLimitCos) && candidate.Distance < bestWalkableDistance)
                {
                    bestWalkableDistance = candidate.Distance;
                    bestWalkable = i;
                }
            }

            var chosen = bestWalkable >= 0 ? bestWalkable : bestAny;
            if (chosen < 0)
            {
                return GroundInfo.None;
            }

            // 支えの確認は同じバッファを使い回すため、選んだヒットは先に手元へ写しておく
            var hit = _hits[chosen];

            // 角度の実値は報告用に選んだヒットについてだけ求める。歩行可否の判定は法線の y 成分で済ませる
            var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
            var isWalkable = MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings);
            if (isWalkable)
            {
                var axis = new Vector2(capsuleCenter.x, capsuleCenter.z);
                var point = new Vector2(hit.Point.x, hit.Point.z);
                if (Vector2.Distance(axis, point) > settings.PerchOffset)
                {
                    isWalkable = HasSupportBelow(backend, origin, settings, filter);
                }
            }

            var hitGameObject = hit.Surface != null ? hit.Surface.GameObject : null;
            return new GroundInfo(true, hit.Point, hit.Normal, hitGameObject, slopeDegrees, isWalkable, hit.Surface);
        }

        private bool HasSupportBelow(IMovementBackend backend, Vector3 origin, MotorSettings settings, MovementQueryFilter filter)
        {
            if (!CastDown(backend, origin, settings.PerchOffset, settings.PerchAdditionalHeight + Lift, filter, out var hit))
            {
                return false;
            }

            return MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings);
        }

        private bool CastDown(IMovementBackend backend, Vector3 origin, float radius, float distance, MovementQueryFilter filter, out MovementHit closest)
        {
            var count = backend.CastSphere(origin, radius, Vector3.down, distance, filter, _hits);

            closest = default;
            var found = false;
            var best = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if (hit.Distance <= InitialOverlapDistance)
                {
                    continue;
                }

                if (hit.Distance < best)
                {
                    best = hit.Distance;
                    closest = hit;
                    found = true;
                }
            }

            return found;
        }
    }
}
