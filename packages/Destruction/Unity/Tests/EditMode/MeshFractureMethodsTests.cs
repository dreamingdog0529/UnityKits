using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;
using UnityKits.Destruction.Editor;

namespace UnityKits.Destruction.Tests
{
    public sealed class MeshFractureMethodsTests
    {
        private static readonly Vector2 _capUv = new Vector2(0.4f, 0.1f);
        private static readonly Vector3 _cubeSize = new Vector3(2f, 3f, 2f);
        private static readonly Vector3 _rayDirection = new Vector3(0.731f, 0.517f, 0.445f).normalized;

        [Test]
        public void Voronoi_FracturesCube_PreservesVolumeWithoutOverlapAndBuildsColliders()
        {
            var method = new VoronoiFractureMethod(new VoronoiFractureSettings(cellCount: 12, seed: 7));
            AssertStandardFractureInvariants(method, expectedMinPieces: 10, expectAllConvex: true);
        }

        [Test]
        public void PlaneSlicing_FracturesCube_PreservesVolumeWithoutOverlapAndBuildsColliders()
        {
            var method = new PlaneSlicingFractureMethod(
                new PlaneSlicingFractureSettings(targetPieceCount: 12, seed: 13, angleJitter: 0.15f)
            );
            AssertStandardFractureInvariants(method, expectedMinPieces: 10, expectAllConvex: true);
        }

        [Test]
        public void Radial_FracturesCube_PreservesVolumeWithoutOverlapAndRespondsToCenter()
        {
            var centerMethod = new RadialFractureMethod(
                new RadialFractureSettings(
                    impactCenterNormalized: new Vector3(0.5f, 0.5f, 0.5f),
                    spokeCount: 8,
                    ringCount: 2,
                    depthSlices: 1,
                    angleJitter: 0.1f,
                    seed: 19
                )
            );
            var centerPieces = AssertStandardFractureInvariants(
                centerMethod,
                expectedMinPieces: 8,
                expectAllConvex: true
            );

            var shiftedMethod = new RadialFractureMethod(
                new RadialFractureSettings(
                    impactCenterNormalized: new Vector3(0.2f, 0.8f, 0.5f),
                    spokeCount: 8,
                    ringCount: 2,
                    depthSlices: 1,
                    angleJitter: 0.1f,
                    seed: 19
                )
            );
            var shiftedPieces = AssertStandardFractureInvariants(
                shiftedMethod,
                expectedMinPieces: 8,
                expectAllConvex: true
            );

            var centerMean = ComputeMeanLocalPosition(centerPieces);
            var shiftedMean = ComputeMeanLocalPosition(shiftedPieces);
            Assert.That(
                Vector3.Distance(centerMean, shiftedMean),
                Is.GreaterThan(0.1f),
                "Radial impact center shift must move the fragment distribution."
            );
        }

        [Test]
        public void BrickGrid_FracturesCube_PreservesVolumeWithoutOverlapAndSupportsRunningBond()
        {
            var pureGrid = new BrickGridFractureMethod(
                new BrickGridFractureSettings(new Vector3Int(3, 4, 2), runningBondOffset: 0f)
            );
            var gridPieces = AssertStandardFractureInvariants(pureGrid, expectedMinPieces: 24, expectAllConvex: true);
            Assert.That(gridPieces.Count, Is.EqualTo(24));

            var runningBond = new BrickGridFractureMethod(
                new BrickGridFractureSettings(new Vector3Int(3, 4, 2), runningBondOffset: 0.5f)
            );
            var brickPieces = AssertStandardFractureInvariants(
                runningBond,
                expectedMinPieces: 28,
                expectAllConvex: true
            );
            Assert.That(
                brickPieces.Count,
                Is.EqualTo(28),
                "Odd rows with 0.5 running bond offset must produce one extra edge brick per staggered row."
            );
        }

        [Test]
        public void Splinter_FracturesCube_ElongatesAlongConfiguredFiberDirection()
        {
            var verticalMethod = new SplinterFractureMethod(
                new SplinterFractureSettings(Vector3.up, pieceCount: 14, fiberElongation: 6f, seed: 31)
            );
            var verticalPieces = AssertStandardFractureInvariants(
                verticalMethod,
                expectedMinPieces: 10,
                expectAllConvex: true
            );

            var horizontalMethod = new SplinterFractureMethod(
                new SplinterFractureSettings(Vector3.right, pieceCount: 14, fiberElongation: 6f, seed: 31)
            );
            var horizontalPieces = AssertStandardFractureInvariants(
                horizontalMethod,
                expectedMinPieces: 10,
                expectAllConvex: true
            );

            var verticalAvgYOverX = ComputeAverageExtentRatio(verticalPieces, numeratorAxis: 1, denominatorAxis: 0);
            var horizontalAvgXOverY = ComputeAverageExtentRatio(horizontalPieces, numeratorAxis: 0, denominatorAxis: 1);

            Assert.That(
                verticalAvgYOverX,
                Is.GreaterThan(1.5f),
                "Vertical fiber direction must produce vertically elongated splinters."
            );
            Assert.That(
                horizontalAvgXOverY,
                Is.GreaterThan(1.0f),
                "Horizontal fiber direction must rotate splinter elongation along X."
            );
        }

