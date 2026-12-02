using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Movement
{
    public readonly struct GroundInfo
    {
        public bool Found { get; }
        public Vector3 Point { get; }
        public Vector3 Normal { get; }
        public Collider Collider { get; }
        public float SlopeDegrees { get; }
        public bool IsWalkable { get; }

        internal IMotorSurface Surface { get; }

        internal GroundInfo(bool found, Vector3 point, Vector3 normal, Collider collider, float slopeDegrees, bool isWalkable, IMotorSurface surface = null)
        {
            Found = found;
            Point = point;
            Normal = normal;
            Collider = collider;
            SlopeDegrees = slopeDegrees;
            IsWalkable = isWalkable;
            Surface = surface;
        }

        public static GroundInfo None => new GroundInfo(false, Vector3.zero, Vector3.up, null, 0f, false);
    }

    internal static class GroundProbe
    {
        internal const float ProbeDistance = 0.3f;

        private const float Lift = 0.05f;

        private const float RadiusShrink = 0.01f;

        private const float InitialOverlapDistance = 0.0001f;

        private const float AboveFeetBaseMargin = 0.02f;

        private const int HitBufferSize = 8;

        private static readonly MotorHit[] _hits = new MotorHit[HitBufferSize];

        private static readonly IMovementBackend _defaultBackend = new PhysXMovementBackend(null, new HashSet<Collider>());

        public static GroundInfo Probe(Vector3 capsuleCenter, float radius, float height, float probeDistance, MotorSettings settings)
        {
            return Probe(_defaultBackend, capsuleCenter, radius, height, probeDistance, settings);
        }

        public static GroundInfo Probe(IMovementBackend backend, Vector3 capsuleCenter, float radius, float height, float probeDistance, MotorSettings settings)
        {
            var bottomCenter = capsuleCenter - Vector3.up * (height * 0.5f - radius);
            var origin = bottomCenter + Vector3.up * Lift;
            var count = backend.CastSphere(origin, radius - RadiusShrink, Vector3.down, probeDistance + Lift, settings, _hits);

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
                var tolerance = radius * (1f - Mathf.Cos(candidate.Surface.GetSlopeLimitDegrees(settings) * Mathf.Deg2Rad)) + AboveFeetBaseMargin;
                if (candidate.Point.y > feetY + tolerance)
                {
                    continue;
                }

                if (candidate.Distance < bestAnyDistance)
                {
                    bestAnyDistance = candidate.Distance;
                    bestAny = i;
                }

                var candidateSlope = Vector3.Angle(candidate.Normal, Vector3.up);
                if (candidateSlope <= candidate.Surface.GetSlopeLimitDegrees(settings) && candidate.Distance < bestWalkableDistance)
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
            var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
            var isWalkable = slopeDegrees <= hit.Surface.GetSlopeLimitDegrees(settings);
            if (isWalkable)
            {
                var axis = new Vector2(capsuleCenter.x, capsuleCenter.z);
                var point = new Vector2(hit.Point.x, hit.Point.z);
                if (Vector2.Distance(axis, point) > settings.PerchOffset)
                {
                    isWalkable = HasSupportBelow(backend, origin, settings);
                }
            }

            return new GroundInfo(true, hit.Point, hit.Normal, hit.Surface.Collider, slopeDegrees, isWalkable, hit.Surface);
        }

        private static bool HasSupportBelow(IMovementBackend backend, Vector3 origin, MotorSettings settings)
        {
            if (!CastDown(backend, origin, settings.PerchOffset, settings.PerchAdditionalHeight + Lift, settings, out var hit))
            {
                return false;
            }

            var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
            return slopeDegrees <= hit.Surface.GetSlopeLimitDegrees(settings);
        }

        internal static float EffectiveLimit(Collider collider, MotorSettings settings)
        {
            return EffectiveLimit(collider != null ? collider.gameObject : null, settings);
        }

        // 上書きは面の GameObject から読む。Box3D の面は対の Unity コライダーが無いことがあるため
        internal static float EffectiveLimit(GameObject gameObject, MotorSettings settings)
        {
            if (gameObject != null && gameObject.TryGetComponent<SlopeLimitOverride>(out var over))
            {
                return over.SlopeLimitDegrees;
            }

            return settings.SlopeLimitDegrees;
        }

        private static bool CastDown(IMovementBackend backend, Vector3 origin, float radius, float distance, MotorSettings settings, out MotorHit closest)
        {
            var count = backend.CastSphere(origin, radius, Vector3.down, distance, settings, _hits);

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
