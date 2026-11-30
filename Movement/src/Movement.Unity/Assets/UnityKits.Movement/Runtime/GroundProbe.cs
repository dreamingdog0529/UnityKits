using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Movement
{
    // 接地探査の結果。
    public readonly struct GroundInfo
    {
        public bool Found { get; }
        public Vector3 Point { get; }
        public Vector3 Normal { get; }
        public Collider Collider { get; }
        public float SlopeDegrees { get; }
        public bool IsWalkable { get; }

        // 触れた面の素性。中核が台の追跡や荷重で使う内部用。
        internal IMotorSurface Surface { get; }

        internal GroundInfo(
            bool found,
            Vector3 point,
            Vector3 normal,
            Collider collider,
            float slopeDegrees,
            bool isWalkable,
            IMotorSurface surface = null
        )
        {
            Found = found;
            Point = point;
            Normal = normal;
            Collider = collider;
            SlopeDegrees = slopeDegrees;
            IsWalkable = isWalkable;
            Surface = surface;
        }

        public static GroundInfo None =>
            new GroundInfo(false, Vector3.zero, Vector3.up, null, 0f, false);
    }

    // カプセルの下端球から真下へ探査し、歩ける地面かどうかまで判定する。
    internal static class GroundProbe
    {
        // 標準の探査距離。モーターの接地判定と段差先の足場確認で使う。
        internal const float ProbeDistance = 0.3f;

        // ちょうど触れている状態でも探査が当たるよう、始点をわずかに持ち上げる。
        private const float Lift = 0.05f;

        // 判定球の半径の縮小量。移動側と同じ余裕を持たせ、角へのめり込みによる誤判定を避ける。
        private const float RadiusShrink = 0.01f;

        // 始点で重なっているヒットとみなす距離。これ以下は法線も接地点も信用しない。
        private const float InitialOverlapDistance = 0.0001f;

        // 接地点が足元より上にあっても候補にできる余裕の土台分。
        private const float AboveFeetBaseMargin = 0.02f;

        private const int HitBufferSize = 8;

        private static readonly MotorHit[] _hits = new MotorHit[HitBufferSize];

        // バックエンドを指定しない探査の受け口が使う既定。除外する相手は無く、
        // 素性は PhysX の面として解決される。
        private static readonly IMovementBackend _defaultBackend = new PhysXMovementBackend(
            null,
            new HashSet<Collider>()
        );

        public static GroundInfo Probe(
            Vector3 capsuleCenter,
            float radius,
            float height,
            float probeDistance,
            MotorSettings settings
        )
        {
            return Probe(_defaultBackend, capsuleCenter, radius, height, probeDistance, settings);
        }

        public static GroundInfo Probe(
            IMovementBackend backend,
            Vector3 capsuleCenter,
            float radius,
            float height,
            float probeDistance,
            MotorSettings settings
        )
        {
            var bottomCenter = capsuleCenter - Vector3.up * (height * 0.5f - radius);
            var origin = bottomCenter + Vector3.up * Lift;
            var count = backend.CastSphere(
                origin,
                radius - RadiusShrink,
                Vector3.down,
                probeDistance + Lift,
                settings,
                _hits
            );

            var feetY = capsuleCenter.y - height * 0.5f;
            var bestWalkable = -1;
            var bestWalkableDistance = float.MaxValue;
            var bestAny = -1;
            var bestAnyDistance = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var candidate = _hits[i];

                // 始点ですでに重なっているヒットは、法線も接地点も信用できない。
                // 横にいる相手のカプセルを地面と誤認してしまうため、候補にしない。
                if (candidate.Distance <= InitialOverlapDistance)
                {
                    continue;
                }

                // 接地点が足元より大きく上にあるヒットは、横の角や縁へのめり込み由来なので候補にしない。
                // 歩ける斜面でも接地点は足元より少し上になり得るため、許容量は斜面限界から決める。
                var tolerance =
                    radius
                        * (
                            1f
                            - Mathf.Cos(
                                candidate.Surface.GetSlopeLimitDegrees(settings) * Mathf.Deg2Rad
                            )
                        )
                    + AboveFeetBaseMargin;
                if (candidate.Point.y > feetY + tolerance)
                {
                    continue;
                }

                if (candidate.Distance < bestAnyDistance)
                {
                    bestAnyDistance = candidate.Distance;
                    bestAny = i;
                }

                // 角への接触が、より下にある歩ける面を隠すことがあるため、
                // 歩けるもののうち最も近いものを優先する。
                var candidateSlope = Vector3.Angle(candidate.Normal, Vector3.up);
                if (
                    candidateSlope <= candidate.Surface.GetSlopeLimitDegrees(settings)
                    && candidate.Distance < bestWalkableDistance
                )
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

            // 支えの確認（HasSupportBelow）は同じバッファを使い回すため、
            // 選んだヒットは先に手元へ写しておく。
            var hit = _hits[chosen];
            var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
            var isWalkable = slopeDegrees <= hit.Surface.GetSlopeLimitDegrees(settings);
            if (isWalkable)
            {
                // ヒット点が軸から PerchOffset より外なら崖端とみなし、
                // 軸の真下に支えがある場合だけ歩けることにする。
                var axis = new Vector2(capsuleCenter.x, capsuleCenter.z);
                var point = new Vector2(hit.Point.x, hit.Point.z);
                if (Vector2.Distance(axis, point) > settings.PerchOffset)
                {
                    isWalkable = HasSupportBelow(backend, origin, settings);
                }
            }

            return new GroundInfo(
                true,
                hit.Point,
                hit.Normal,
                hit.Surface.Collider,
                slopeDegrees,
                isWalkable,
                hit.Surface
            );
        }

        private static bool HasSupportBelow(
            IMovementBackend backend,
            Vector3 origin,
            MotorSettings settings
        )
        {
            if (
                !CastDown(
                    backend,
                    origin,
                    settings.PerchOffset,
                    settings.PerchAdditionalHeight + Lift,
                    settings,
                    out var hit
                )
            )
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

        // 上書きは面の GameObject から読む。Box3D の面は対の Unity コライダーが
        // 無いことがあり、その場合も同じ規則で解決する。
        internal static float EffectiveLimit(GameObject gameObject, MotorSettings settings)
        {
            if (gameObject != null && gameObject.TryGetComponent<SlopeLimitOverride>(out var over))
            {
                return over.SlopeLimitDegrees;
            }

            return settings.SlopeLimitDegrees;
        }

        private static bool CastDown(
            IMovementBackend backend,
            Vector3 origin,
            float radius,
            float distance,
            MotorSettings settings,
            out MotorHit closest
        )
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