        [Test]
        public void NoiseCutter_FracturesCube_PreservesVolumeWithoutOverlapAndReflectsIrregularity()
        {
            var flatMethod = new NoiseCutterFractureMethod(
                new NoiseCutterFractureSettings(targetPieceCount: 6, irregularity: 0f, surfaceSubdivisions: 3, seed: 42)
            );
            var flatPieces = AssertStandardFractureInvariants(flatMethod, expectedMinPieces: 6, expectAllConvex: true);
            Assert.That(flatPieces.Count, Is.EqualTo(6));

            var roughMethod = new NoiseCutterFractureMethod(
                new NoiseCutterFractureSettings(
                    targetPieceCount: 8,
                    irregularity: 0.6f,
                    surfaceSubdivisions: 3,
                    seed: 42
                )
            );
            var roughPieces = AssertStandardFractureInvariants(
                roughMethod,
                expectedMinPieces: 8,
                expectAllConvex: false
            );

            var distinctCapNormalCount = CountDistinctCapNormals(roughPieces, _capUv);
            Assert.That(
                distinctCapNormalCount,
                Is.GreaterThan(6),
                "Noise cutter with positive irregularity must generate angled irregular cap facets."
            );
        }

        [Test]
        public void AllMethods_SameSettingsAndSeed_AreDeterministic()
        {
            var triangles = BuildCubeTriangles(_cubeSize, out var bounds);
            var input = new FractureInput(triangles, bounds, _capUv);

            IMeshFractureMethod[] firstMethods =
            {
                new VoronoiFractureMethod(new VoronoiFractureSettings(8, 55)),
                new PlaneSlicingFractureMethod(new PlaneSlicingFractureSettings(8, 55, 0.2f)),
                new RadialFractureMethod(new RadialFractureSettings(new Vector3(0.4f, 0.6f, 0.5f), 6, 2, 1, 0.1f, 55)),
                new BrickGridFractureMethod(new BrickGridFractureSettings(new Vector3Int(2, 3, 2), 0.5f)),
                new SplinterFractureMethod(new SplinterFractureSettings(Vector3.up, 8, 5f, 55)),
                new NoiseCutterFractureMethod(new NoiseCutterFractureSettings(6, 0.4f, 2, 55)),
            };
            IMeshFractureMethod[] secondMethods =
            {
                new VoronoiFractureMethod(new VoronoiFractureSettings(8, 55)),
                new PlaneSlicingFractureMethod(new PlaneSlicingFractureSettings(8, 55, 0.2f)),
                new RadialFractureMethod(new RadialFractureSettings(new Vector3(0.4f, 0.6f, 0.5f), 6, 2, 1, 0.1f, 55)),
                new BrickGridFractureMethod(new BrickGridFractureSettings(new Vector3Int(2, 3, 2), 0.5f)),
                new SplinterFractureMethod(new SplinterFractureSettings(Vector3.up, 8, 5f, 55)),
                new NoiseCutterFractureMethod(new NoiseCutterFractureSettings(6, 0.4f, 2, 55)),
            };

            for (var m = 0; m < firstMethods.Length; m++)
            {
                var first = firstMethods[m].Fracture(input);
                var second = secondMethods[m].Fracture(input);

                Assert.That(second.Count, Is.EqualTo(first.Count), $"{firstMethods[m].Kind} count mismatch.");
                for (var i = 0; i < first.Count; i++)
                {
                    Assert.That(
                        second[i].LocalPosition,
                        Is.EqualTo(first[i].LocalPosition),
                        $"{firstMethods[m].Kind} piece {i} LocalPosition mismatch."
                    );
                    Assert.That(
                        second[i].Vertices.Length,
                        Is.EqualTo(first[i].Vertices.Length),
                        $"{firstMethods[m].Kind} piece {i} vertex count mismatch."
                    );
                }
            }
        }

