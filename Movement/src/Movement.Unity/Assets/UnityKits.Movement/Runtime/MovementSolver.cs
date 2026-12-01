using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Movement
{
    // 位置ベースの衝突スライド。与えられた姿勢に対する純粋関数で、Rigidbody には触れない。
    internal static class MovementSolver
    {
        // 実際のカプセルよりこの分だけ小さいキャストを使い、表面から少し浮かせて止める。
        public const float SkinWidth = 0.01f;

        // スライドの反復上限。壁と床の角でも3回でほぼ収束する。
        private const int MaxIterations = 3;

        private const int HitBufferSize = 16;
        private const int OverlapBufferSize = 8;

        // 進み切ったかどうかの判定に使う距離の許容誤差（1mm）。
        private const float DistanceEpsilon = 0.001f;

        // 開始時点で重なっているヒットとみなす距離。
        private const float InitialOverlapDistance = 0.0001f;

        // 壁扱いの法線を作れない（真上を向いた）場合の判定に使う長さの二乗の下限。
        private const float MinNormalLengthSquared = 0.0001f;

        // 今の姿勢で支えられているかを見る短い探査の距離。
        private const float SupportProbeDistance = 0.1f;

        // 支えの面が足元のすぐ下にあるとみなす高さの差。
        private const float SupportSurfaceGap = 0.05f;

        // 段差探査のレイの始点を、前方と上方へ逃がす余裕。
        private const float StepProbeMargin = 0.1f;

        // 段差の高さや着地面の高さの判定に使う許容誤差（2cm）。
        private const float StepTolerance = 0.02f;

        // 重なり判定でカプセルを縮める量。
        private const float OverlapShrink = 0.02f;

        // 縁の判定で許す、接触点とその内側の天面との高さの差。
        // 斜面は内側へ進むほど面が高くなるため、この差で縁と区別する。
        private const float RimTopTolerance = 0.05f;

        private static readonly MotorHit[] _buffer = new MotorHit[HitBufferSize];
        private static readonly IMotorSurface[] _overlapBuffer = new IMotorSurface[
            OverlapBufferSize
        ];

        public static Vector3 SlideMove(
            IMovementBackend backend,
            Vector3 position,
            Vector3 displacement,
            float capsuleHeight,
            MotorSettings settings,
            List<MotorHit> hits,
            bool allowStepUp,
            bool allowSnapDown
        )
        {
            var hitStart = hits.Count;
            var result = SlideCore(backend, position, displacement, capsuleHeight, settings, hits);

            if (allowStepUp || allowSnapDown)
            {
                var horizontal = new Vector3(displacement.x, 0f, displacement.z);
                var horizontalLength = horizontal.magnitude;
                if (allowStepUp && horizontalLength > 0f)
                {
                    // 水平に進み切れていないときだけ段差の乗り越えを試す。
                    var direction = horizontal / horizontalLength;
                    var travelled = Vector3.Dot(
                        new Vector3(result.x - position.x, 0f, result.z - position.z),
                        direction
                    );
                    // 落下中に角をかすめただけの「接地」では段差を発動させない。
                    // 今の高さで実際に支えられている場合だけを対象にする。
                    var supported = false;
                    if (travelled < horizontalLength - DistanceEpsilon)
                    {
                        var supportNow = GroundProbe.Probe(
                            backend,
                            position,
                            settings.Radius,
                            capsuleHeight,
                            SupportProbeDistance,
                            settings
                        );
                        // 支えとなる面が足元のすぐ下にあることまで要求する。
                        // 落下中に床へ近づいただけの状態では段差を発動させない。
                        supported =
                            supportNow.Found
                            && supportNow.IsWalkable
                            && position.y - capsuleHeight * 0.5f - supportNow.Point.y
                                <= SupportSurfaceGap;
                    }

                    var stepAccepted = false;
                    if (
                        supported
                        && TryStepUp(
                            backend,
                            position,
                            horizontal,
                            capsuleHeight,
                            settings,
                            out var liftedPosition
                        )
                    )
                    {
                        // 持ち上げた高さでは水平だけを滑らせる。下向きに滑らせると
                        // カプセルの底が天面より下がり、角に引っかかってしまう。
                        var hitCountBeforeStep = hits.Count;
                        var stepped = SlideCore(
                            backend,
                            liftedPosition,
                            horizontal,
                            capsuleHeight,
                            settings,
                            hits
                        );
                        var steppedTravel = Vector3.Dot(
                            new Vector3(
                                stepped.x - liftedPosition.x,
                                0f,
                                stepped.z - liftedPosition.z
                            ),
                            direction
                        );
                        var accepted = false;
                        if (steppedTravel >= horizontalLength - DistanceEpsilon)
                        {
                            // 進んだ先（カプセル半径ぶん前方）に足場がある場合だけ段差越えとして採用する。
                            var ahead = stepped + direction * settings.Radius;
                            var support = GroundProbe.Probe(
                                backend,
                                ahead,
                                settings.Radius,
                                capsuleHeight,
                                GroundProbe.ProbeDistance,
                                settings
                            );
                            if (support.Found && support.IsWalkable)
                            {
                                accepted = true;
                                stepAccepted = true;
                                result = stepped;
                                // 段差を越えたので、通常スライド側の接触は無かったことにする。
                                // 壁ヒットが残ると速度が消えて、空中で失速してしまう。
                                hits.Clear();
                            }
                        }

                        if (!accepted && hits.Count > hitCountBeforeStep)
                        {
                            // 棄却した試行の接触は、本来の移動にも押しにも使わせない。
                            hits.RemoveRange(hitCountBeforeStep, hits.Count - hitCountBeforeStep);
                        }
                    }

                    if (
                        supported
                        && !stepAccepted
                        && TryStepOverBlockingHit(
                            backend,
                            position,
                            horizontal,
                            capsuleHeight,
                            settings,
                            hits,
                            hitStart,
                            out var overPosition
                        )
                    )
                    {
                        // 脇の角を越える試行では、進んだ先の真下に角の天面があるとは
                        // 限らない（角を越えた先は元の地面に戻る）。足場の確認は
                        // 段差の範囲いっぱいまで広げ、吸着や落下で戻れることを見る。
                        var hitCountBeforeStep = hits.Count;
                        var stepped = SlideCore(
                            backend,
                            overPosition,
                            horizontal,
                            capsuleHeight,
                            settings,
                            hits
                        );
                        var steppedTravel = Vector3.Dot(
                            new Vector3(stepped.x - overPosition.x, 0f, stepped.z - overPosition.z),
                            direction
                        );
                        var accepted = false;
                        if (steppedTravel >= horizontalLength - DistanceEpsilon)
                        {
                            var ahead = stepped + direction * settings.Radius;
                            var support = GroundProbe.Probe(
                                backend,
                                ahead,
                                settings.Radius,
                                capsuleHeight,
                                settings.StepOffset,
                                settings
                            );
                            if (support.Found && support.IsWalkable)
                            {
                                accepted = true;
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

                // 段差の下り: 真下に地面が無ければ、StepOffset の範囲で吸着させる。
                if (allowSnapDown && displacement.y <= 0f)
                {
                    result = SnapDown(backend, result, capsuleHeight, settings);
                }
            }

            return result;
        }

        private static Vector3 SlideCore(
            IMovementBackend backend,
            Vector3 position,
            Vector3 displacement,
            float capsuleHeight,
            MotorSettings settings,
            List<MotorHit> hits
        )
        {
            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var castRadius = settings.Radius - SkinWidth;
            var remaining = displacement;
            var current = position;
            var pushedOut = false;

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
                if (
                    !CastCapsule(
                        backend,
                        top,
                        bottom,
                        castRadius,
                        direction,
                        distance,
                        settings,
                        out var hit
                    )
                )
                {
                    current += remaining;
                    remaining = Vector3.zero;
                    break;
                }

                if (hit.Distance <= InitialOverlapDistance && !pushedOut)
                {
                    // 開始時点でめり込んでいる場合は、接触としてではなく押し出しとして扱う。
                    // 速度の投影にも使わない。1回の移動で1回までに限る
                    // （角の上では押し出しと落下が釣り合って固まってしまうため）。
                    pushedOut = true;
                    current += hit.Normal * SkinWidth;
                    continue;
                }

                hits.Add(hit);

                // ヒット距離ぴったりまで進むと浮動小数点誤差で次のキャストが
                // 初期重なり扱いになり、法線が壊れる。わずかに手前で止めて実ギャップを残す。
                var advance = Mathf.Max(0f, hit.Distance - DistanceEpsilon);
                current += direction * advance;
                var leftover = remaining - direction * advance;

                var slopeDegrees = Vector3.Angle(hit.Normal, Vector3.up);
                Vector3 planeNormal;
                var horizontalLeftover = new Vector3(leftover.x, 0f, leftover.z).magnitude;
                if (
                    slopeDegrees > hit.Surface.GetSlopeLimitDegrees(settings)
                    && horizontalLeftover > Mathf.Abs(leftover.y)
                )
                {
                    // 制限を超える斜面は垂直な壁として扱い、滑って登れないようにする。
                    // 水平成分が支配的な場合だけに限る。落下や張り付きが主体の接触では
                    // 真の法線で投影しないと、角の上で接線方向へ逃げられず固まってしまう。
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

                remaining = Vector3.ProjectOnPlane(leftover, planeNormal);
            }

            return current;
        }

        // 段差の乗り越え。前方・上からのレイで天面の高さを確認し、
        // 乗り越えられる場合だけ開始位置を持ち上げて返す（実際の移動は呼び出し側がやり直す）。
        private static bool TryStepUp(
            IMovementBackend backend,
            Vector3 position,
            Vector3 horizontal,
            float capsuleHeight,
            MotorSettings settings,
            out Vector3 liftedPosition
        )
        {
            liftedPosition = position;
            var direction = horizontal.normalized;
            var feetY = position.y - capsuleHeight * 0.5f;
            var probeOrigin = new Vector3(
                position.x + direction.x * (settings.Radius + StepProbeMargin),
                feetY + settings.StepOffset + StepProbeMargin,
                position.z + direction.z * (settings.Radius + StepProbeMargin)
            );

            // 最も近いヒットを天面として見る（自分と無効化中の相手は
            // バックエンド側で除かれている）。
            var rayCount = backend.CastRay(
                probeOrigin,
                Vector3.down,
                settings.StepOffset + StepProbeMargin * 2f,
                settings,
                _buffer
            );
            var hit = default(MotorHit);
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
            if (stepHeight <= StepTolerance || stepHeight > settings.StepOffset + StepTolerance)
            {
                return false;
            }

            if (Vector3.Angle(hit.Normal, Vector3.up) > hit.Surface.GetSlopeLimitDegrees(settings))
            {
                return false;
            }

            // 持ち上げた姿勢で何かと重なっていたら、頭上や周囲に余裕がない。
            var lifted = new Vector3(position.x, hit.Point.y + capsuleHeight * 0.5f, position.z);
            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var overlaps = backend.OverlapCapsule(
                lifted + Vector3.up * halfSegment,
                lifted - Vector3.up * halfSegment,
                settings.Radius - OverlapShrink,
                settings,
                _overlapBuffer
            );
            if (overlaps > 0)
            {
                return false;
            }

            liftedPosition = lifted;
            return true;
        }

        // 進路の脇から食い込む縁を越えるための持ち上げ。前方の中央を探る
        // TryStepUp では、進路の脇にある縁の角は拾えない。滑りを止めた接触のうち、
        // 段差以下の高さで前方にある最も高いものまで持ち上げれば角を越えられる。
        // 傾いた箱同士の間に挟まるケースがこれで、中央の探査は間の床しか見ない。
        private static bool TryStepOverBlockingHit(
            IMovementBackend backend,
            Vector3 position,
            Vector3 horizontal,
            float capsuleHeight,
            MotorSettings settings,
            List<MotorHit> slideHits,
            int hitStart,
            out Vector3 liftedPosition
        )
        {
            liftedPosition = position;
            var direction = horizontal.normalized;
            var feetY = position.y - capsuleHeight * 0.5f;
            var bestHeight = 0f;
            var bestHit = default(MotorHit);
            var found = false;
            for (var i = hitStart; i < slideHits.Count; i++)
            {
                var hit = slideHits[i];
                var height = hit.Point.y - feetY;
                if (height <= StepTolerance || height > settings.StepOffset + StepTolerance)
                {
                    continue;
                }

                // 歩ける面は滑りを止めない。壁として止めた接触だけを対象にする。
                if (
                    Vector3.Angle(hit.Normal, Vector3.up)
                    <= hit.Surface.GetSlopeLimitDegrees(settings)
                )
                {
                    continue;
                }

                // 背後の接触は進路の障害ではない。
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

            // 接触点の内側でも面がほぼ同じ高さで終わっていることを確かめる。
            // 急な斜面は内側ほど高くなるため、縁とはここで区別できる。
            // 検証できない場合は縁とみなさない（推測で持ち上げない）。
            var inward = new Vector3(
                bestHit.Point.x - position.x,
                0f,
                bestHit.Point.z - position.z
            );
            if (inward.sqrMagnitude <= MinNormalLengthSquared)
            {
                return false;
            }

            inward.Normalize();
            var probeOrigin = new Vector3(
                bestHit.Point.x + inward.x * StepProbeMargin,
                feetY + settings.StepOffset + StepProbeMargin,
                bestHit.Point.z + inward.z * StepProbeMargin
            );
            var rayCount = backend.CastRay(
                probeOrigin,
                Vector3.down,
                settings.StepOffset + StepProbeMargin * 2f,
                settings,
                _buffer
            );
            var topHit = default(MotorHit);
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

            // 内側で触れた面が、接触した面そのものでなければ縁の天面とは言えない。
            var topCollider = topHit.Surface != null ? topHit.Surface.Collider : null;
            var hitCollider = bestHit.Surface != null ? bestHit.Surface.Collider : null;
            if (topCollider != null && hitCollider != null && topCollider != hitCollider)
            {
                return false;
            }

            // 天面が歩ける面であり、接触点とほぼ同じ高さにあること。
            if (
                Vector3.Angle(topHit.Normal, Vector3.up)
                    > topHit.Surface.GetSlopeLimitDegrees(settings)
                || Mathf.Abs(topHit.Point.y - bestHit.Point.y) > RimTopTolerance
            )
            {
                return false;
            }

            // 持ち上げた姿勢で何かと重なっていたら、頭上や周囲に余裕がない。
            var lifted = new Vector3(
                position.x,
                feetY + bestHeight + capsuleHeight * 0.5f,
                position.z
            );
            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var overlaps = backend.OverlapCapsule(
                lifted + Vector3.up * halfSegment,
                lifted - Vector3.up * halfSegment,
                settings.Radius - OverlapShrink,
                settings,
                _overlapBuffer
            );
            if (overlaps > 0)
            {
                return false;
            }

            liftedPosition = lifted;
            return true;
        }

        // 真下の地面へ吸着させる。底の球で探査し、角への接触は着地面として扱わず、
        // 足元以下にある歩ける面のうち最も近いものへ降ろす。
        private static Vector3 SnapDown(
            IMovementBackend backend,
            Vector3 position,
            float capsuleHeight,
            MotorSettings settings
        )
        {
            var halfSegment = capsuleHeight * 0.5f - settings.Radius;
            var origin = position - Vector3.up * halfSegment;
            var count = backend.CastSphere(
                origin,
                settings.Radius - SkinWidth,
                Vector3.down,
                settings.StepOffset,
                settings,
                _buffer
            );

            var feetY = position.y - capsuleHeight * 0.5f;
            var bestDistance = float.MaxValue;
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

                if (
                    Vector3.Angle(hit.Normal, Vector3.up)
                    > hit.Surface.GetSlopeLimitDegrees(settings)
                )
                {
                    continue;
                }

                bestDistance = hit.Distance;
            }

            if (bestDistance >= float.MaxValue || bestDistance <= SkinWidth)
            {
                return position;
            }

            // スキン分の隙間は残す。床にめり込ませると次の移動キャストが壊れる。
            var landed = position - Vector3.up * (bestDistance - SkinWidth);

            // 着地姿勢で他の形状と重なる場合は吸着しない（縁の角へめり込ませない）。
            var overlaps = backend.OverlapCapsule(
                landed + Vector3.up * halfSegment,
                landed - Vector3.up * halfSegment,
                settings.Radius - OverlapShrink,
                settings,
                _overlapBuffer
            );
            if (overlaps > 0)
            {
                return position;
            }

            return landed;
        }

        private static bool CastCapsule(
            IMovementBackend backend,
            Vector3 top,
            Vector3 bottom,
            float radius,
            Vector3 direction,
            float distance,
            MotorSettings settings,
            out MotorHit closest
        )
        {
            var count = backend.CastCapsule(
                top,
                bottom,
                radius,
                direction,
                distance,
                settings,
                _buffer
            );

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
