using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class MovementSolver
    {
        public const float SkinWidth = 0.01f;

        private const int MaxIterations = 5;
        private const int HitBufferSize = 16;
        private const int OverlapBufferSize = 8;
        private const float DistanceEpsilon = 0.001f;
        private const float InitialOverlapDistance = 0.0001f;
        private const float MinNormalLengthSquared = 0.0001f;
        private const float SupportProbeDistance = 0.1f;
        private const float SupportSurfaceGap = 0.05f;
        private const float StepProbeMargin = 0.1f;
        private const float StepTolerance = 0.02f;
        private const float OverlapShrink = 0.02f;
        private const float RimTopTolerance = 0.05f;

        private readonly MovementHit[] _buffer = new MovementHit[HitBufferSize];
        private readonly MovementSurface[] _overlapBuffer = new MovementSurface[OverlapBufferSize];
        private readonly GroundProbe _groundProbe;

        public MovementSolver(GroundProbe groundProbe)
        {
            _groundProbe = groundProbe;
        }

        public Vector3 SlideMove(MovementPhysics physics, Vector3 position, Vector3 displacement, float capsuleHeight, MotorSettings settings, List<MovementHit> hits, bool allowStepUp, bool allowSnapDown)
        {
            return SlideMove(physics, position, displacement, capsuleHeight, settings, hits, allowStepUp, allowSnapDown, GroundInfo.None, out _, out _);
        }

        public Vector3 SlideMove(MovementPhysics physics, Vector3 position, Vector3 displacement, float capsuleHeight, MotorSettings settings, List<MovementHit> hits, bool allowStepUp, bool allowSnapDown, GroundInfo previousGround, out bool steppedUp, out bool snappedDown)
        {
            steppedUp = false;
            snappedDown = false;
            var filter = new MovementQueryFilter(settings.CollisionLayers);
            var startPosition = physics.TryResolvePenetration(position, settings.Radius, capsuleHeight, filter, out var depenetrated) ? depenetrated : position;
            var hitStart = hits.Count;
            var result = SlideCore(physics, startPosition, displacement, capsuleHeight, settings, filter, hits);

            if (allowStepUp || allowSnapDown)
            {
                var horizontal = new Vector3(displacement.x, 0f, displacement.z);
                var horizontalLength = horizontal.magnitude;
                if (allowStepUp && horizontalLength > 0f)
                {
                    var direction = horizontal / horizontalLength;
                    var travelled = Vector3.Dot(new Vector3(result.x - startPosition.x, 0f, result.z - startPosition.z), direction);
                    var supported = false;
                    if (travelled < horizontalLength - DistanceEpsilon)
                    {
                        var supportNow = _groundProbe.Probe(physics, startPosition, settings.Radius, capsuleHeight, SupportProbeDistance, settings);
                        supported = supportNow.Found && supportNow.IsWalkable && startPosition.y - capsuleHeight * 0.5f - supportNow.Point.y <= SupportSurfaceGap;
                    }

                    var stepAccepted = false;
                    if (supported && TryStepUp(physics, startPosition, horizontal, capsuleHeight, settings, filter, out var liftedPosition))
                    {
                        // 持ち上げた高さでは水平だけを滑らせる。下向きに滑らせるとカプセルの底が天面より下がり、角に引っかかってしまうため
                        var hitCountBeforeStep = hits.Count;
                        var stepped = SlideCore(physics, liftedPosition, horizontal, capsuleHeight, settings, filter, hits);
                        var steppedTravel = Vector3.Dot(new Vector3(stepped.x - liftedPosition.x, 0f, stepped.z - liftedPosition.z), direction);
                        var accepted = false;
                        if (steppedTravel >= horizontalLength - DistanceEpsilon)
                        {
                            var ahead = stepped + direction * settings.Radius;
                            var support = _groundProbe.Probe(physics, ahead, settings.Radius, capsuleHeight, GroundProbe.ProbeDistance, settings);
                            if (support.Found && support.IsWalkable)
                            {
                                accepted = true;
                                stepAccepted = true;
                                steppedUp = true;
                                result = stepped;
                                // 段差を越えたら通常スライド側の接触は無かったことにする。壁ヒットが残ると速度が消えて空中で失速してしまうため
                                hits.Clear();
                            }
                        }

                        if (!accepted && hits.Count > hitCountBeforeStep)
                        {
                            // 棄却した試行の接触は本来の移動にも押しにも使わせない
                            hits.RemoveRange(hitCountBeforeStep, hits.Count - hitCountBeforeStep);
                        }
                    }

                    if (supported && !stepAccepted && TryStepOverBlockingHit(physics, startPosition, horizontal, capsuleHeight, settings, filter, hits, hitStart, out var overPosition))
                    {
                        var hitCountBeforeStep = hits.Count;
                        var stepped = SlideCore(physics, overPosition, horizontal, capsuleHeight, settings, filter, hits);
                        var steppedTravel = Vector3.Dot(new Vector3(stepped.x - overPosition.x, 0f, stepped.z - overPosition.z), direction);
                        var accepted = false;
                        if (steppedTravel >= horizontalLength - DistanceEpsilon)
                        {
                            var ahead = stepped + direction * settings.Radius;
                            var support = _groundProbe.Probe(physics, ahead, settings.Radius, capsuleHeight, settings.Step.MaxStepHeight, settings);
                            if (support.Found && support.IsWalkable)
                            {
                                accepted = true;
                                steppedUp = true;
                                result = stepped;
                                hits.Clear();
                            }
                        }

                        if (!accepted && hits.Count > hitCountBeforeStep)
                        {
                            hits.RemoveRange(hitCountBeforeStep, hits.Count - hitCountBeforeStep);
                        }
                    }
                }

                if (allowSnapDown && displacement.y <= 0f)
                {
                    var beforeSnap = result;
                    result = SnapDown(physics, result, capsuleHeight, settings, filter, previousGround);
                    snappedDown = result != beforeSnap;
                }
            }

            return result;
        }

        private Vector3 SlideCore(MovementPhysics physics, Vector3 position, Vector3 displacement, float capsuleHeight, MotorSettings settings, MovementQueryFilter filter, List<MovementHit> hits)
        {
            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var castRadius = settings.Radius - SkinWidth;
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
                    if (physics.TryResolvePenetration(current, settings.Radius, capsuleHeight, filter, out var resolved))
                    {
                        current = resolved;
                    }
                    else
                    {
                        current += hit.Normal * SkinWidth;
                    }

                    continue;
                }

                hits.Add(hit);

                // ヒット距離ぴったりまで進まない。浮動小数点誤差で次のキャストが初期重なり扱いになり、法線が壊れるため、わずかに手前で止めて実ギャップを残す
                var advance = Mathf.Max(0f, hit.Distance - DistanceEpsilon);
                current += direction * advance;
                var leftover = remaining - direction * advance;

                Vector3 planeNormal;
                var horizontalLeftover = new Vector3(leftover.x, 0f, leftover.z).magnitude;
                if (!MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings) && horizontalLeftover > Mathf.Abs(leftover.y))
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

        private bool TryStepUp(MovementPhysics physics, Vector3 position, Vector3 horizontal, float capsuleHeight, MotorSettings settings, MovementQueryFilter filter, out Vector3 liftedPosition)
        {
            liftedPosition = position;
            var direction = horizontal.normalized;
            var feetY = position.y - capsuleHeight * 0.5f;
            var probeOrigin = new Vector3(position.x + direction.x * (settings.Radius + StepProbeMargin), feetY + settings.Step.MaxStepHeight + StepProbeMargin, position.z + direction.z * (settings.Radius + StepProbeMargin));

            var rayCount = physics.CastRay(probeOrigin, Vector3.down, settings.Step.MaxStepHeight + StepProbeMargin * 2f, filter, _buffer);
            var hit = default(MovementHit);
            var found = false;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < rayCount; i++)
            {
                var candidate = _buffer[i];
                if (candidate.Distance < bestDistance)
                {
                    bestDistance = candidate.Distance;
                    hit = candidate;
                    found = true;
                }
            }

            if (!found)
            {
                return false;
            }

            var stepHeight = hit.Point.y - feetY;
            if (stepHeight <= StepTolerance || stepHeight > settings.Step.MaxStepHeight + StepTolerance)
            {
                return false;
            }

            if (!MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings))
            {
                return false;
            }

            var lifted = new Vector3(position.x, hit.Point.y + capsuleHeight * 0.5f, position.z);
            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var overlaps = physics.OverlapCapsule(lifted + Vector3.up * halfSegment, lifted - Vector3.up * halfSegment, settings.Radius - OverlapShrink, filter, _overlapBuffer);
            if (overlaps > 0)
            {
                return false;
            }

            liftedPosition = lifted;
            return true;
        }

        private bool TryStepOverBlockingHit(MovementPhysics physics, Vector3 position, Vector3 horizontal, float capsuleHeight, MotorSettings settings, MovementQueryFilter filter, List<MovementHit> slideHits, int hitStart, out Vector3 liftedPosition)
        {
            liftedPosition = position;
            var direction = horizontal.normalized;
            var feetY = position.y - capsuleHeight * 0.5f;
            var bestHeight = 0f;
            var bestHit = default(MovementHit);
            var found = false;
            for (var i = hitStart; i < slideHits.Count; i++)
            {
                var hit = slideHits[i];
                var height = hit.Point.y - feetY;
                if (height <= StepTolerance || height > settings.Step.MaxStepHeight + StepTolerance)
                {
                    continue;
                }

                if (MotorMath.IsWithinSlopeLimit(hit.Surface, hit.Normal, settings))
                {
                    continue;
                }

                var toHit = new Vector3(hit.Point.x - position.x, 0f, hit.Point.z - position.z);
                if (Vector3.Dot(toHit, direction) <= 0f)
                {
                    continue;
                }

                if (!found || height > bestHeight)
                {
                    bestHeight = height;
                    bestHit = hit;
                    found = true;
                }
            }

            if (!found)
            {
                return false;
            }

            // 検証できない場合は縁とみなさない。推測で持ち上げないため
            var inward = new Vector3(bestHit.Point.x - position.x, 0f, bestHit.Point.z - position.z);
            if (inward.sqrMagnitude <= MinNormalLengthSquared)
            {
                return false;
            }

            inward.Normalize();
            var probeOrigin = new Vector3(bestHit.Point.x + inward.x * StepProbeMargin, feetY + settings.Step.MaxStepHeight + StepProbeMargin, bestHit.Point.z + inward.z * StepProbeMargin);
            var rayCount = physics.CastRay(probeOrigin, Vector3.down, settings.Step.MaxStepHeight + StepProbeMargin * 2f, filter, _buffer);
            var topHit = default(MovementHit);
            var topDistance = float.MaxValue;
            var topFound = false;
            for (var i = 0; i < rayCount; i++)
            {
                if (_buffer[i].Distance < topDistance)
                {
                    topDistance = _buffer[i].Distance;
                    topHit = _buffer[i];
                    topFound = true;
                }
            }

            if (!topFound)
            {
                return false;
            }

            var topObject = topHit.Surface != null ? topHit.Surface.GameObject : null;
            var hitObject = bestHit.Surface != null ? bestHit.Surface.GameObject : null;
            if (topObject != null && hitObject != null && topObject != hitObject)
            {
                return false;
            }

            if (!MotorMath.IsWithinSlopeLimit(topHit.Surface, topHit.Normal, settings) || Mathf.Abs(topHit.Point.y - bestHit.Point.y) > RimTopTolerance)
            {
                return false;
            }

            var lifted = new Vector3(position.x, feetY + bestHeight + capsuleHeight * 0.5f, position.z);
            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var overlaps = physics.OverlapCapsule(lifted + Vector3.up * halfSegment, lifted - Vector3.up * halfSegment, settings.Radius - OverlapShrink, filter, _overlapBuffer);
            if (overlaps > 0)
            {
                return false;
            }

            liftedPosition = lifted;
            return true;
        }

        private Vector3 SnapDown(MovementPhysics physics, Vector3 position, float capsuleHeight, MotorSettings settings, MovementQueryFilter filter, GroundInfo previousGround)
        {
            var snapDistance = settings.Grounding.SnapDistance;
            if (snapDistance <= SkinWidth)
            {
                return position;
            }

            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var origin = position - Vector3.up * halfSegment;
            var count = physics.CastSphere(origin, settings.Radius - SkinWidth, Vector3.down, snapDistance, filter, _buffer);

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

            if (previousGround.Found && Vector3.Angle(previousGround.Normal, bestHit.Normal) > settings.Grounding.MaxDownwardSlopeChangeDegrees)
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

            var overlaps = physics.OverlapCapsule(landed + Vector3.up * halfSegment, landed - Vector3.up * halfSegment, settings.Radius - OverlapShrink, filter, _overlapBuffer);
            if (overlaps > 0)
            {
                return position;
            }

            return landed;
        }

        private bool CastCapsule(MovementPhysics physics, Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MovementQueryFilter filter, out MovementHit closest)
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
