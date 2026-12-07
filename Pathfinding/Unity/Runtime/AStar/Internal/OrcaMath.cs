using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar.Internal
{
    internal struct OrcaLine2D
    {
        public float2 Point;
        public float2 Direction;
    }

    internal static class OrcaMath
    {
        public const float Epsilon = 1e-5f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Det(float2 a, float2 b) => a.x * b.y - a.y * b.x;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ComputeResponsibility(byte priorityA, byte priorityB, float weightScale)
        {
            // Lower priority number = higher priority (holds line more strongly)
            var diff = (int)priorityA - (int)priorityB;
            return math.clamp(0.5f + diff * weightScale, 0.0f, 1.0f);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ComputeTangentBasis(float3 normal, out float3 tangentU, out float3 tangentV)
        {
            var n = math.normalizesafe(normal, new float3(0f, 1f, 0f));
            var refAxis = math.abs(n.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
            tangentU = math.normalize(math.cross(refAxis, n));
            tangentV = math.cross(n, tangentU);
        }

        public static OrcaLine2D CreateAgentOrcaLine2D(
            float2 relPos,
            float2 relVel,
            float2 velA,
            float combinedRadius,
            float invTimeHorizon,
            float invTimeStep,
            float responsibility,
            int indexA,
            int indexB
        )
        {
            var distSq = math.lengthsq(relPos);
            var combinedRadiusSq = combinedRadius * combinedRadius;

            float2 u;
            float2 dir;

            if (distSq > combinedRadiusSq)
            {
                // No collision yet: compute vector from cutoff center to relative velocity
                var w = relVel - invTimeHorizon * relPos;
                var wLenSq = math.lengthsq(w);
                var dotProduct = math.dot(w, relPos);

                if (dotProduct < 0f && dotProduct * dotProduct > combinedRadiusSq * wLenSq)
                {
                    // Project onto cutoff circle
                    var wLen = math.sqrt(wLenSq);
                    var unitW = wLen > Epsilon ? w / wLen : new float2(1f, 0f);
                    dir = new float2(unitW.y, -unitW.x);
                    u = (combinedRadius * invTimeHorizon - wLen) * unitW;
                }
                else
                {
                    // Project onto velocity obstacle legs
                    var leg = math.sqrt(math.max(0f, distSq - combinedRadiusSq));
                    var detVal = Det(relPos, w);

                    // Symmetric tie-breaking: both facing agents pick the same handedness so they pass on opposite sides
                    if (math.abs(detVal) < 1e-4f)
                    {
                        detVal = 1f;
                    }

                    if (detVal > 0f)
                    {
                        // Left leg
                        dir =
                            new float2(
                                relPos.x * leg - relPos.y * combinedRadius,
                                relPos.x * combinedRadius + relPos.y * leg
                            ) / distSq;
                    }
                    else
                    {
                        // Right leg
                        dir =
                            -new float2(
                                relPos.x * leg + relPos.y * combinedRadius,
                                -relPos.x * combinedRadius + relPos.y * leg
                            ) / distSq;
                    }

                    var dot2 = math.dot(relVel, dir);
                    u = dot2 * dir - relVel;
                }
            }
            else
            {
                // Already overlapping: push apart within timeStep
                var w = relVel - invTimeStep * relPos;
                var wLen = math.length(w);
                float2 unitW;
                if (wLen > Epsilon)
                {
                    unitW = w / wLen;
                }
                else
                {
                    var angle = (indexA * 1.6180339f + indexB * 0.7548776f) * math.PI * 2f;
                    unitW = new float2(math.cos(angle), math.sin(angle));
                }

                dir = new float2(unitW.y, -unitW.x);
                u = (combinedRadius * invTimeStep - wLen) * unitW;
            }

            return new OrcaLine2D { Point = velA + responsibility * u, Direction = dir };
        }

        public static bool SolveLinearProgram1(
            in FixedList512Bytes<OrcaLine2D> lines,
            int lineNo,
            float radius,
            float2 optVelocity,
            bool directionOpt,
            ref float2 result
        )
        {
            var line = lines[lineNo];
            var dotProduct = math.dot(line.Point, line.Direction);
            var discriminant = dotProduct * dotProduct + radius * radius - math.lengthsq(line.Point);

            if (discriminant < 0f)
            {
                return false;
            }

            var sqrtDiscriminant = math.sqrt(discriminant);
            var tLeft = -dotProduct - sqrtDiscriminant;
            var tRight = -dotProduct + sqrtDiscriminant;

            for (var i = 0; i < lineNo; i++)
            {
                var other = lines[i];
                var denominator = Det(line.Direction, other.Direction);
                var numerator = Det(other.Direction, line.Point - other.Point);

                if (math.abs(denominator) <= Epsilon)
                {
                    if (numerator < 0f)
                    {
                        return false;
                    }

                    continue;
                }

                var t = numerator / denominator;
                if (denominator >= 0f)
                {
                    tRight = math.min(tRight, t);
                }
                else
                {
                    tLeft = math.max(tLeft, t);
                }

                if (tLeft > tRight)
                {
                    return false;
                }
            }

            if (directionOpt)
            {
                result =
                    math.dot(optVelocity, line.Direction) > 0f
                        ? line.Point + tRight * line.Direction
                        : line.Point + tLeft * line.Direction;
            }
            else
            {
                var t = math.dot(line.Direction, optVelocity - line.Point);
                if (t < tLeft)
                {
                    result = line.Point + tLeft * line.Direction;
                }
                else if (t > tRight)
                {
                    result = line.Point + tRight * line.Direction;
                }
                else
                {
                    result = line.Point + t * line.Direction;
                }
            }

            return true;
        }

        public static int SolveLinearProgram2(
            in FixedList512Bytes<OrcaLine2D> lines,
            float radius,
            float2 optVelocity,
            bool directionOpt,
            ref float2 result
        )
        {
            if (directionOpt)
            {
                result = optVelocity * radius;
            }
            else if (math.lengthsq(optVelocity) > radius * radius)
            {
                result = math.normalizesafe(optVelocity) * radius;
            }
            else
            {
                result = optVelocity;
            }

            for (var i = 0; i < lines.Length; i++)
            {
                if (Det(lines[i].Direction, lines[i].Point - result) > 0f)
                {
                    var tempResult = result;
                    if (!SolveLinearProgram1(in lines, i, radius, optVelocity, directionOpt, ref result))
                    {
                        result = tempResult;
                        return i;
                    }
                }
            }

            return lines.Length;
        }

        public static void SolveLinearProgram3(
            in FixedList512Bytes<OrcaLine2D> lines,
            int numObstLines,
            int beginLine,
            float radius,
            ref float2 result
        )
        {
            var distance = 0f;
            var projLines = new FixedList512Bytes<OrcaLine2D>();

            for (var i = beginLine; i < lines.Length; i++)
            {
                if (Det(lines[i].Direction, lines[i].Point - result) > distance)
                {
                    projLines.Clear();
                    for (var k = 0; k < numObstLines && k < lines.Length; k++)
                    {
                        projLines.Add(lines[k]);
                    }

                    for (var j = numObstLines; j < i; j++)
                    {
                        if (projLines.Length >= projLines.Capacity)
                        {
                            break;
                        }

                        var determinant = Det(lines[i].Direction, lines[j].Direction);
                        OrcaLine2D line;

                        if (math.abs(determinant) <= Epsilon)
                        {
                            if (math.dot(lines[i].Direction, lines[j].Direction) > 0f)
                            {
                                continue;
                            }

                            line.Point = 0.5f * (lines[i].Point + lines[j].Point);
                        }
                        else
                        {
                            line.Point =
                                lines[i].Point
                                + (Det(lines[j].Direction, lines[i].Point - lines[j].Point) / determinant)
                                    * lines[i].Direction;
                        }

                        line.Direction = math.normalizesafe(
                            lines[j].Direction - lines[i].Direction,
                            new float2(1f, 0f)
                        );
                        projLines.Add(line);
                    }

                    var tempResult = result;
                    var optDir = new float2(-lines[i].Direction.y, lines[i].Direction.x);
                    if (SolveLinearProgram2(in projLines, radius, optDir, true, ref result) < projLines.Length)
                    {
                        result = tempResult;
                    }

                    distance = Det(lines[i].Direction, lines[i].Point - result);
                }
            }
        }

        public static float2 SolveOrca2D(
            in FixedList512Bytes<OrcaLine2D> lines,
            int numObstLines,
            float maxSpeed,
            float2 preferredVelocity
        )
        {
            var result = preferredVelocity;
            var lineFail = SolveLinearProgram2(in lines, maxSpeed, preferredVelocity, false, ref result);
            if (lineFail < lines.Length)
            {
                SolveLinearProgram3(in lines, numObstLines, lineFail, maxSpeed, ref result);
            }

            return result;
        }
    }
}
