using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityKits.Destruction.Editor
{
    public readonly struct ClipPlane
    {
        public readonly Vector3 Point;
        public readonly Vector3 Normal;

        public ClipPlane(Vector3 point, Vector3 normal)
        {
            Point = point;
            Normal = normal;
        }
    }

    internal readonly struct WorkingTriangle
    {
        public readonly FractureTriangle Triangle;
        public readonly bool IsTemporaryWall;

        public WorkingTriangle(in FractureTriangle triangle, bool isTemporaryWall = false)
        {
            Triangle = triangle;
            IsTemporaryWall = isTemporaryWall;
        }
    }

    public static class MeshPlaneClipper
    {
        internal const float PlaneEpsilon = 1e-5f;
        internal const float VectorZeroThresholdSq = 1e-10f;
        private const float DenominatorEpsilon = 1e-12f;
        private const float DegenerateTriangleAreaSq = 1e-10f;
        private const float PolygonAreaEpsilon = 1e-7f;
        private const float CollinearCrossEpsilon = 1e-6f;
        private const float PointInTriangleEpsilon = 1e-5f;
        private const float LoopWeldDistance = 2e-4f;
        private const float LoopWeldDistanceSq = LoopWeldDistance * LoopWeldDistance;
        private const float LoopSearchDistanceMultiplier = 25f;
        private const float ColliderVertexWeldGrid = 500f;
        private const int MaxColliderVertices = 96;
        private const int MaxUInt16VertexCount = 65535;
        private const float MinimumFallbackVolume = 1e-4f;
        private const float MinValidSignedVolumeRatio = 0.05f;
        private const float FallbackBoundsVolumeFactor = 0.5f;
        private const float SingularMatrixThreshold = 1e-8f;
        private const float DegenerateFaceNormalSq = 1e-12f;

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

        public static bool IsFinite(Vector3 v)
        {
            return float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        }

        public static int ClassifyBoundsAgainstPlane(Bounds bounds, Vector3 planePoint, Vector3 planeNormal)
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

        public static Bounds ComputeTrianglesBounds(IReadOnlyList<FractureTriangle> triangles)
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

        public static float ComputeSignedVolume(IReadOnlyList<FractureTriangle> triangles)
        {
            if (triangles == null || triangles.Count == 0)
            {
                return 0f;
            }

            var bounds = ComputeTrianglesBounds(triangles);
            var origin = bounds.center;
            var signedVolume = 0f;
            for (var i = 0; i < triangles.Count; i++)
            {
                var tri = triangles[i];
                var p0 = tri.A.Position - origin;
                var p1 = tri.B.Position - origin;
                var p2 = tri.C.Position - origin;
                signedVolume += Vector3.Dot(p0, Vector3.Cross(p1, p2)) / 6f;
            }

            return Mathf.Abs(signedVolume);
        }

        public static void ClipByPlane(
            IReadOnlyList<FractureTriangle> input,
            Vector3 planePoint,
            Vector3 planeNormal,
            Vector2 interiorCapUv,
            List<FractureTriangle> output,
            out bool hadOpenCut
        )
        {
            output.Clear();
            hadOpenCut = false;
            if (input == null || input.Count == 0)
            {
                return;
            }

            var cutSegments = new List<CutSegment>(64);
            ClipTrianglesByPlaneInternal(input, planePoint, planeNormal, output, cutSegments);
            if (cutSegments.Count >= 2)
            {
                var allClosed = AppendCapTriangles(cutSegments, planePoint, planeNormal, interiorCapUv, output);
                if (!allClosed)
                {
                    hadOpenCut = true;
                }
            }
        }

        public static void SplitByPlane(
            IReadOnlyList<FractureTriangle> input,
            Vector3 planePoint,
            Vector3 planeNormal,
            Vector2 interiorCapUv,
            List<FractureTriangle> negativeSide,
            List<FractureTriangle> positiveSide,
            out bool negativeOpenCut,
            out bool positiveOpenCut
        )
        {
            ClipByPlane(input, planePoint, planeNormal, interiorCapUv, negativeSide, out negativeOpenCut);
            ClipByPlane(input, planePoint, -planeNormal, interiorCapUv, positiveSide, out positiveOpenCut);
        }

        public static FracturePieceResult ClipByConvexPlanes(
            IReadOnlyList<FractureTriangle> sourceTriangles,
            Bounds sourceBounds,
            IReadOnlyList<ClipPlane> planes,
            Vector2 interiorCapUv,
            bool isConvex = true
        )
        {
            if (sourceTriangles == null || sourceTriangles.Count == 0)
            {
                return null;
            }

            var workingA = new List<FractureTriangle>(sourceTriangles.Count);
            var workingB = new List<FractureTriangle>(sourceTriangles.Count);
            var cutSegments = new List<CutSegment>(64);

            for (var i = 0; i < sourceTriangles.Count; i++)
            {
                workingA.Add(sourceTriangles[i]);
            }

            var currentBounds = sourceBounds;
            var hasOpenCut = false;

            for (var p = 0; p < planes.Count && workingA.Count > 0; p++)
            {
                var plane = planes[p];
                if (plane.Normal.sqrMagnitude <= VectorZeroThresholdSq)
                {
                    continue;
                }

                var normal = plane.Normal.normalized;
                var classification = ClassifyBoundsAgainstPlane(currentBounds, plane.Point, normal);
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

                ClipTrianglesByPlaneInternal(workingA, plane.Point, normal, workingB, cutSegments);
                if (cutSegments.Count >= 2)
                {
                    var allClosed = AppendCapTriangles(cutSegments, plane.Point, normal, interiorCapUv, workingB);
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

            return workingA.Count > 0 ? BuildPieceResult(workingA, hasOpenCut, isConvex) : null;
        }

        internal static void ClipWorkingByPlane(
            IReadOnlyList<WorkingTriangle> input,
            Vector3 planePoint,
            Vector3 planeNormal,
            Vector2 interiorCapUv,
            bool markCapAsTemporaryWall,
            List<WorkingTriangle> output,
            out bool hadOpenCut
        )
        {
            output.Clear();
            hadOpenCut = false;
            if (input == null || input.Count == 0)
            {
                return;
            }

            var cutSegments = new List<CutSegment>(64);
            Span<FractureVertex> poly = stackalloc FractureVertex[4];

            for (var i = 0; i < input.Count; i++)
            {
                var working = input[i];
                var tri = working.Triangle;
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
                    output.Add(working);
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
                    AddWorkingTriangleIfValid(output, poly[0], poly[1], poly[2], working.IsTemporaryWall);
                }

                if (polyCount == 4)
                {
                    AddWorkingTriangleIfValid(output, poly[0], poly[2], poly[3], working.IsTemporaryWall);
                }

                if (hasEnter && hasExit && (exitPoint - enterPoint).sqrMagnitude > LoopWeldDistanceSq)
                {
                    cutSegments.Add(new CutSegment(exitPoint, enterPoint));
                }
            }

            if (cutSegments.Count >= 2)
            {
                var capTriangles = new List<FractureTriangle>(cutSegments.Count);
                var allClosed = AppendCapTriangles(cutSegments, planePoint, planeNormal, interiorCapUv, capTriangles);
                if (!allClosed)
                {
                    hadOpenCut = true;
                }

                for (var c = 0; c < capTriangles.Count; c++)
                {
                    output.Add(new WorkingTriangle(capTriangles[c], markCapAsTemporaryWall));
                }
            }
        }

        public static FracturePieceResult BuildPieceResult(
            IReadOnlyList<FractureTriangle> triangles,
            bool hasOpenCut,
            bool isConvex = true
        )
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

            return new FracturePieceResult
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
                IsConvex = isConvex,
            };
        }

        public static Mesh BuildUnityMesh(FracturePieceResult piece, string meshName)
        {
            if (piece == null)
            {
                throw new ArgumentNullException(nameof(piece));
            }

            var mesh = new Mesh
            {
                name = meshName,
                indexFormat = piece.Vertices.Length > MaxUInt16VertexCount ? IndexFormat.UInt32 : IndexFormat.UInt16,
            };
            mesh.SetVertices(piece.Vertices);
            mesh.SetNormals(piece.Normals);
            mesh.SetUVs(0, piece.Uvs);
            mesh.SetTriangles(piece.Triangles, 0, calculateBounds: true);
            return mesh;
        }

        public static float[] ComputeNormalizedMasses(IReadOnlyList<FracturePieceResult> pieces, float totalMass)
        {
            if (pieces == null)
            {
                throw new ArgumentNullException(nameof(pieces));
            }

            var count = pieces.Count;
            if (count == 0)
            {
                return Array.Empty<float>();
            }

            var volumes = new float[count];
            for (var i = 0; i < count; i++)
            {
                volumes[i] = pieces[i].Volume;
            }

            return ComputeNormalizedMasses(volumes, totalMass);
        }

        public static float[] ComputeNormalizedMasses(IReadOnlyList<float> volumes, float totalMass)
        {
            if (volumes == null)
            {
                throw new ArgumentNullException(nameof(volumes));
            }

            var count = volumes.Count;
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
                volumeSum += Mathf.Max(MinimumFallbackVolume, volumes[i]);
            }

            for (var i = 0; i < count; i++)
            {
                var ratio = Mathf.Max(MinimumFallbackVolume, volumes[i]) / volumeSum;
                masses[i] = Mathf.Max(DestructionConstants.MinMass, clampedTotalMass * ratio);
            }

            return masses;
        }

        public static List<FractureTriangle> ExtractModelTriangles(
            GameObject sourceModel,
            float uniformScale,
            out Bounds scaledBounds,
            out Vector3 normalizationOffset
        )
        {
            if (sourceModel == null)
            {
                throw new ArgumentNullException(nameof(sourceModel));
            }

            var meshFilters = sourceModel.GetComponentsInChildren<MeshFilter>(includeInactive: true);
            var rawTriangles = new List<FractureTriangle>(2048);
            var rootWorldToLocal = sourceModel.transform.worldToLocalMatrix;

            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            var verticesBuffer = new List<Vector3>(1024);
            var normalsBuffer = new List<Vector3>(1024);
            var uvsBuffer = new List<Vector2>(1024);
            var indicesBuffer = new List<int>(2048);

            for (var f = 0; f < meshFilters.Length; f++)
            {
                var filter = meshFilters[f];
                var mesh = filter.sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                var toRoot = rootWorldToLocal * filter.transform.localToWorldMatrix;
                var det = toRoot.determinant;
                var canTransformNormals = Mathf.Abs(det) > SingularMatrixThreshold;
                var normalMatrix = canTransformNormals ? toRoot.inverse.transpose : Matrix4x4.identity;
                var flipWinding = det < 0f;

                verticesBuffer.Clear();
                normalsBuffer.Clear();
                uvsBuffer.Clear();
                mesh.GetVertices(verticesBuffer);
                mesh.GetNormals(normalsBuffer);
                mesh.GetUVs(0, uvsBuffer);
                var hasNormals = canTransformNormals && normalsBuffer.Count == verticesBuffer.Count;
                var hasUvs = uvsBuffer.Count == verticesBuffer.Count;

                for (var subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                {
                    if (mesh.GetTopology(subMesh) != MeshTopology.Triangles)
                    {
                        continue;
                    }

                    indicesBuffer.Clear();
                    mesh.GetTriangles(indicesBuffer, subMesh);
                    for (var i = 0; i + 2 < indicesBuffer.Count; i += 3)
                    {
                        var i0 = indicesBuffer[i];
                        var i1 = flipWinding ? indicesBuffer[i + 2] : indicesBuffer[i + 1];
                        var i2 = flipWinding ? indicesBuffer[i + 1] : indicesBuffer[i + 2];

                        var p0 = toRoot.MultiplyPoint3x4(verticesBuffer[i0]) * uniformScale;
                        var p1 = toRoot.MultiplyPoint3x4(verticesBuffer[i1]) * uniformScale;
                        var p2 = toRoot.MultiplyPoint3x4(verticesBuffer[i2]) * uniformScale;

                        var faceNormal = Vector3.Cross(p1 - p0, p2 - p0);
                        if (faceNormal.sqrMagnitude <= DegenerateFaceNormalSq)
                        {
                            continue;
                        }

                        faceNormal.Normalize();

                        var n0 = hasNormals ? normalMatrix.MultiplyVector(normalsBuffer[i0]).normalized : faceNormal;
                        var n1 = hasNormals ? normalMatrix.MultiplyVector(normalsBuffer[i1]).normalized : faceNormal;
                        var n2 = hasNormals ? normalMatrix.MultiplyVector(normalsBuffer[i2]).normalized : faceNormal;

                        var uv0 = hasUvs ? uvsBuffer[i0] : Vector2.zero;
                        var uv1 = hasUvs ? uvsBuffer[i1] : Vector2.zero;
                        var uv2 = hasUvs ? uvsBuffer[i2] : Vector2.zero;

                        min = Vector3.Min(min, p0);
                        min = Vector3.Min(min, p1);
                        min = Vector3.Min(min, p2);
                        max = Vector3.Max(max, p0);
                        max = Vector3.Max(max, p1);
                        max = Vector3.Max(max, p2);

                        rawTriangles.Add(
                            new FractureTriangle(
                                new FractureVertex(p0, n0, uv0),
                                new FractureVertex(p1, n1, uv1),
                                new FractureVertex(p2, n2, uv2)
                            )
                        );
                    }
                }
            }

            if (rawTriangles.Count == 0)
            {
                scaledBounds = default;
                normalizationOffset = Vector3.zero;
                return rawTriangles;
            }

            // 底面を y = 0 かつ XZ 中央揃えに正規化し、床面へそのまま接地させる
            var shift = new Vector3(-(min.x + max.x) * 0.5f, -min.y, -(min.z + max.z) * 0.5f);
            normalizationOffset = shift;
            var normalizedTriangles = new List<FractureTriangle>(rawTriangles.Count);
            for (var i = 0; i < rawTriangles.Count; i++)
            {
                var tri = rawTriangles[i];
                normalizedTriangles.Add(
                    new FractureTriangle(
                        new FractureVertex(tri.A.Position + shift, tri.A.Normal, tri.A.Uv),
                        new FractureVertex(tri.B.Position + shift, tri.B.Normal, tri.B.Uv),
                        new FractureVertex(tri.C.Position + shift, tri.C.Normal, tri.C.Uv)
                    )
                );
            }

            scaledBounds = new Bounds();
            scaledBounds.SetMinMax(min + shift, max + shift);
            return normalizedTriangles;
        }

        private static void ClipTrianglesByPlaneInternal(
            IReadOnlyList<FractureTriangle> input,
            Vector3 planePoint,
            Vector3 planeNormal,
            List<FractureTriangle> output,
            List<CutSegment> cutSegments
        )
        {
            Span<FractureVertex> poly = stackalloc FractureVertex[4];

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
            in FractureVertex v0,
            in FractureVertex v1,
            float d0,
            float d1,
            bool inside0,
            bool inside1,
            Span<FractureVertex> poly,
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
                var hit = FractureVertex.Lerp(v0, v1, t);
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
                var hit = FractureVertex.Lerp(v0, v1, t);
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
            List<FractureTriangle> output,
            in FractureVertex a,
            in FractureVertex b,
            in FractureVertex c
        )
        {
            var cross = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            if (cross.sqrMagnitude <= DegenerateTriangleAreaSq)
            {
                return;
            }

            output.Add(new FractureTriangle(a, b, c));
        }

        private static void AddWorkingTriangleIfValid(
            List<WorkingTriangle> output,
            in FractureVertex a,
            in FractureVertex b,
            in FractureVertex c,
            bool isTemporaryWall
        )
        {
            var cross = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            if (cross.sqrMagnitude <= DegenerateTriangleAreaSq)
            {
                return;
            }

            output.Add(new WorkingTriangle(new FractureTriangle(a, b, c), isTemporaryWall));
        }

        private static bool AppendCapTriangles(
            List<CutSegment> segments,
            Vector3 planePoint,
            Vector3 planeNormal,
            Vector2 interiorCapUv,
            List<FractureTriangle> output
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
            List<FractureTriangle> output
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
            List<FractureTriangle> output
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

        internal static void ComputePlaneBasis(Vector3 normal, out Vector3 tangentU, out Vector3 tangentV)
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
            List<FractureTriangle> output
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
            List<FractureTriangle> output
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
                new FractureTriangle(
                    new FractureVertex(p0, planeNormal, capUv),
                    new FractureVertex(p1, planeNormal, capUv),
                    new FractureVertex(p2, planeNormal, capUv)
                )
            );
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