        [Test]
        public void BoundaryInputs_InvalidOrExtremeValues_AreClampedSafely()
        {
            var triangles = BuildCubeTriangles(_cubeSize, out var bounds);
            var input = new FractureInput(triangles, bounds, _capUv);

            var zeroFiber = new SplinterFractureMethod(
                new SplinterFractureSettings(Vector3.zero, pieceCount: 1, fiberElongation: float.NaN, seed: 5)
            );
            var nanFiber = new SplinterFractureMethod(
                new SplinterFractureSettings(
                    new Vector3(float.NaN, float.PositiveInfinity, 0f),
                    pieceCount: 6,
                    fiberElongation: -3f,
                    seed: 5
                )
            );
            var clampedBrick = new BrickGridFractureMethod(
                new BrickGridFractureSettings(new Vector3Int(1, 1, 1), runningBondOffset: float.NaN)
            );
            var clampedRadial = new RadialFractureMethod(
                new RadialFractureSettings(
                    new Vector3(float.NaN, 5f, -2f),
                    spokeCount: 1,
                    ringCount: 0,
                    depthSlices: 0,
                    angleJitter: 2f,
                    seed: 5
                )
            );
            var clampedNoise = new NoiseCutterFractureMethod(
                new NoiseCutterFractureSettings(
                    targetPieceCount: 4,
                    irregularity: float.NaN,
                    surfaceSubdivisions: 1,
                    seed: 5
                )
            );

            IMeshFractureMethod[] methods = { zeroFiber, nanFiber, clampedBrick, clampedRadial, clampedNoise };
            for (var m = 0; m < methods.Length; m++)
            {
                var pieces = methods[m].Fracture(input);
                Assert.That(
                    pieces.Count,
                    Is.GreaterThanOrEqualTo(FractureConstants.MinPieceCount),
                    $"{methods[m].Kind} boundary clamping must still produce pieces."
                );
                for (var i = 0; i < pieces.Count; i++)
                {
                    AssertPieceFinite(pieces[i], methods[m].Kind, i);
                }
            }
        }

        private static IReadOnlyList<FracturePieceResult> AssertStandardFractureInvariants(
            IMeshFractureMethod method,
            int expectedMinPieces,
            bool expectAllConvex
        )
        {
            var triangles = BuildCubeTriangles(_cubeSize, out var bounds);
            var input = new FractureInput(triangles, bounds, _capUv);
            var pieces = method.Fracture(input);

            Assert.That(
                pieces.Count,
                Is.GreaterThanOrEqualTo(expectedMinPieces),
                $"{method.Kind} produced too few pieces."
            );

            var expectedVolume = _cubeSize.x * _cubeSize.y * _cubeSize.z;
            var volumeSum = 0f;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var capVertexCount = 0;
            var physicsMaterial = DestructibleGraphBuilder.CreateCollisionEventMaterial();

            for (var i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                AssertPieceFinite(piece, method.Kind, i);
                Assert.That(piece.Vertices.Length, Is.GreaterThanOrEqualTo(12), $"{method.Kind} piece {i} vertices.");
                Assert.That(piece.Triangles.Length, Is.GreaterThanOrEqualTo(12), $"{method.Kind} piece {i} triangles.");
                Assert.That(piece.Volume, Is.GreaterThan(0f), $"{method.Kind} piece {i} volume.");
                Assert.That(piece.IsConvex, Is.EqualTo(expectAllConvex), $"{method.Kind} piece {i} convexity flag.");
                Assert.That(
                    piece.ColliderVertices.Length,
                    Is.GreaterThanOrEqualTo(DestructionConstants.MinConvexHullVertexCount),
                    $"{method.Kind} piece {i} collider vertices."
                );

                volumeSum += piece.Volume;

                for (var v = 0; v < piece.Vertices.Length; v++)
                {
                    var worldVertex = piece.Vertices[v] + piece.LocalPosition;
                    min = Vector3.Min(min, worldVertex);
                    max = Vector3.Max(max, worldVertex);
                    if ((piece.Uvs[v] - _capUv).sqrMagnitude < 1e-6f)
                    {
                        capVertexCount++;
                    }
                }

                var nativeVerts = new NativeArray<float3>(piece.ColliderVertices.Length, Allocator.Temp);
                try
                {
                    for (var v = 0; v < piece.ColliderVertices.Length; v++)
                    {
                        nativeVerts[v] = piece.ColliderVertices[v];
                    }

                    var collider = DestructibleGraphBuilder.CreateChunkConvexCollider(
                        nativeVerts,
                        CollisionFilter.Default,
                        physicsMaterial
                    );
                    Assert.That(collider.IsCreated, Is.True, $"{method.Kind} piece {i} convex collider creation.");
                    collider.Dispose();
                }
                finally
                {
                    nativeVerts.Dispose();
                }
            }

            var volumeToleranceRatio = expectAllConvex ? 0.01f : 0.05f;
            Assert.That(
                volumeSum,
                Is.EqualTo(expectedVolume).Within(expectedVolume * volumeToleranceRatio),
                $"{method.Kind} total volume must match source volume."
            );
            Assert.That(capVertexCount, Is.GreaterThan(0), $"{method.Kind} must emit interior cap faces.");
            Assert.That(min.x, Is.EqualTo(bounds.min.x).Within(1e-2f));
            Assert.That(min.y, Is.EqualTo(bounds.min.y).Within(1e-2f));
            Assert.That(min.z, Is.EqualTo(bounds.min.z).Within(1e-2f));
            Assert.That(max.x, Is.EqualTo(bounds.max.x).Within(1e-2f));
            Assert.That(max.y, Is.EqualTo(bounds.max.y).Within(1e-2f));
            Assert.That(max.z, Is.EqualTo(bounds.max.z).Within(1e-2f));

            AssertNoPieceOverlap(pieces, bounds, method.Kind);
            return pieces;
        }

