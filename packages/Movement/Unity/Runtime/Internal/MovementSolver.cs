using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class MovementSolver
    {
        public const float SkinWidth = 0.01f;

        private const int MaxIterations = 5;
        private const int MaxStepHorizontalIterations = 2;
        private const int HitBufferSize = 16;
        private const int OverlapBufferSize = 8;
        private const float DistanceEpsilon = 0.001f;
        private const float InitialOverlapDistance = 0.0001f;
        private const float MinNormalLengthSquared = 0.0001f;
        private const float SupportProbeDistance = 0.1f;
        private const float SupportSurfaceGap = 0.05f;
        private const float StepTolerance = 0.02f;
        private const float StepUpperTolerance = 0.005f;
        private const float StepDownExtraMargin = 0.05f;
        private const float StepEdgeNormalDeltaThreshold = 0.001f;
        private const float OverlapShrink = 0.02f;

        private readonly MovementHit[] _buffer = new MovementHit[HitBufferSize];
        private readonly MovementSurface[] _overlapBuffer = new MovementSurface[OverlapBufferSize];
        private readonly GroundProbe _groundProbe;

        public MovementSolver(GroundProbe groundProbe)
        {
            _groundProbe = groundProbe;
        }

        public Vector3 SlideMove(
            MovementPhysics physics,
            Vector3 position,
            Vector3 displacement,
            float capsuleHeight,
            MotorSettings settings,
            List<MovementHit> hits,
            bool allowStepUp,
            bool allowSnapDown
        )
        {
            return SlideMove(
                physics,
                position,
                displacement,
                capsuleHeight,
                settings,
                hits,
                allowStepUp,
                allowSnapDown,
                GroundInfo.None,
                out _,
                out _
            );
        }

        public Vector3 SlideMove(
            MovementPhysics physics,
            Vector3 position,
            Vector3 displacement,
            float capsuleHeight,
            MotorSettings settings,
            List<MovementHit> hits,
            bool allowStepUp,
            bool allowSnapDown,
            GroundInfo previousGround,
            out bool steppedUp,
            out bool snappedDown
        )
        {
            steppedUp = false;
            snappedDown = false;
            var filter = new MovementQueryFilter(settings.CollisionLayers);
            var startPosition = physics.TryResolvePenetration(
                position,
                settings.Radius,
                capsuleHeight,
                filter,
                out var depenetrated
            )
                ? depenetrated
                : position;
            var canStepUp = allowStepUp && settings.Step.MaxStepHeight > DistanceEpsilon;
            var result = SlideCore(
                physics,
                startPosition,
                displacement,
                capsuleHeight,
                settings,
                filter,
                hits,
                canStepUp,
                previousGround,
                out steppedUp
            );

            // ステップアップ直後は着座済みのため、元の低い床へ引き戻されないよう SnapDown を抑止する
            if (allowSnapDown && !steppedUp)
            {
                var beforeSnap = result;
                result = SnapDown(physics, result, capsuleHeight, settings, filter, previousGround);
                snappedDown = result != beforeSnap;
            }

            return result;
        }

        private Vector3 SlideCore(
            MovementPhysics physics,
            Vector3 position,
            Vector3 displacement,
            float capsuleHeight,
            MotorSettings settings,
            MovementQueryFilter filter,
            List<MovementHit> hits,
            bool allowStepUp,
            GroundInfo previousGround,
            out bool steppedUp
        )
        {
            steppedUp = false;
            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var castRadius = ShrinkRadius(settings.Radius, SkinWidth);
            var initialDisplacement = displacement;
            var remaining = displacement;
            var current = position;
            var pushedOut = false;
            var hasPrevPlane = false;
            var prevPlaneNormal = Vector3.zero;

            for (var iteration = 0; iteration < MaxIterations; iteration++)
            {
                var distance = remaining.magnitude;
                if (distance <= 0f)
                {
                    break;
                }

                var direction = remaining / distance;
                var top = current + Vector3.up * halfSegment;
                var bottom = current - Vector3.up * halfSegment;
                if (!CastCapsule(physics, top, bottom, castRadius, direction, distance, filter, out var hit))
                {
                    current += remaining;
                    remaining = Vector3.zero;
                    break;
                }

                if (hit.Distance <= InitialOverlapDistance && !pushedOut)
                {
                    // 事前デペネトレーション後も掃引途中で初期めり込みが出た場合の安全弁。1回の移動で1回までに限る
                    pushedOut = true;
                    if (
                        physics.TryResolvePenetration(current, settings.Radius, capsuleHeight, filter, out var resolved)
                    )
                    {
                        current = resolved;
                    }
                    else
                    {
                        current += hit.Normal * SkinWidth;
                    }

                    continue;
                }

                // ヒット距離ぴったりまで進まない。浮動小数点誤差で次のキャストが初期重なり扱いになり、法線が壊れるため、わずかに手前で止めて実ギャップを残す
                var advance = Mathf.Max(0f, hit.Distance - DistanceEpsilon);
                current += direction * advance;
                var leftover = remaining - direction * advance;

                var isWalkableHit = MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings);
                if (allowStepUp && !steppedUp && (!isWalkableHit || IsStepEdgeHit(physics, hit, filter)))
                {
                    var horizontalLeftoverVec = new Vector3(leftover.x, 0f, leftover.z);
                    if (
                        horizontalLeftoverVec.magnitude > DistanceEpsilon
                        && TryStepUpSweep(
                            physics,
                            current,
                            horizontalLeftoverVec,
                            capsuleHeight,
                            settings,
                            filter,
                            previousGround,
                            hit,
                            out var steppedPosition
                        )
                    )
                    {
                        current = steppedPosition;
                        steppedUp = true;
                        remaining = Vector3.zero;
                        break;
                    }
                }

                hits.Add(hit);

                Vector3 planeNormal;
                var horizontalLeftover = new Vector3(leftover.x, 0f, leftover.z).magnitude;
                if (!isWalkableHit && horizontalLeftover > Mathf.Abs(leftover.y))
                {
                    // 制限を超える斜面は垂直な壁として扱うのは水平成分が支配的な場合だけに限る。落下や張り付きが主体の接触では真の法線で投影しないと角の上で接線方向へ逃げられず固まってしまうため
                    planeNormal = new Vector3(hit.Normal.x, 0f, hit.Normal.z);
                    if (planeNormal.sqrMagnitude < MinNormalLengthSquared)
                    {
                        planeNormal = Vector3.ProjectOnPlane(-direction, Vector3.up);
                    }

                    planeNormal.Normalize();
                }
                else
                {
                    planeNormal = hit.Normal;
                }

                var projected = Vector3.ProjectOnPlane(leftover, planeNormal);
                if (hasPrevPlane && Vector3.Dot(projected, prevPlaneNormal) < 0f)
                {
                    // 二面連続接触で前の面へ押し戻される場合は、二面の交線に沿ってスライドする
                    var crease = Vector3.Cross(prevPlaneNormal, planeNormal);
                    if (crease.sqrMagnitude > MinNormalLengthSquared)
                    {
                        crease.Normalize();
                        projected = crease * Vector3.Dot(leftover, crease);
                    }
                    else
                    {
                        projected = Vector3.zero;
                    }
                }

                // 元の変位と逆向きになるスライドは振動・後退の原因になるため打ち切る
                if (Vector3.Dot(projected, initialDisplacement) <= 0f)
                {
                    remaining = Vector3.zero;
                    break;
                }

                prevPlaneNormal = planeNormal;
                hasPrevPlane = true;
                remaining = projected;
            }

            return current;
        }

        private bool TryStepUpSweep(
            MovementPhysics physics,
            Vector3 current,
            Vector3 horizontalLeftover,
            float capsuleHeight,
            MotorSettings settings,
            MovementQueryFilter filter,
            GroundInfo previousGround,
            MovementHit blockingHit,
            out Vector3 steppedPosition
        )
        {
            steppedPosition = current;

            var startFeetY = current.y - capsuleHeight * 0.5f;
            var supportY = startFeetY;
            if (!previousGround.Found || !previousGround.IsWalkable)
            {
                var supportNow = _groundProbe.Probe(
                    physics,
                    current,
                    settings.Radius,
                    capsuleHeight,
                    SupportProbeDistance,
                    settings
                );
                if (!supportNow.Found || !supportNow.IsWalkable || startFeetY - supportNow.Point.y > SupportSurfaceGap)
                {
                    return false;
                }

                supportY = Mathf.Max(startFeetY, supportNow.Point.y);
            }
            else
            {
                supportY = Mathf.Max(startFeetY, previousGround.Point.y);
            }

            var maxStepHeight = settings.Step.MaxStepHeight;
            var stepTravelUp = maxStepHeight + SkinWidth;
            if (stepTravelUp <= DistanceEpsilon)
            {
                return false;
            }

            // 狭い踏面の階段で底半球が途中の段差縁に乗っている場合、その縁天面が段差高の基準になる
            if (blockingHit.Point.y > supportY && blockingHit.Point.y - supportY <= maxStepHeight + StepUpperTolerance)
            {
                var blockingTopNormal = physics.ResolveSurfaceNormal(blockingHit, filter);
                if (MotorMath.IsWithinSlopeLimit(blockingHit.Surface, blockingTopNormal, settings))
                {
                    supportY = blockingHit.Point.y;
                }
            }

            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var castRadius = ShrinkRadius(settings.Radius, SkinWidth);

            // 1. 上向き掃引: 天井があればその手前まで持ち上げる
            var actualUp = stepTravelUp;
            var top = current + Vector3.up * halfSegment;
            var bottom = current - Vector3.up * halfSegment;
            if (CastCapsule(physics, top, bottom, castRadius, Vector3.up, stepTravelUp, filter, out var upHit))
            {
                actualUp = Mathf.Max(0f, upHit.Distance - DistanceEpsilon);
                if (actualUp <= DistanceEpsilon)
                {
                    return false;
                }
            }

            var lifted = current + Vector3.up * actualUp;

            // 2. 水平掃引: 側壁沿いでも進めるよう水平2回までスライドし、有意な前進があれば許容する
            var forwardPos = lifted;
            var forwardRemaining = horizontalLeftover;
            var desiredDir = horizontalLeftover.normalized;
            for (var i = 0; i < MaxStepHorizontalIterations; i++)
            {
                var stepDist = forwardRemaining.magnitude;
                if (stepDist <= DistanceEpsilon)
                {
                    break;
                }

                var stepDir = forwardRemaining / stepDist;
                var fwdTop = forwardPos + Vector3.up * halfSegment;
                var fwdBottom = forwardPos - Vector3.up * halfSegment;
                if (!CastCapsule(physics, fwdTop, fwdBottom, castRadius, stepDir, stepDist, filter, out var fwdHit))
                {
                    forwardPos += forwardRemaining;
                    break;
                }

                var fwdAdvance = Mathf.Max(0f, fwdHit.Distance - DistanceEpsilon);
                forwardPos += stepDir * fwdAdvance;
                var fwdLeftover = forwardRemaining - stepDir * fwdAdvance;
                var wallNormal = new Vector3(fwdHit.Normal.x, 0f, fwdHit.Normal.z);
                if (wallNormal.sqrMagnitude < MinNormalLengthSquared)
                {
                    break;
                }

                wallNormal.Normalize();
                forwardRemaining = Vector3.ProjectOnPlane(fwdLeftover, wallNormal);
                if (Vector3.Dot(forwardRemaining, horizontalLeftover) <= 0f)
                {
                    break;
                }
            }

            var forwardAdvance = Vector3.Dot(
                new Vector3(forwardPos.x - lifted.x, 0f, forwardPos.z - lifted.z),
                desiredDir
            );
            if (forwardAdvance <= DistanceEpsilon)
            {
                return false;
            }

            // 3. 下向き掃引: 実天面に着座させる
            var downDistance = actualUp + StepDownExtraMargin;
            var downTop = forwardPos + Vector3.up * halfSegment;
            var downBottom = forwardPos - Vector3.up * halfSegment;
            if (
                !CastCapsule(
                    physics,
                    downTop,
                    downBottom,
                    castRadius,
                    Vector3.down,
                    downDistance,
                    filter,
                    out var downHit
                )
            )
            {
                return false;
            }

            // 底半球で段差縁に乗っている最中は startFeetY が支持段の天面より下に下がるため、段差高の上限は支持段天面から測る
            if (
                downHit.Point.y - startFeetY <= DistanceEpsilon
                || downHit.Point.y - supportY > maxStepHeight + StepUpperTolerance
            )
            {
                return false;
            }

            var landingNormal = MotorMath.IsWithinSlopeLimit(downHit.Surface, downHit.Normal, settings)
                ? downHit.Normal
                : physics.ResolveSurfaceNormal(downHit, filter);
            if (!MotorMath.IsWithinSlopeLimit(downHit.Surface, landingNormal, settings))
            {
                return false;
            }

            var downMove = Mathf.Max(0f, downHit.Distance - SkinWidth - DistanceEpsilon);
            var landed = forwardPos + Vector3.down * downMove;
            var landedFeetY = landed.y - capsuleHeight * 0.5f;
            if (landedFeetY - startFeetY > maxStepHeight + StepUpperTolerance)
            {
                return false;
            }

            var overlaps = physics.OverlapCapsule(
                landed + Vector3.up * halfSegment,
                landed - Vector3.up * halfSegment,
                ShrinkRadius(settings.Radius, OverlapShrink),
                filter,
                _overlapBuffer
            );
            if (overlaps > 0)
            {
                return false;
            }

            steppedPosition = landed;
            return true;
        }

        private Vector3 SnapDown(
            MovementPhysics physics,
            Vector3 position,
            float capsuleHeight,
            MotorSettings settings,
            MovementQueryFilter filter,
            GroundInfo previousGround
        )
        {
            var snapDistance = settings.Grounding.SnapDistance;
            if (snapDistance <= SkinWidth)
            {
                return position;
            }

            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var origin = position - Vector3.up * halfSegment;
            var count = physics.CastSphere(
                origin,
                ShrinkRadius(settings.Radius, SkinWidth),
                Vector3.down,
                snapDistance,
                filter,
                _buffer
            );

            var feetY = position.y - capsuleHeight * 0.5f;
            var bestDistance = float.MaxValue;
            var bestHit = default(MovementHit);
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = _buffer[i];
                if (hit.Distance >= bestDistance)
                {
                    continue;
                }

                if (hit.Point.y > feetY + StepTolerance)
                {
                    continue;
                }

                if (!MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings))
                {
                    continue;
                }

                bestDistance = hit.Distance;
                bestHit = hit;
                found = true;
            }

            if (!found || bestDistance <= SkinWidth)
            {
                return position;
            }

            if (
                previousGround.Found
                && Vector3.Angle(previousGround.Normal, bestHit.Normal)
                    > settings.Grounding.MaxDownwardSlopeChangeDegrees
            )
            {
                return position;
            }

            if (settings.Grounding.CancelGroundingWhenMovingOffLedge)
            {
                var axis = new Vector2(position.x, position.z);
                var point = new Vector2(bestHit.Point.x, bestHit.Point.z);
                if (Vector2.Distance(axis, point) > settings.Grounding.PerchOffset)
                {
                    return position;
                }
            }

            // スキン分の隙間は残す。床にめり込ませると次の移動キャストが壊れるため
            var landed = position - Vector3.up * (bestDistance - SkinWidth);

            var overlaps = physics.OverlapCapsule(
                landed + Vector3.up * halfSegment,
                landed - Vector3.up * halfSegment,
                ShrinkRadius(settings.Radius, OverlapShrink),
                filter,
                _overlapBuffer
            );
            if (overlaps > 0)
            {
                return position;
            }

            return landed;
        }

        private static float ShrinkRadius(float radius, float shrink)
        {
            return radius - Mathf.Min(shrink, radius * 0.5f);
        }

        private static bool IsStepEdgeHit(MovementPhysics physics, MovementHit hit, MovementQueryFilter filter)
        {
            var resolvedNormal = physics.ResolveSurfaceNormal(hit, filter);
            return resolvedNormal.y > hit.Normal.y + StepEdgeNormalDeltaThreshold;
        }

        private bool CastCapsule(
            MovementPhysics physics,
            Vector3 top,
            Vector3 bottom,
            float radius,
            Vector3 direction,
            float distance,
            MovementQueryFilter filter,
            out MovementHit closest
        )
        {
            var count = physics.CastCapsule(top, bottom, radius, direction, distance, filter, _buffer);

            closest = default;
            var found = false;
            var best = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var hit = _buffer[i];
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
