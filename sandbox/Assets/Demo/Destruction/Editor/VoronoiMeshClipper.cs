using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityKits.Destruction.Sandbox.Editor
{
    public readonly struct VoronoiVertex
    {
        private const float NormalZeroThresholdSq = 1e-12f;

        public readonly Vector3 Position;
        public readonly Vector3 Normal;
        public readonly Vector2 Uv;

        public VoronoiVertex(Vector3 position, Vector3 normal, Vector2 uv)
        {
            Position = position;
            Normal = normal;
            Uv = uv;
        }

        public static VoronoiVertex Lerp(in VoronoiVertex a, in VoronoiVertex b, float t)
        {
            var normal = Vector3.Lerp(a.Normal, b.Normal, t);
            if (normal.sqrMagnitude > NormalZeroThresholdSq)
            {
                normal.Normalize();
            }
            else
            {
                normal = a.Normal;
            }

            return new VoronoiVertex(Vector3.Lerp(a.Position, b.Position, t), normal, Vector2.Lerp(a.Uv, b.Uv, t));
        }
    }

    public readonly struct VoronoiInputTriangle
    {
        public readonly VoronoiVertex A;
        public readonly VoronoiVertex B;
        public readonly VoronoiVertex C;

        public VoronoiInputTriangle(in VoronoiVertex a, in VoronoiVertex b, in VoronoiVertex c)
        {
            A = a;
            B = b;
            C = c;
        }
    }

    public sealed class VoronoiCellResult
    {
        public Vector3[] Vertices { get; internal set; } = Array.Empty<Vector3>();
        public Vector3[] Normals { get; internal set; } = Array.Empty<Vector3>();
        public Vector2[] Uvs { get; internal set; } = Array.Empty<Vector2>();
        public int[] Triangles { get; internal set; } = Array.Empty<int>();
        public Vector3 LocalPosition { get; internal set; }
        public Vector3 HalfExtents { get; internal set; }
        public float Volume { get; internal set; }
        public float MinY { get; internal set; }
        public Vector3[] ColliderVertices { get; internal set; } = Array.Empty<Vector3>();
    }

    public static class VoronoiMeshClipper
    {
        private const float PlaneEpsilon = 1e-5f;
        private const float VectorZeroThresholdSq = 1e-10f;
        private const float DenominatorEpsilon = 1e-12f;
        private const float DegenerateTriangleAreaSq = 1e-10f;
        private const float PolygonAreaEpsilon = 1e-7f;
        private const float CollinearCrossEpsilon = 1e-6f;
        private const float PointInTriangleEpsilon = 1e-5f;
        private const float LoopWeldDistance = 2e-4f;
        private const float LoopWeldDistanceSq = LoopWeldDistance * LoopWeldDistance;
        private const float LoopSearchDistanceMultiplier = 25f;
        private const float SiteJitterMargin = 0.15f;
        private const int MaxGridSlots = 4096;
        private const float ColliderVertexWeldGrid = 500f;
        private const int MaxColliderVertices = 96;
        private const int MaxUInt16VertexCount = 65535;
        private const float MinimumFallbackVolume = 1e-4f;
        private const float MinValidSignedVolumeRatio = 0.05f;
        private const float FallbackBoundsVolumeFactor = 0.5f;

        private readonly struct CutSegment
        {
            public readonly Vector3 Start;
            public readonly Vector3 End;

            public CutSegment(Vector3 start, Vector3 end)
            {
                Start = start;
                End = end;
            }
        }

        public static Vector3[] GenerateSites(Bounds bounds, int cellCount, int seed)
        {
            var clampedCount = Mathf.Clamp(
                cellCount,
                VoronoiFractureAsset.MinCellCount,
                VoronoiFractureAsset.MaxCellCount
            );
            var min = bounds.min;
            var size = bounds.size;
            if (!IsFinite(min) || !IsFinite(size))
            {
                throw new ArgumentException("Bounds must have finite min and size.", nameof(bounds));
            }

            var sx = Mathf.Max(size.x, DestructionConstants.MinColliderExtent);
            var sy = Mathf.Max(size.y, DestructionConstants.MinColliderExtent);
            var sz = Mathf.Max(size.z, DestructionConstants.MinColliderExtent);
            var rng = new System.Random(seed);
            var jitterRange = 1f - 2f * SiteJitterMargin;

            var volume = sx * sy * sz;
            var targetCellLength = Mathf.Pow(volume / clampedCount, 1f / 3f);
            var nx = Mathf.Clamp(Mathf.RoundToInt(sx / targetCellLength), 1, clampedCount);
            var ny = Mathf.Clamp(Mathf.RoundToInt(sy / targetCellLength), 1, clampedCount);
            var nz = Mathf.Clamp(Mathf.RoundToInt(sz / targetCellLength), 1, clampedCount);

            var guard = clampedCount * 3;
            while ((long)nx * ny * nz < clampedCount && guard-- > 0)
            {
                var stepX = sx / nx;
                var stepY = sy / ny;
                var stepZ = sz / nz;
                if (stepY >= stepX && stepY >= stepZ && ny < clampedCount)
                {
                    ny++;
                }
                else if (stepX >= stepZ && nx < clampedCount)
                {
                    nx++;
                }
                else if (nz < clampedCount)
                {
                    nz++;
                }
                else
                {
                    break;
                }
            }

            var totalSlotsLong = (long)nx * ny * nz;
            if (totalSlotsLong > MaxGridSlots || totalSlotsLong < clampedCount)
            {
                // 極端なアスペクト比でグリッド配列が肥大化する場合は直接ジッター配置へフォールバック
                var directSites = new Vector3[clampedCount];
                for (var i = 0; i < clampedCount; i++)
                {
                    directSites[i] = new Vector3(
                        min.x + (SiteJitterMargin + (float)rng.NextDouble() * jitterRange) * sx,
                        min.y + (SiteJitterMargin + (float)rng.NextDouble() * jitterRange) * sy,
                        min.z + (SiteJitterMargin + (float)rng.NextDouble() * jitterRange) * sz
                    );
                }

                return directSites;
            }

            var totalSlots = (int)totalSlotsLong;
            var slotIndices = new int[totalSlots];
            for (var i = 0; i < totalSlots; i++)
            {
                slotIndices[i] = i;
            }

            for (var i = totalSlots - 1; i > 0; i--)
            {
                var swapIndex = rng.Next(i + 1);
                (slotIndices[i], slotIndices[swapIndex]) = (slotIndices[swapIndex], slotIndices[i]);
            }

            var cellSizeX = sx / nx;
            var cellSizeY = sy / ny;
            var cellSizeZ = sz / nz;

            var sites = new Vector3[clampedCount];
            for (var i = 0; i < clampedCount; i++)
            {
                var slot = slotIndices[i];
                var ix = slot % nx;
                var iz = (slot / nx) % nz;
                var iy = slot / (nx * nz);

                var rx = SiteJitterMargin + (float)rng.NextDouble() * jitterRange;
                var ry = SiteJitterMargin + (float)rng.NextDouble() * jitterRange;
                var rz = SiteJitterMargin + (float)rng.NextDouble() * jitterRange;

                sites[i] = new Vector3(
                    min.x + (ix + rx) * cellSizeX,
                    min.y + (iy + ry) * cellSizeY,
                    min.z + (iz + rz) * cellSizeZ
                );
            }

            return sites;
        }

        public static List<VoronoiCellResult> Fracture(
            IReadOnlyList<VoronoiInputTriangle> sourceTriangles,
            Bounds sourceBounds,
            int cellCount,
            int seed,
            Vector2 interiorCapUv
        )
        {
            var results = new List<VoronoiCellResult>();
            if (sourceTriangles == null || sourceTriangles.Count == 0)
            {
                return results;
            }

            var sites = GenerateSites(sourceBounds, cellCount, seed);
            var workingA = new List<VoronoiInputTriangle>(sourceTriangles.Count);
            var workingB = new List<VoronoiInputTriangle>(sourceTriangles.Count);
            var cutSegments = new List<CutSegment>(64);
            var neighborOrder = new int[sites.Length];
            var neighborDistSq = new float[sites.Length];

            for (var i = 0; i < sites.Length; i++)
            {
                workingA.Clear();
                for (var t = 0; t < sourceTriangles.Count; t++)
                {
                    workingA.Add(sourceTriangles[t]);
                }

                var currentBounds = sourceBounds;
                var siteA = sites[i];
                var hasOpenCut = false;

                for (var j = 0; j < sites.Length; j++)
                {
                    neighborOrder[j] = j;
                    neighborDistSq[j] = (sites[j] - siteA).sqrMagnitude;
                }

                Array.Sort(neighborDistSq, neighborOrder);

                for (var n = 0; n < sites.Length; n++)
                {
                    var j = neighborOrder[n];
                    if (i == j || workingA.Count == 0)
                    {
                        continue;
                    }

                    var siteB = sites[j];
                    var delta = siteB - siteA;
                    if (delta.sqrMagnitude <= VectorZeroThresholdSq)
                    {
                        continue;
                    }

                    var planeNormal = delta.normalized;
                    var planePoint = (siteA + siteB) * 0.5f;

                    var classification = ClassifyBoundsAgainstPlane(currentBounds, planePoint, planeNormal);
                    if (classification < 0)
                    {
                        continue;
                    }

                    if (classification > 0)
                    {
                        workingA.Clear();
                        break;
                    }

                    workingB.Clear();
                    cutSegments.Clear();

                    ClipTrianglesByPlane(workingA, planePoint, planeNormal, workingB, cutSegments);
                    if (cutSegments.Count >= 2)
                    {
                        var allClosed = AppendCapTriangles(
                            cutSegments,
                            planePoint,
                            planeNormal,
                            interiorCapUv,
                            workingB
                        );
                        if (!allClosed)
                        {
                            hasOpenCut = true;
                        }
                    }

                    (workingA, workingB) = (workingB, workingA);
                    if (workingA.Count > 0)
                    {
                        currentBounds = ComputeTrianglesBounds(workingA);
                    }
                }

                if (workingA.Count > 0)
                {
                    var cell = BuildCellResult(workingA, hasOpenCut);
                    if (cell != null)
                    {
                        results.Add(cell);
                    }
                }
            }

            return results;
        }

        public static Mesh BuildUnityMesh(VoronoiCellResult cell, string meshName)
        {
            if (cell == null)
            {
                throw new ArgumentNullException(nameof(cell));
            }

            var mesh = new Mesh
            {
                name = meshName,
                indexFormat = cell.Vertices.Length > MaxUInt16VertexCount ? IndexFormat.UInt32 : IndexFormat.UInt16,
            };
            mesh.SetVertices(cell.Vertices);
            mesh.SetNormals(cell.Normals);
            mesh.SetUVs(0, cell.Uvs);
            mesh.SetTriangles(cell.Triangles, 0, calculateBounds: true);
            return mesh;
        }

        public static float[] ComputeNormalizedMasses(IReadOnlyList<VoronoiCellResult> cells, float totalMass)
        {
            if (cells == null)
            {
                throw new ArgumentNullException(nameof(cells));
            }

            var count = cells.Count;
            if (count == 0)
            {
                return Array.Empty<float>();
            }

            if (!float.IsFinite(totalMass))
            {
                throw new ArgumentOutOfRangeException(nameof(totalMass), "Total mass must be finite.");
            }

            var masses = new float[count];
            var clampedTotalMass = Mathf.Max(DestructionConstants.MinMass * count, totalMass);
            var volumeSum = 0f;
            for (var i = 0; i < count; i++)
            {
                volumeSum += Mathf.Max(MinimumFallbackVolume, cells[i].Volume);
            }

            for (var i = 0; i < count; i++)
            {
                var ratio = Mathf.Max(MinimumFallbackVolume, cells[i].Volume) / volumeSum;
                masses[i] = Mathf.Max(DestructionConstants.MinMass, clampedTotalMass * ratio);
            }

            return masses;
        }

        private static bool IsFinite(Vector3 v)
        {
            return float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        }

        private static int ClassifyBoundsAgainstPlane(Bounds bounds, Vector3 planePoint, Vector3 planeNormal)
        {
            var center = bounds.center;
            var extents = bounds.extents;
            var radius =
                extents.x * Mathf.Abs(planeNormal.x)
                + extents.y * Mathf.Abs(planeNormal.y)
                + extents.z * Mathf.Abs(planeNormal.z);
            var signedDist = Vector3.Dot(center - planePoint, planeNormal);

            if (signedDist + radius <= PlaneEpsilon)
            {
                return -1;
            }

            if (signedDist - radius >= -PlaneEpsilon)
            {
                return 1;
            }

            return 0;
        }

        private static Bounds ComputeTrianglesBounds(List<VoronoiInputTriangle> triangles)
        {
            var min = triangles[0].A.Position;
            var max = min;

            for (var i = 0; i < triangles.Count; i++)
            {
                var tri = triangles[i];
                min = Vector3.Min(min, tri.A.Position);
                min = Vector3.Min(min, tri.B.Position);
                min = Vector3.Min(min, tri.C.Position);
                max = Vector3.Max(max, tri.A.Position);
                max = Vector3.Max(max, tri.B.Position);
                max = Vector3.Max(max, tri.C.Position);
            }

            var bounds = new Bounds();
            bounds.SetMinMax(min, max);
            return bounds;
        }

        private static void ClipTrianglesByPlane(
            List<VoronoiInputTriangle> input,
            Vector3 planePoint,
            Vector3 planeNormal,
            List<VoronoiInputTriangle> output,
            List<CutSegment> cutSegments
        )
        {
            Span<VoronoiVertex> poly = stackalloc VoronoiVertex[4];

            for (var i = 0; i < input.Count; i++)
            {
                var tri = input[i];
                var dA = Vector3.Dot(tri.A.Position - planePoint, planeNormal);
                var dB = Vector3.Dot(tri.B.Position - planePoint, planeNormal);
                var dC = Vector3.Dot(tri.C.Position - planePoint, planeNormal);

                var insideA = dA <= PlaneEpsilon;
                var insideB = dB <= PlaneEpsilon;
                var insideC = dC <= PlaneEpsilon;

                var insideCount = (insideA ? 1 : 0) + (insideB ? 1 : 0) + (insideC ? 1 : 0);
                if (insideCount == 0)
                {
                    continue;
                }

                if (insideCount == 3)
                {
                    output.Add(tri);
                    continue;
                }

                var polyCount = 0;
                var hasEnter = false;
                var hasExit = false;
                var enterPoint = Vector3.zero;
                var exitPoint = Vector3.zero;

                ProcessEdge(
                    tri.A,
                    tri.B,
                    dA,
                    dB,
                    insideA,
                    insideB,
                    poly,
                    ref polyCount,
                    ref hasEnter,
                    ref enterPoint,
                    ref hasExit,
                    ref exitPoint
                );
                ProcessEdge(
                    tri.B,
                    tri.C,
                    dB,
                    dC,
                    insideB,
                    insideC,
                    poly,
                    ref polyCount,
                    ref hasEnter,
                    ref enterPoint,
                    ref hasExit,
                    ref exitPoint
                );
                ProcessEdge(
                    tri.C,
                    tri.A,
                    dC,
                    dA,
                    insideC,
                    insideA,
                    poly,
                    ref polyCount,
                    ref hasEnter,
                    ref enterPoint,
                    ref hasExit,
                    ref exitPoint
                );

                if (polyCount >= 3)
                {
                    AddTriangleIfValid(output, poly[0], poly[1], poly[2]);
                }

                if (polyCount == 4)
                {
                    AddTriangleIfValid(output, poly[0], poly[2], poly[3]);
                }

                if (hasEnter && hasExit && (exitPoint - enterPoint).sqrMagnitude > LoopWeldDistanceSq)
                {
                    cutSegments.Add(new CutSegment(exitPoint, enterPoint));
                }
            }
        }

        private static void ProcessEdge(
            in VoronoiVertex v0,
            in VoronoiVertex v1,
            float d0,
            float d1,
            bool inside0,
            bool inside1,
            Span<VoronoiVertex> poly,
            ref int polyCount,
            ref bool hasEnter,
            ref Vector3 enterPoint,
            ref bool hasExit,
            ref Vector3 exitPoint
        )
        {
            if (inside0 && inside1)
            {
                if (polyCount < poly.Length)
                {
                    poly[polyCount++] = v1;
                }
            }
            else if (inside0 && !inside1)
            {
                var t = ComputeIntersectionFactor(d0, d1);
                var hit = VoronoiVertex.Lerp(v0, v1, t);
                if (polyCount < poly.Length)
                {
                    poly[polyCount++] = hit;
                }

                hasExit = true;
                exitPoint = hit.Position;
            }
            else if (!inside0 && inside1)
            {
                var t = ComputeIntersectionFactor(d0, d1);
                var hit = VoronoiVertex.Lerp(v0, v1, t);
                if (polyCount < poly.Length)
                {
                    poly[polyCount++] = hit;
                }

                if (polyCount < poly.Length)
                {
                    poly[polyCount++] = v1;
                }

                hasEnter = true;
                enterPoint = hit.Position;
            }
        }

        private static float ComputeIntersectionFactor(float d0, float d1)
        {
            var denom = d0 - d1;
            if (Mathf.Abs(denom) < DenominatorEpsilon)
            {
                return 0.5f;
            }

            return Mathf.Clamp01(d0 / denom);
        }

        private static void AddTriangleIfValid(
            List<VoronoiInputTriangle> output,
            in VoronoiVertex a,
            in VoronoiVertex b,
            in VoronoiVertex c
        )
        {
            var cross = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            if (cross.sqrMagnitude <= DegenerateTriangleAreaSq)
            {
                return;
            }

            output.Add(new VoronoiInputTriangle(a, b, c));
        }

        private static bool AppendCapTriangles(
            List<CutSegment> segments,
            Vector3 planePoint,
            Vector3 planeNormal,
            Vector2 interiorCapUv,
            List<VoronoiInputTriangle> output
        )
        {
            ComputePlaneBasis(planeNormal, out var tangentU, out var tangentV);
            var used = new bool[segments.Count];
            var loop2D = new List<Vector2>(16);
            var openChains = new List<List<Vector3>>(4);
            var openPoints = new List<Vector3>(32);
            var allClosed = true;
            var searchMaxDistSq = LoopWeldDistanceSq * LoopSearchDistanceMultiplier;

            for (var startIdx = 0; startIdx < segments.Count; startIdx++)
            {
                if (used[startIdx])
                {
                    continue;
                }

                used[startIdx] = true;
                var chain = new List<Vector3>(16) { segments[startIdx].Start, segments[startIdx].End };

                var closed = ExtendChainForward(chain, segments, used, searchMaxDistSq);
                if (!closed)
                {
                    // オープン端点の途中から開始した場合でも1本の連続鎖へ復元するため逆端側も延伸する
                    chain.Reverse();
                    closed = ExtendChainForward(chain, segments, used, searchMaxDistSq);
                }

                if (closed && chain.Count >= 3)
                {
                    TryTriangulateCapLoop(
                        chain,
                        loop2D,
                        planePoint,
                        planeNormal,
                        tangentU,
                        tangentV,
                        interiorCapUv,
                        allowSelfIntersectionFallback: false,
                        output
                    );
                    continue;
                }

                allClosed = false;
                if (chain.Count >= 2)
                {
                    openChains.Add(chain);
                    for (var i = 0; i < chain.Count; i++)
                    {
                        openPoints.Add(chain[i]);
                    }
                }
            }

            if (openChains.Count > 0)
            {
                var mergedChain = StitchOpenChains(openChains);
                var emitted = TryTriangulateCapLoop(
                    mergedChain,
                    loop2D,
                    planePoint,
                    planeNormal,
                    tangentU,
                    tangentV,
                    interiorCapUv,
                    allowSelfIntersectionFallback: true,
                    output
                );
                if (!emitted)
                {
                    TryEmitConvexHullCap(
                        openPoints,
                        planePoint,
                        planeNormal,
                        tangentU,
                        tangentV,
                        interiorCapUv,
                        output
                    );
                }
            }

            return allClosed;
        }

        private static bool ExtendChainForward(
            List<Vector3> chain,
            List<CutSegment> segments,
            bool[] used,
            float searchMaxDistSq
        )
        {
            var startPoint = chain[0];
            var currentEnd = chain[chain.Count - 1];

            for (var step = 0; step < segments.Count; step++)
            {
                if ((currentEnd - startPoint).sqrMagnitude <= LoopWeldDistanceSq && chain.Count >= 4)
                {
                    chain.RemoveAt(chain.Count - 1);
                    return true;
                }

                var bestIdx = FindClosestUnusedSegment(currentEnd, segments, used, searchMaxDistSq, out var reverse);
                if (bestIdx < 0)
                {
                    break;
                }

                used[bestIdx] = true;
                currentEnd = reverse ? segments[bestIdx].Start : segments[bestIdx].End;
                chain.Add(currentEnd);
            }

            if ((currentEnd - startPoint).sqrMagnitude <= LoopWeldDistanceSq && chain.Count >= 4)
            {
                chain.RemoveAt(chain.Count - 1);
                return true;
            }

            return false;
        }

        private static int FindClosestUnusedSegment(
            Vector3 target,
            List<CutSegment> segments,
            bool[] used,
            float maxDistSq,
            out bool reverse
        )
        {
            var bestIdx = -1;
            var bestDistSq = maxDistSq;
            reverse = false;

            for (var k = 0; k < segments.Count; k++)
            {
                if (used[k])
                {
                    continue;
                }

                var dStart = (segments[k].Start - target).sqrMagnitude;
                if (dStart < bestDistSq)
                {
                    bestDistSq = dStart;
                    bestIdx = k;
                    reverse = false;
                }

                var dEnd = (segments[k].End - target).sqrMagnitude;
                if (dEnd < bestDistSq)
                {
                    bestDistSq = dEnd;
                    bestIdx = k;
                    reverse = true;
                }
            }

            return bestIdx;
        }

        private static List<Vector3> StitchOpenChains(List<List<Vector3>> openChains)
        {
            if (openChains.Count == 1)
            {
                return openChains[0];
            }

            var remaining = new List<List<Vector3>>(openChains);
            var merged = new List<Vector3>(remaining[0]);
            remaining.RemoveAt(0);

            while (remaining.Count > 0)
            {
                var bestIdx = 0;
                var bestDistSq = float.MaxValue;
                var attachToStart = false;
                var reverseCandidate = false;

                var mergedStart = merged[0];
                var mergedEnd = merged[merged.Count - 1];

                for (var i = 0; i < remaining.Count; i++)
                {
                    var candidate = remaining[i];
                    var candStart = candidate[0];
                    var candEnd = candidate[candidate.Count - 1];

                    var dEndStart = (mergedEnd - candStart).sqrMagnitude;
                    if (dEndStart < bestDistSq)
                    {
                        bestDistSq = dEndStart;
                        bestIdx = i;
                        attachToStart = false;
                        reverseCandidate = false;
                    }

                    var dEndEnd = (mergedEnd - candEnd).sqrMagnitude;
                    if (dEndEnd < bestDistSq)
                    {
                        bestDistSq = dEndEnd;
                        bestIdx = i;
                        attachToStart = false;
                        reverseCandidate = true;
                    }

                    var dStartEnd = (mergedStart - candEnd).sqrMagnitude;
                    if (dStartEnd < bestDistSq)
                    {
                        bestDistSq = dStartEnd;
                        bestIdx = i;
                        attachToStart = true;
                        reverseCandidate = false;
                    }

                    var dStartStart = (mergedStart - candStart).sqrMagnitude;
                    if (dStartStart < bestDistSq)
                    {
                        bestDistSq = dStartStart;
                        bestIdx = i;
                        attachToStart = true;
                        reverseCandidate = true;
                    }
                }

                var chosen = remaining[bestIdx];
                remaining.RemoveAt(bestIdx);
                if (reverseCandidate)
                {
                    chosen.Reverse();
                }

                if (attachToStart)
                {
                    chosen.AddRange(merged);
                    merged = chosen;
                }
                else
                {
                    merged.AddRange(chosen);
                }
            }

            return merged;
        }

        private static bool TryTriangulateCapLoop(
            List<Vector3> loop3D,
            List<Vector2> loop2D,
            Vector3 planePoint,
            Vector3 planeNormal,
            Vector3 tangentU,
            Vector3 tangentV,
            Vector2 interiorCapUv,
            bool allowSelfIntersectionFallback,
            List<VoronoiInputTriangle> output
        )
        {
            loop2D.Clear();
            for (var p = 0; p < loop3D.Count; p++)
            {
                var rel = loop3D[p] - planePoint;
                loop2D.Add(new Vector2(Vector3.Dot(rel, tangentU), Vector3.Dot(rel, tangentV)));
            }

            SimplifyCollinearAndDuplicateVertices(loop3D, loop2D);
            if (loop3D.Count < 3)
            {
                return false;
            }

            if (allowSelfIntersectionFallback && HasSelfIntersection2D(loop2D))
            {
                return false;
            }

            var signedArea = ComputeSignedArea2D(loop2D);
            if (Mathf.Abs(signedArea) <= PolygonAreaEpsilon)
            {
                return false;
            }

            // Unity の左手系で (tangentU, tangentV, planeNormal) に対する表面ワインディングを合わせる
            var expectedPositive = Vector3.Dot(Vector3.Cross(tangentU, tangentV), planeNormal) > 0f;
            if ((signedArea > 0f) != expectedPositive)
            {
                loop3D.Reverse();
                loop2D.Reverse();
            }

            var beforeCount = output.Count;
            TriangulateLoopEarClipping(loop3D, loop2D, planeNormal, interiorCapUv, output);
            return output.Count > beforeCount;
        }

        private static bool HasSelfIntersection2D(List<Vector2> poly)
        {
            var count = poly.Count;
            if (count < 4)
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                var a1 = poly[i];
                var a2 = poly[(i + 1) % count];
                for (var j = i + 2; j < count; j++)
                {
                    if (i == 0 && j == count - 1)
                    {
                        continue;
                    }

                    var b1 = poly[j];
                    var b2 = poly[(j + 1) % count];
                    if (SegmentsProperlyIntersect2D(a1, a2, b1, b2))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool SegmentsProperlyIntersect2D(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2)
        {
            var d1 = Sign2D(b1, a1, a2);
            var d2 = Sign2D(b2, a1, a2);
            var d3 = Sign2D(a1, b1, b2);
            var d4 = Sign2D(a2, b1, b2);

            var straddlesA =
                (d1 > PointInTriangleEpsilon && d2 < -PointInTriangleEpsilon)
                || (d1 < -PointInTriangleEpsilon && d2 > PointInTriangleEpsilon);
            var straddlesB =
                (d3 > PointInTriangleEpsilon && d4 < -PointInTriangleEpsilon)
                || (d3 < -PointInTriangleEpsilon && d4 > PointInTriangleEpsilon);
            return straddlesA && straddlesB;
        }

        private static void TryEmitConvexHullCap(
            List<Vector3> points3D,
            Vector3 planePoint,
            Vector3 planeNormal,
            Vector3 tangentU,
            Vector3 tangentV,
            Vector2 interiorCapUv,
            List<VoronoiInputTriangle> output
        )
        {
            if (points3D.Count < 3)
            {
                return;
            }

            var projected = new List<(Vector2 P2, Vector3 P3)>(points3D.Count);
            for (var i = 0; i < points3D.Count; i++)
            {
                var p3 = points3D[i];
                var duplicate = false;
                for (var k = 0; k < projected.Count; k++)
                {
                    if ((projected[k].P3 - p3).sqrMagnitude <= LoopWeldDistanceSq)
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate)
                {
                    var rel = p3 - planePoint;
                    projected.Add((new Vector2(Vector3.Dot(rel, tangentU), Vector3.Dot(rel, tangentV)), p3));
                }
            }

            if (projected.Count < 3)
            {
                return;
            }

            projected.Sort(
                (a, b) =>
                {
                    var cmpX = a.P2.x.CompareTo(b.P2.x);
                    return cmpX != 0 ? cmpX : a.P2.y.CompareTo(b.P2.y);
                }
            );

            var lower = new List<(Vector2 P2, Vector3 P3)>(projected.Count);
            for (var i = 0; i < projected.Count; i++)
            {
                var pt = projected[i];
                while (lower.Count >= 2 && Cross2D(lower[lower.Count - 2].P2, lower[lower.Count - 1].P2, pt.P2) <= 0f)
                {
                    lower.RemoveAt(lower.Count - 1);
                }

                lower.Add(pt);
            }

            var upper = new List<(Vector2 P2, Vector3 P3)>(projected.Count);
            for (var i = projected.Count - 1; i >= 0; i--)
            {
                var pt = projected[i];
                while (upper.Count >= 2 && Cross2D(upper[upper.Count - 2].P2, upper[upper.Count - 1].P2, pt.P2) <= 0f)
                {
                    upper.RemoveAt(upper.Count - 1);
                }

                upper.Add(pt);
            }

            lower.RemoveAt(lower.Count - 1);
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);

            if (lower.Count < 3)
            {
                return;
            }

            var root = lower[0].P3;
            for (var i = 1; i + 1 < lower.Count; i++)
            {
                EmitCapTriangle(root, lower[i].P3, lower[i + 1].P3, planeNormal, interiorCapUv, output);
            }
        }

        private static float Cross2D(Vector2 o, Vector2 a, Vector2 b)
        {
            return (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
        }

        private static void SimplifyCollinearAndDuplicateVertices(List<Vector3> loop3D, List<Vector2> loop2D)
        {
            var removed = true;
            while (removed && loop2D.Count > 3)
            {
                removed = false;
                var count = loop2D.Count;
                for (var i = 0; i < count; i++)
                {
                    var prev = (i + count - 1) % count;
                    var next = (i + 1) % count;
                    var a = loop2D[prev];
                    var b = loop2D[i];
                    var c = loop2D[next];

                    var ab = b - a;
                    var bc = c - b;
                    if (ab.sqrMagnitude <= LoopWeldDistanceSq || bc.sqrMagnitude <= LoopWeldDistanceSq)
                    {
                        loop3D.RemoveAt(i);
                        loop2D.RemoveAt(i);
                        removed = true;
                        break;
                    }

                    var cross = Mathf.Abs(ab.x * bc.y - ab.y * bc.x);
                    var lenScale = Mathf.Sqrt(ab.sqrMagnitude * bc.sqrMagnitude);
                    if (lenScale > 0f && cross / lenScale <= CollinearCrossEpsilon)
                    {
                        loop3D.RemoveAt(i);
                        loop2D.RemoveAt(i);
                        removed = true;
                        break;
                    }
                }
            }
        }

        private static void ComputePlaneBasis(Vector3 normal, out Vector3 tangentU, out Vector3 tangentV)
        {
            var reference = Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right;
            tangentU = Vector3.Cross(reference, normal).normalized;
            tangentV = Vector3.Cross(normal, tangentU).normalized;
        }

        private static float ComputeSignedArea2D(List<Vector2> poly)
        {
            var area = 0f;
            var count = poly.Count;
            for (var i = 0; i < count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % count];
                area += a.x * b.y - b.x * a.y;
            }

            return area * 0.5f;
        }

        private static void TriangulateLoopEarClipping(
            List<Vector3> loop3D,
            List<Vector2> loop2D,
            Vector3 planeNormal,
            Vector2 capUv,
            List<VoronoiInputTriangle> output
        )
        {
            var indices = new List<int>(loop3D.Count);
            for (var i = 0; i < loop3D.Count; i++)
            {
                indices.Add(i);
            }

            var isCcw = ComputeSignedArea2D(loop2D) > 0f;
            var guard = indices.Count * indices.Count;

            while (indices.Count > 3 && guard-- > 0)
            {
                var earFound = false;
                var count = indices.Count;
                for (var i = 0; i < count; i++)
                {
                    var prev = indices[(i + count - 1) % count];
                    var curr = indices[i];
                    var next = indices[(i + 1) % count];

                    var a = loop2D[prev];
                    var b = loop2D[curr];
                    var c = loop2D[next];

                    var cross = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                    if (isCcw ? cross <= PolygonAreaEpsilon : cross >= -PolygonAreaEpsilon)
                    {
                        continue;
                    }

                    var containsOther = false;
                    for (var k = 0; k < count; k++)
                    {
                        var testIdx = indices[k];
                        if (testIdx == prev || testIdx == curr || testIdx == next)
                        {
                            continue;
                        }

                        if (PointStrictlyInTriangle2D(loop2D[testIdx], a, b, c))
                        {
                            containsOther = true;
                            break;
                        }
                    }

                    if (containsOther)
                    {
                        continue;
                    }

                    EmitCapTriangle(loop3D[prev], loop3D[curr], loop3D[next], planeNormal, capUv, output);
                    indices.RemoveAt(i);
                    earFound = true;
                    break;
                }

                if (!earFound)
                {
                    break;
                }
            }

            if (indices.Count == 3)
            {
                EmitCapTriangle(loop3D[indices[0]], loop3D[indices[1]], loop3D[indices[2]], planeNormal, capUv, output);
            }
            else if (indices.Count > 3)
            {
                // 数値誤差で耳切りが停止した残余多角形はファン分割で補完してキャップ欠損を防ぐ
                var root = loop3D[indices[0]];
                for (var i = 1; i + 1 < indices.Count; i++)
                {
                    EmitCapTriangle(root, loop3D[indices[i]], loop3D[indices[i + 1]], planeNormal, capUv, output);
                }
            }
        }

        private static bool PointStrictlyInTriangle2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            var d1 = Sign2D(p, a, b);
            var d2 = Sign2D(p, b, c);
            var d3 = Sign2D(p, c, a);

            var allPositive = d1 > PointInTriangleEpsilon && d2 > PointInTriangleEpsilon && d3 > PointInTriangleEpsilon;
            var allNegative =
                d1 < -PointInTriangleEpsilon && d2 < -PointInTriangleEpsilon && d3 < -PointInTriangleEpsilon;
            return allPositive || allNegative;
        }

        private static float Sign2D(Vector2 p1, Vector2 p2, Vector2 p3)
        {
            return (p1.x - p3.x) * (p2.y - p3.y) - (p2.x - p3.x) * (p1.y - p3.y);
        }

        private static void EmitCapTriangle(
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 planeNormal,
            Vector2 capUv,
            List<VoronoiInputTriangle> output
        )
        {
            var cross = Vector3.Cross(p1 - p0, p2 - p0);
            if (cross.sqrMagnitude <= DegenerateTriangleAreaSq)
            {
                return;
            }

            if (Vector3.Dot(cross, planeNormal) < 0f)
            {
                (p1, p2) = (p2, p1);
            }

            output.Add(
                new VoronoiInputTriangle(
                    new VoronoiVertex(p0, planeNormal, capUv),
                    new VoronoiVertex(p1, planeNormal, capUv),
                    new VoronoiVertex(p2, planeNormal, capUv)
                )
            );
        }

        private static VoronoiCellResult BuildCellResult(List<VoronoiInputTriangle> triangles, bool hasOpenCut)
        {
            var triCount = triangles.Count;
            if (triCount == 0)
            {
                return null;
            }

            var weightedCenter = Vector3.zero;
            var totalArea = 0f;
            var min = triangles[0].A.Position;
            var max = min;

            for (var i = 0; i < triCount; i++)
            {
                var tri = triangles[i];
                var area =
                    Vector3.Cross(tri.B.Position - tri.A.Position, tri.C.Position - tri.A.Position).magnitude * 0.5f;
                var triCenter = (tri.A.Position + tri.B.Position + tri.C.Position) / 3f;
                weightedCenter += triCenter * area;
                totalArea += area;

                min = Vector3.Min(min, tri.A.Position);
                min = Vector3.Min(min, tri.B.Position);
                min = Vector3.Min(min, tri.C.Position);
                max = Vector3.Max(max, tri.A.Position);
                max = Vector3.Max(max, tri.B.Position);
                max = Vector3.Max(max, tri.C.Position);
            }

            var localPosition = totalArea > CollinearCrossEpsilon ? weightedCenter / totalArea : (min + max) * 0.5f;

            var vertexCount = triCount * 3;
            var vertices = new Vector3[vertexCount];
            var normals = new Vector3[vertexCount];
            var uvs = new Vector2[vertexCount];
            var indices = new int[vertexCount];

            var signedVolume = 0f;
            var localMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var localMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (var i = 0; i < triCount; i++)
            {
                var tri = triangles[i];
                var baseIdx = i * 3;

                var p0 = tri.A.Position - localPosition;
                var p1 = tri.B.Position - localPosition;
                var p2 = tri.C.Position - localPosition;

                vertices[baseIdx] = p0;
                vertices[baseIdx + 1] = p1;
                vertices[baseIdx + 2] = p2;

                normals[baseIdx] = tri.A.Normal;
                normals[baseIdx + 1] = tri.B.Normal;
                normals[baseIdx + 2] = tri.C.Normal;

                uvs[baseIdx] = tri.A.Uv;
                uvs[baseIdx + 1] = tri.B.Uv;
                uvs[baseIdx + 2] = tri.C.Uv;

                indices[baseIdx] = baseIdx;
                indices[baseIdx + 1] = baseIdx + 1;
                indices[baseIdx + 2] = baseIdx + 2;

                signedVolume += Vector3.Dot(p0, Vector3.Cross(p1, p2)) / 6f;

                localMin = Vector3.Min(localMin, p0);
                localMin = Vector3.Min(localMin, p1);
                localMin = Vector3.Min(localMin, p2);
                localMax = Vector3.Max(localMax, p0);
                localMax = Vector3.Max(localMax, p1);
                localMax = Vector3.Max(localMax, p2);
            }

            var boundsSize = localMax - localMin;
            var boundsVolume =
                Mathf.Max(DestructionConstants.MinColliderExtent, boundsSize.x)
                * Mathf.Max(DestructionConstants.MinColliderExtent, boundsSize.y)
                * Mathf.Max(DestructionConstants.MinColliderExtent, boundsSize.z);
            var volume = Mathf.Abs(signedVolume);
            if (hasOpenCut || volume < MinimumFallbackVolume || volume < boundsVolume * MinValidSignedVolumeRatio)
            {
                volume = Mathf.Max(MinimumFallbackVolume, boundsVolume * FallbackBoundsVolumeFactor);
            }

            // DestructibleGraphBuilder は LocalPosition 中心の対称 AABB で隣接判定するため両端の最大値を採用
            var halfExtents = new Vector3(
                Mathf.Max(
                    DestructionConstants.MinColliderExtent,
                    Mathf.Max(Mathf.Abs(localMin.x), Mathf.Abs(localMax.x))
                ),
                Mathf.Max(
                    DestructionConstants.MinColliderExtent,
                    Mathf.Max(Mathf.Abs(localMin.y), Mathf.Abs(localMax.y))
                ),
                Mathf.Max(
                    DestructionConstants.MinColliderExtent,
                    Mathf.Max(Mathf.Abs(localMin.z), Mathf.Abs(localMax.z))
                )
            );

            var colliderVertices = ExtractColliderVertices(vertices, halfExtents);

            return new VoronoiCellResult
            {
                Vertices = vertices,
                Normals = normals,
                Uvs = uvs,
                Triangles = indices,
                LocalPosition = localPosition,
                HalfExtents = halfExtents,
                Volume = volume,
                MinY = min.y,
                ColliderVertices = colliderVertices,
            };
        }

        private static Vector3[] ExtractColliderVertices(Vector3[] localVertices, Vector3 halfExtents)
        {
            var unique = new List<Vector3>(Mathf.Min(localVertices.Length, MaxColliderVertices));
            var seen = new HashSet<Vector3Int>();

            var insetExtents = DestructibleGraphBuilder.ComputeInsetHalfExtents(halfExtents);
            var scaleX = halfExtents.x > PlaneEpsilon ? insetExtents.x / halfExtents.x : 1f;
            var scaleY = halfExtents.y > PlaneEpsilon ? insetExtents.y / halfExtents.y : 1f;
            var scaleZ = halfExtents.z > PlaneEpsilon ? insetExtents.z / halfExtents.z : 1f;

            for (var i = 0; i < localVertices.Length; i++)
            {
                var v = localVertices[i];
                var key = new Vector3Int(
                    Mathf.RoundToInt(v.x * ColliderVertexWeldGrid),
                    Mathf.RoundToInt(v.y * ColliderVertexWeldGrid),
                    Mathf.RoundToInt(v.z * ColliderVertexWeldGrid)
                );
                if (seen.Add(key))
                {
                    unique.Add(new Vector3(v.x * scaleX, v.y * scaleY, v.z * scaleZ));
                }
            }

            if (unique.Count <= MaxColliderVertices)
            {
                return unique.ToArray();
            }

            // 凸包の縮退を防ぐため各軸の最小・最大極値頂点を優先確保してから残りを均等サンプリング
            var minX = 0;
            var maxX = 0;
            var minY = 0;
            var maxY = 0;
            var minZ = 0;
            var maxZ = 0;
            for (var i = 1; i < unique.Count; i++)
            {
                var p = unique[i];
                if (p.x < unique[minX].x)
                {
                    minX = i;
                }

                if (p.x > unique[maxX].x)
                {
                    maxX = i;
                }

                if (p.y < unique[minY].y)
                {
                    minY = i;
                }

                if (p.y > unique[maxY].y)
                {
                    maxY = i;
                }

                if (p.z < unique[minZ].z)
                {
                    minZ = i;
                }

                if (p.z > unique[maxZ].z)
                {
                    maxZ = i;
                }
            }

            var selectedIndices = new HashSet<int> { minX, maxX, minY, maxY, minZ, maxZ };
            var sampled = new List<Vector3>(MaxColliderVertices);
            foreach (var idx in selectedIndices)
            {
                sampled.Add(unique[idx]);
            }

            var remaining = MaxColliderVertices - sampled.Count;
            if (remaining > 0)
            {
                var step = (float)unique.Count / remaining;
                for (var i = 0; i < remaining; i++)
                {
                    var candidate = Mathf.Min(unique.Count - 1, Mathf.FloorToInt(i * step));
                    while (candidate < unique.Count && !selectedIndices.Add(candidate))
                    {
                        candidate++;
                    }

                    if (candidate < unique.Count)
                    {
                        sampled.Add(unique[candidate]);
                    }
                }
            }

            return sampled.ToArray();
        }
    }
}
