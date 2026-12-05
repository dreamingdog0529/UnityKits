using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class GroundProbe
    {
        internal const float ProbeDistance = 0.3f;

        private const float Lift = 0.05f;
        private const float RadiusShrink = 0.01f;
        private const float InitialOverlapDistance = 0.0001f;
        private const float AboveFeetBaseMargin = 0.02f;
        private const float FlatBaseOffsetScale = 0.85f;
        private const int HitBufferSize = 8;

        private readonly MovementHit[] _hits = new MovementHit[HitBufferSize];

        public GroundInfo Probe(MovementPhysics physics, Vector3 capsuleCenter, float radius, float height, float probeDistance, MotorSettings settings)
        {
            var filter = new MovementQueryFilter(settings.CollisionLayers);
            var bottomCenter = capsuleCenter - Vector3.up * (height * 0.5f - radius);
            var origin = bottomCenter + Vector3.up * Lift;
            var count = physics.CastSphere(origin, radius - RadiusShrink, Vector3.down, probeDistance + Lift, filter, _hits);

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
            GroundInfo sphereResult;
            if (chosen < 0)
            {
                sphereResult = GroundInfo.None;
            }
            else
            {
                // 支えの確認は同じバッファを使い回すため、選んだヒットは先に手元へ写しておく
                var hit = _hits[chosen];

                // 角度の実値は報告用に選んだヒットについてだけ求める。歩行可否の判定は法線の y 成分で済ませる
                var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
                var isWalkable = MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings);
                if (isWalkable)
                {
                    var axis = new Vector2(capsuleCenter.x, capsuleCenter.z);
                    var point = new Vector2(hit.Point.x, hit.Point.z);
                    if (Vector2.Distance(axis, point) > settings.Grounding.PerchOffset)
                    {
                        isWalkable = HasSupportBelow(physics, origin, settings, filter);
                    }
                }

                var hitGameObject = hit.Surface != null ? hit.Surface.GameObject : null;
                sphereResult = new GroundInfo(true, hit.Point, hit.Normal, hitGameObject, slopeDegrees, isWalkable, hit.Surface);
            }

            if (settings.Grounding.UseFlatBaseForGroundCheck && (!sphereResult.Found || !sphereResult.IsWalkable))
            {
                var flatResult = ProbeFlatBase(physics, capsuleCenter, radius, height, probeDistance, settings, filter);
                if (flatResult.Found && flatResult.IsWalkable)
                {
                    return flatResult;
                }
            }

            return sphereResult;
        }

        public GroundInfo ProbeAfterStep(MovementPhysics physics, Vector3 capsuleCenter, float radius, float height, MotorSettings settings)
        {
            var extraDistance = settings.Step.ExtraStepCheckDistance;
            if (extraDistance <= 0f)
            {
                return GroundInfo.None;
            }

            var filter = new MovementQueryFilter(settings.CollisionLayers);
            var scaledRadius = Mathf.Max(0.01f, radius * settings.Step.StepGroundingRadiusScale - RadiusShrink);
            var bottomCenter = capsuleCenter - Vector3.up * (height * 0.5f - radius);
            var origin = bottomCenter + Vector3.up * Lift;
            var totalDistance = ProbeDistance + extraDistance + Lift;

            if (CastDown(physics, origin, scaledRadius, totalDistance, filter, out var hit) && MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings))
            {
                var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
                var hitGameObject = hit.Surface != null ? hit.Surface.GameObject : null;
                return new GroundInfo(true, hit.Point, hit.Normal, hitGameObject, slopeDegrees, true, hit.Surface);
            }

            var rayOrigin = new Vector3(capsuleCenter.x, capsuleCenter.y - height * 0.5f + Lift, capsuleCenter.z);
            if (CastRayDown(physics, rayOrigin, totalDistance, filter, out var rayHit) && MotorMath.IsWithinSlopeLimit(rayHit.Surface, rayHit.Normal, settings))
            {
                var slopeDegrees = Vector3.Angle(rayHit.Normal, Vector3.up);
                var hitGameObject = rayHit.Surface != null ? rayHit.Surface.GameObject : null;
                return new GroundInfo(true, rayHit.Point, rayHit.Normal, hitGameObject, slopeDegrees, true, rayHit.Surface);
            }

            return GroundInfo.None;
        }

        public bool IsMovingOffLedge(MovementPhysics physics, Vector3 capsuleCenter, float height, GroundInfo ground, Vector3 planarVelocity, MotorSettings settings)
        {
            if (!settings.Grounding.CancelGroundingWhenMovingOffLedge || !ground.Found || !ground.IsWalkable)
            {
                return false;
            }

            var axis = new Vector2(capsuleCenter.x, capsuleCenter.z);
            var point = new Vector2(ground.Point.x, ground.Point.z);
            if (Vector2.Distance(axis, point) <= settings.Grounding.PerchOffset)
            {
                return false;
            }

            var planarSpeedSq = planarVelocity.x * planarVelocity.x + planarVelocity.z * planarVelocity.z;
            if (planarSpeedSq <= 0.0001f)
            {
                return false;
            }

            // 接地点から離れる向きへ移動しているときだけ崖端離脱とみなす
            var awayFromGround = new Vector2(capsuleCenter.x - ground.Point.x, capsuleCenter.z - ground.Point.z);
            var moveDir = new Vector2(planarVelocity.x, planarVelocity.z).normalized;
            if (Vector2.Dot(awayFromGround, moveDir) <= 0f)
            {
                return false;
            }

            var filter = new MovementQueryFilter(settings.CollisionLayers);
            var feetY = capsuleCenter.y - height * 0.5f;
            var aheadOrigin = new Vector3(capsuleCenter.x + moveDir.x * settings.Grounding.PerchOffset, feetY + Lift, capsuleCenter.z + moveDir.y * settings.Grounding.PerchOffset);
            if (CastRayDown(physics, aheadOrigin, settings.Grounding.PerchAdditionalHeight + Lift, filter, out var aheadHit) && MotorMath.IsWithinSlopeLimit(aheadHit.Surface, aheadHit.Normal, settings))
            {
                return false;
            }

            return true;
        }

        private GroundInfo ProbeFlatBase(MovementPhysics physics, Vector3 capsuleCenter, float radius, float height, float probeDistance, MotorSettings settings, MovementQueryFilter filter)
        {
            var feetY = capsuleCenter.y - height * 0.5f;
            var rayStartY = feetY + Lift;
            var rayDistance = probeDistance + Lift;
            var offset = radius * FlatBaseOffsetScale;

            var bestFound = false;
            var bestDistance = float.MaxValue;
            var bestHit = default(MovementHit);

            TrySampleFlatRay(physics, new Vector3(capsuleCenter.x, rayStartY, capsuleCenter.z), rayDistance, settings, filter, ref bestFound, ref bestDistance, ref bestHit);
            TrySampleFlatRay(physics, new Vector3(capsuleCenter.x + offset, rayStartY, capsuleCenter.z), rayDistance, settings, filter, ref bestFound, ref bestDistance, ref bestHit);
            TrySampleFlatRay(physics, new Vector3(capsuleCenter.x - offset, rayStartY, capsuleCenter.z), rayDistance, settings, filter, ref bestFound, ref bestDistance, ref bestHit);
            TrySampleFlatRay(physics, new Vector3(capsuleCenter.x, rayStartY, capsuleCenter.z + offset), rayDistance, settings, filter, ref bestFound, ref bestDistance, ref bestHit);
            TrySampleFlatRay(physics, new Vector3(capsuleCenter.x, rayStartY, capsuleCenter.z - offset), rayDistance, settings, filter, ref bestFound, ref bestDistance, ref bestHit);

            if (!bestFound)
            {
                return GroundInfo.None;
            }

            var slopeDegrees = Vector3.Angle(bestHit.Normal, Vector3.up);
            var hitGameObject = bestHit.Surface != null ? bestHit.Surface.GameObject : null;
            return new GroundInfo(true, bestHit.Point, bestHit.Normal, hitGameObject, slopeDegrees, true, bestHit.Surface);
        }

        private void TrySampleFlatRay(MovementPhysics physics, Vector3 origin, float distance, MotorSettings settings, MovementQueryFilter filter, ref bool bestFound, ref float bestDistance, ref MovementHit bestHit)
        {
            if (!CastRayDown(physics, origin, distance, filter, out var hit))
            {
                return;
            }

            if (!MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings))
            {
                return;
            }

            if (hit.Distance < bestDistance)
            {
                bestDistance = hit.Distance;
                bestHit = hit;
                bestFound = true;
            }
        }

        private bool HasSupportBelow(MovementPhysics physics, Vector3 origin, MotorSettings settings, MovementQueryFilter filter)
        {
            if (!CastDown(physics, origin, settings.Grounding.PerchOffset, settings.Grounding.PerchAdditionalHeight + Lift, filter, out var hit))
            {
                return false;
            }

            return MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings);
        }

        private bool CastDown(MovementPhysics physics, Vector3 origin, float radius, float distance, MovementQueryFilter filter, out MovementHit closest)
        {
            var count = physics.CastSphere(origin, radius, Vector3.down, distance, filter, _hits);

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

        private bool CastRayDown(MovementPhysics physics, Vector3 origin, float distance, MovementQueryFilter filter, out MovementHit closest)
        {
            var count = physics.CastRay(origin, Vector3.down, distance, filter, _hits);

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