        private static void AssertPieceFinite(FracturePieceResult piece, FractureMethodKind kind, int index)
        {
            Assert.That(
                float.IsFinite(piece.LocalPosition.x)
                    && float.IsFinite(piece.LocalPosition.y)
                    && float.IsFinite(piece.LocalPosition.z),
                Is.True,
                $"{kind} piece {index} LocalPosition must be finite."
            );
            Assert.That(float.IsFinite(piece.Volume), Is.True, $"{kind} piece {index} Volume must be finite.");
            for (var v = 0; v < piece.Vertices.Length; v++)
            {
                var p = piece.Vertices[v];
                var n = piece.Normals[v];
                Assert.That(
                    float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z),
                    Is.True,
                    $"{kind} piece {index} vertex {v} must be finite."
                );
                Assert.That(
                    float.IsFinite(n.x) && float.IsFinite(n.y) && float.IsFinite(n.z),
                    Is.True,
                    $"{kind} piece {index} normal {v} must be finite."
                );
            }
        }

        private static void AssertNoPieceOverlap(
            IReadOnlyList<FracturePieceResult> pieces,
            Bounds bounds,
            FractureMethodKind kind
        )
        {
            // 非軸平行の決定的サンプル点で複数破片の同時内包（体積重複）が発生しないことを検証
            const int samplesPerAxis = 7;
            var overlapCount = 0;
            var totalSamples = 0;
            var coveredSamples = 0;

            for (var ix = 0; ix < samplesPerAxis; ix++)
            {
                var tx = (ix + 0.37f) / samplesPerAxis;
                for (var iy = 0; iy < samplesPerAxis; iy++)
                {
                    var ty = (iy + 0.53f) / samplesPerAxis;
                    for (var iz = 0; iz < samplesPerAxis; iz++)
                    {
                        var tz = (iz + 0.61f) / samplesPerAxis;
                        var samplePoint = new Vector3(
                            Mathf.Lerp(bounds.min.x, bounds.max.x, tx),
                            Mathf.Lerp(bounds.min.y, bounds.max.y, ty),
                            Mathf.Lerp(bounds.min.z, bounds.max.z, tz)
                        );
                        totalSamples++;

                        var containingPieces = 0;
                        for (var p = 0; p < pieces.Count; p++)
                        {
                            if (IsPointInsidePiece(samplePoint, pieces[p]))
                            {
                                containingPieces++;
                            }
                        }

                        if (containingPieces > 0)
                        {
                            coveredSamples++;
                        }

                        if (containingPieces > 1)
                        {
                            overlapCount++;
                        }
                    }
                }
            }

            Assert.That(
                overlapCount,
                Is.EqualTo(0),
                $"{kind} must not produce overlapping fragments (overlapping sample points={overlapCount})."
            );
            Assert.That(
                coveredSamples,
                Is.GreaterThanOrEqualTo(Mathf.FloorToInt(totalSamples * 0.9f)),
                $"{kind} fragments must cover the source volume without large internal voids."
            );
        }

        private static bool IsPointInsidePiece(Vector3 worldPoint, FracturePieceResult piece)
        {
            var localPoint = worldPoint - piece.LocalPosition;
            var half = piece.HalfExtents;
            if (
                Mathf.Abs(localPoint.x) > half.x + 1e-4f
                || Mathf.Abs(localPoint.y) > half.y + 1e-4f
                || Mathf.Abs(localPoint.z) > half.z + 1e-4f
            )
            {
                return false;
            }

            var verts = piece.Vertices;
            var tris = piece.Triangles;
            var hitCount = 0;
            for (var i = 0; i + 2 < tris.Length; i += 3)
            {
                if (
                    RayIntersectsTriangle(
                        localPoint,
                        _rayDirection,
                        verts[tris[i]],
                        verts[tris[i + 1]],
                        verts[tris[i + 2]]
                    )
                )
                {
                    hitCount++;
                }
            }

            return (hitCount & 1) == 1;
        }

        private static bool RayIntersectsTriangle(Vector3 origin, Vector3 dir, Vector3 v0, Vector3 v1, Vector3 v2)
        {
            const float eps = 1e-6f;
            var edge1 = v1 - v0;
            var edge2 = v2 - v0;
            var h = Vector3.Cross(dir, edge2);
            var a = Vector3.Dot(edge1, h);
            if (Mathf.Abs(a) < eps)
            {
                return false;
            }

            var f = 1f / a;
            var s = origin - v0;
            var u = f * Vector3.Dot(s, h);
            if (u < 0f || u > 1f)
            {
                return false;
            }

            var q = Vector3.Cross(s, edge1);
            var v = f * Vector3.Dot(dir, q);
            if (v < 0f || u + v > 1f)
            {
                return false;
            }

            var t = f * Vector3.Dot(edge2, q);
            return t > eps;
        }

        private static Vector3 ComputeMeanLocalPosition(IReadOnlyList<FracturePieceResult> pieces)
        {
            var sum = Vector3.zero;
            for (var i = 0; i < pieces.Count; i++)
            {
                sum += pieces[i].LocalPosition;
            }

            return pieces.Count > 0 ? sum / pieces.Count : Vector3.zero;
        }

        private static float ComputeAverageExtentRatio(
            IReadOnlyList<FracturePieceResult> pieces,
            int numeratorAxis,
            int denominatorAxis
        )
        {
            var sum = 0f;
            for (var i = 0; i < pieces.Count; i++)
            {
                var ext = pieces[i].HalfExtents;
                var num = ext[numeratorAxis];
                var den = Mathf.Max(1e-4f, ext[denominatorAxis]);
                sum += num / den;
            }

            return pieces.Count > 0 ? sum / pieces.Count : 0f;
        }

        private static int CountDistinctCapNormals(IReadOnlyList<FracturePieceResult> pieces, Vector2 capUv)
        {
            var unique = new HashSet<Vector3Int>();
            for (var i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                for (var v = 0; v < piece.Uvs.Length; v++)
                {
                    if ((piece.Uvs[v] - capUv).sqrMagnitude < 1e-6f)
                    {
                        var n = piece.Normals[v];
                        unique.Add(
                            new Vector3Int(
                                Mathf.RoundToInt(n.x * 20f),
                                Mathf.RoundToInt(n.y * 20f),
                                Mathf.RoundToInt(n.z * 20f)
                            )
                        );
                    }
                }
            }

            return unique.Count;
        }

        private static List<FractureTriangle> BuildCubeTriangles(Vector3 size, out Bounds bounds)
        {
            var tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var mesh = tempCube.GetComponent<MeshFilter>().sharedMesh;
                var vertices = mesh.vertices;
                var normals = mesh.normals;
                var uvs = mesh.uv;
                var indices = mesh.triangles;

                var list = new List<FractureTriangle>(indices.Length / 3);
                var halfHeight = size.y * 0.5f;
                for (var i = 0; i < indices.Length; i += 3)
                {
                    var i0 = indices[i];
                    var i1 = indices[i + 1];
                    var i2 = indices[i + 2];

                    var p0 = Vector3.Scale(vertices[i0], size) + new Vector3(0f, halfHeight, 0f);
                    var p1 = Vector3.Scale(vertices[i1], size) + new Vector3(0f, halfHeight, 0f);
                    var p2 = Vector3.Scale(vertices[i2], size) + new Vector3(0f, halfHeight, 0f);

                    list.Add(
                        new FractureTriangle(
                            new FractureVertex(p0, normals[i0], uvs[i0]),
                            new FractureVertex(p1, normals[i1], uvs[i1]),
                            new FractureVertex(p2, normals[i2], uvs[i2])
                        )
                    );
                }

                bounds = new Bounds(new Vector3(0f, halfHeight, 0f), size);
                return list;
            }
            finally
            {
                Object.DestroyImmediate(tempCube);
            }
        }
    }
}
