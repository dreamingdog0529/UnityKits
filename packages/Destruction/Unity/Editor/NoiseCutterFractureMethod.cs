using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public readonly struct NoiseCutterFractureSettings
    {
        public readonly int TargetPieceCount;
        public readonly float Irregularity;
        public readonly int SurfaceSubdivisions;
        public readonly int Seed;

        public NoiseCutterFractureSettings(
            int targetPieceCount = FractureConstants.DefaultPieceCount,
            float irregularity = FractureConstants.DefaultNoiseIrregularity,
            int surfaceSubdivisions = FractureConstants.DefaultNoiseSubdivisions,
            int seed = FractureConstants.DefaultSeed
        )
        {
            TargetPieceCount = Mathf.Clamp(
                targetPieceCount,
                FractureConstants.MinPieceCount,
                FractureConstants.MaxNoiseCutterPieces
            );
            Irregularity = Mathf.Clamp(
                float.IsFinite(irregularity) ? irregularity : FractureConstants.DefaultNoiseIrregularity,
                FractureConstants.MinNoiseIrregularity,
                FractureConstants.MaxNoiseIrregularity
            );
            SurfaceSubdivisions = Mathf.Clamp(
                surfaceSubdivisions,
                FractureConstants.MinNoiseSubdivisions,
                FractureConstants.MaxNoiseSubdivisions
            );
            Seed = seed;
        }

        public static NoiseCutterFractureSettings Default => new NoiseCutterFractureSettings();
    }

    public sealed class NoiseCutterFractureMethod : IMeshFractureMethod
    {
        private const float GridPaddingRatio = 0.04f;
        private const float MaxDisplacementThicknessRatio = 0.22f;
        private const float ConvexIrregularityThreshold = 1e-4f;
        private const float MinValidSignedVolumeRatio = 0.05f;
        private const float MaxValidSignedVolumeRatio = 1.05f;
        private const int MaxAttemptsPerNode = 4;

        private sealed class CutterNode
        {
            public List<FractureTriangle> Triangles;
            public Bounds Bounds;
            public float Score;
            public bool HasOpenCut;
            public bool Unsplittable;
        }

        private readonly NoiseCutterFractureSettings _settings;

        public NoiseCutterFractureMethod(NoiseCutterFractureSettings settings)
        {
            _settings = settings;
        }

        public FractureMethodKind Kind => FractureMethodKind.NoiseCutter;

        public IReadOnlyList<FracturePieceResult> Fracture(in FractureInput input)
        {
            var results = new List<FracturePieceResult>();
            if (input.Triangles == null || input.Triangles.Count == 0)
            {
                return results;
            }

            var rootTriangles = new List<FractureTriangle>(input.Triangles.Count);
            for (var i = 0; i < input.Triangles.Count; i++)
            {
                rootTriangles.Add(input.Triangles[i]);
            }

            var nodes = new List<CutterNode>(_settings.TargetPieceCount)
            {
                CreateNode(rootTriangles, hasOpenCut: false),
            };
            var cutIndex = 0;

            while (nodes.Count < _settings.TargetPieceCount)
            {
                var targetIdx = SelectLargestSplittableNode(nodes);
                if (targetIdx < 0)
                {
                    break;
                }

                var node = nodes[targetIdx];
                var splitSucceeded = false;

                for (var attempt = 0; attempt < MaxAttemptsPerNode; attempt++)
                {
                    var cutSeed = unchecked(_settings.Seed * 73856093 ^ (cutIndex++ * 19349663) ^ (attempt * 83492791));
                    SplitByNoiseCutterSurface(
                        node.Triangles,
                        node.Bounds,
                        attempt,
                        cutSeed,
                        input.InteriorCapUv,
                        out var negative,
                        out var positive,
                        out var negOpen,
                        out var posOpen
                    );

                    if (negative.Count > 0 && positive.Count > 0)
                    {
                        nodes[targetIdx] = CreateNode(negative, node.HasOpenCut || negOpen);
                        nodes.Add(CreateNode(positive, node.HasOpenCut || posOpen));
                        splitSucceeded = true;
                        break;
                    }
                }

                if (!splitSucceeded)
                {
                    node.Unsplittable = true;
                }
            }

            var isConvex = _settings.Irregularity <= ConvexIrregularityThreshold;
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                var signedVol = MeshPlaneClipper.ComputeSignedVolume(node.Triangles);
                var boundsSize = node.Bounds.size;
                var boundsVol =
                    Mathf.Max(DestructionConstants.MinColliderExtent, boundsSize.x)
                    * Mathf.Max(DestructionConstants.MinColliderExtent, boundsSize.y)
                    * Mathf.Max(DestructionConstants.MinColliderExtent, boundsSize.z);
                var treatAsOpen =
                    node.HasOpenCut
                    && (
                        signedVol < boundsVol * MinValidSignedVolumeRatio
                        || signedVol > boundsVol * MaxValidSignedVolumeRatio
                    );
                var piece = MeshPlaneClipper.BuildPieceResult(node.Triangles, treatAsOpen, isConvex);
                if (piece != null)
                {
                    results.Add(piece);
                }
            }

            return results;
        }

        private void SplitByNoiseCutterSurface(
            List<FractureTriangle> sourceTriangles,
            Bounds bounds,
            int attempt,
            int cutSeed,
            Vector2 interiorCapUv,
            out List<FractureTriangle> negativeOutput,
            out List<FractureTriangle> positiveOutput,
            out bool negativeOpenCut,
            out bool positiveOpenCut
        )
        {
            negativeOutput = new List<FractureTriangle>(sourceTriangles.Count);
            positiveOutput = new List<FractureTriangle>(sourceTriangles.Count);
            negativeOpenCut = false;
            positiveOpenCut = false;

            var baseNormal = SelectCutNormal(bounds, attempt);
            var center = bounds.center;

            if (_settings.Irregularity <= ConvexIrregularityThreshold)
            {
                MeshPlaneClipper.SplitByPlane(
                    sourceTriangles,
                    center,
                    baseNormal,
                    interiorCapUv,
                    negativeOutput,
                    positiveOutput,
                    out negativeOpenCut,
                    out positiveOpenCut
                );
                return;
            }

            MeshPlaneClipper.ComputePlaneBasis(baseNormal, out var axisU, out var axisV);
            ComputeProjectedExtents(
                bounds,
                center,
                axisU,
                axisV,
                baseNormal,
                out var minU,
                out var maxU,
                out var minV,
                out var maxV,
                out var thickness
            );

            var padU = Mathf.Max(DestructionConstants.MinColliderExtent, (maxU - minU) * GridPaddingRatio);
            var padV = Mathf.Max(DestructionConstants.MinColliderExtent, (maxV - minV) * GridPaddingRatio);
            minU -= padU;
            maxU += padU;
            minV -= padV;
            maxV += padV;

            var subdiv = _settings.SurfaceSubdivisions;
            var gridPoints = new Vector3[subdiv + 1, subdiv + 1];
            var maxAmp = thickness * MaxDisplacementThicknessRatio * _settings.Irregularity;

            for (var iu = 0; iu <= subdiv; iu++)
            {
                var u = Mathf.Lerp(minU, maxU, (float)iu / subdiv);
                for (var iv = 0; iv <= subdiv; iv++)
                {
                    var v = Mathf.Lerp(minV, maxV, (float)iv / subdiv);
                    var h = SampleDeterministicNoise(iu, iv, cutSeed) * maxAmp;
                    gridPoints[iu, iv] = center + axisU * u + axisV * v + baseNormal * h;
                }
            }

            var initialWorking = new List<WorkingTriangle>(sourceTriangles.Count);
            for (var i = 0; i < sourceTriangles.Count; i++)
            {
                initialWorking.Add(new WorkingTriangle(sourceTriangles[i], isTemporaryWall: false));
            }

            var prismBufA = new List<WorkingTriangle>(sourceTriangles.Count);
            var prismBufB = new List<WorkingTriangle>(sourceTriangles.Count);
            var negBuf = new List<WorkingTriangle>(sourceTriangles.Count);
            var posBuf = new List<WorkingTriangle>(sourceTriangles.Count);

            for (var iu = 0; iu < subdiv; iu++)
            {
                for (var iv = 0; iv < subdiv; iv++)
                {
                    var p00 = gridPoints[iu, iv];
                    var p10 = gridPoints[iu + 1, iv];
                    var p11 = gridPoints[iu + 1, iv + 1];
                    var p01 = gridPoints[iu, iv + 1];

                    ProcessPrismTriangle(
                        initialWorking,
                        p00,
                        p10,
                        p11,
                        center,
                        axisU,
                        axisV,
                        baseNormal,
                        interiorCapUv,
                        prismBufA,
                        prismBufB,
                        negBuf,
                        posBuf,
                        negativeOutput,
                        positiveOutput,
                        ref negativeOpenCut,
                        ref positiveOpenCut
                    );

                    ProcessPrismTriangle(
                        initialWorking,
                        p00,
                        p11,
                        p01,
                        center,
                        axisU,
                        axisV,
                        baseNormal,
                        interiorCapUv,
                        prismBufA,
                        prismBufB,
                        negBuf,
                        posBuf,
                        negativeOutput,
                        positiveOutput,
                        ref negativeOpenCut,
                        ref positiveOpenCut
                    );
                }
            }
        }

        private static void ProcessPrismTriangle(
            List<WorkingTriangle> initialWorking,
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 origin,
            Vector3 axisU,
            Vector3 axisV,
            Vector3 baseNormal,
            Vector2 interiorCapUv,
            List<WorkingTriangle> prismBufA,
            List<WorkingTriangle> prismBufB,
            List<WorkingTriangle> negBuf,
            List<WorkingTriangle> posBuf,
            List<FractureTriangle> negativeOutput,
            List<FractureTriangle> positiveOutput,
            ref bool negativeOpenCut,
            ref bool positiveOpenCut
        )
        {
            var q0 = Project2D(p0 - origin, axisU, axisV);
            var q1 = Project2D(p1 - origin, axisU, axisV);
            var q2 = Project2D(p2 - origin, axisU, axisV);

            // 三角柱の 3 側面平面は一時パーティション壁としてキャップ生成し、傾斜面切断後に除去する
            var cross2D = (q1.x - q0.x) * (q2.y - q0.y) - (q1.y - q0.y) * (q2.x - q0.x);
            if (Mathf.Abs(cross2D) <= 1e-8f)
            {
                return;
            }

            if (cross2D < 0f)
            {
                (p1, p2) = (p2, p1);
                (q1, q2) = (q2, q1);
            }

            var n01 = BuildOutwardSideNormal(q0, q1, axisU, axisV);
            var n12 = BuildOutwardSideNormal(q1, q2, axisU, axisV);
            var n20 = BuildOutwardSideNormal(q2, q0, axisU, axisV);

            MeshPlaneClipper.ClipWorkingByPlane(
                initialWorking,
                p0,
                n01,
                interiorCapUv,
                markCapAsTemporaryWall: true,
                prismBufA,
                out _
            );
            if (prismBufA.Count == 0)
            {
                return;
            }

            MeshPlaneClipper.ClipWorkingByPlane(
                prismBufA,
                p1,
                n12,
                interiorCapUv,
                markCapAsTemporaryWall: true,
                prismBufB,
                out _
            );
            if (prismBufB.Count == 0)
            {
                return;
            }

            MeshPlaneClipper.ClipWorkingByPlane(
                prismBufB,
                p2,
                n20,
                interiorCapUv,
                markCapAsTemporaryWall: true,
                prismBufA,
                out _
            );
            if (prismBufA.Count == 0)
            {
                return;
            }

            var triNormal = Vector3.Cross(p1 - p0, p2 - p0);
            if (triNormal.sqrMagnitude <= MeshPlaneClipper.VectorZeroThresholdSq)
            {
                return;
            }

            triNormal.Normalize();
            if (Vector3.Dot(triNormal, baseNormal) < 0f)
            {
                triNormal = -triNormal;
            }

            MeshPlaneClipper.ClipWorkingByPlane(
                prismBufA,
                p0,
                triNormal,
                interiorCapUv,
                markCapAsTemporaryWall: false,
                negBuf,
                out var negOpen
            );
            MeshPlaneClipper.ClipWorkingByPlane(
                prismBufA,
                p0,
                -triNormal,
                interiorCapUv,
                markCapAsTemporaryWall: false,
                posBuf,
                out var posOpen
            );

            if (negOpen)
            {
                negativeOpenCut = true;
            }

            if (posOpen)
            {
                positiveOpenCut = true;
            }

            for (var i = 0; i < negBuf.Count; i++)
            {
                if (!negBuf[i].IsTemporaryWall)
                {
                    negativeOutput.Add(negBuf[i].Triangle);
                }
            }

            for (var i = 0; i < posBuf.Count; i++)
            {
                if (!posBuf[i].IsTemporaryWall)
                {
                    positiveOutput.Add(posBuf[i].Triangle);
                }
            }
        }

        private static Vector2 Project2D(Vector3 rel, Vector3 axisU, Vector3 axisV)
        {
            return new Vector2(Vector3.Dot(rel, axisU), Vector3.Dot(rel, axisV));
        }

        private static Vector3 BuildOutwardSideNormal(Vector2 a, Vector2 b, Vector3 axisU, Vector3 axisV)
        {
            var edge = b - a;
            var normal2D = new Vector2(edge.y, -edge.x).normalized;
            return (axisU * normal2D.x + axisV * normal2D.y).normalized;
        }

        private static Vector3 SelectCutNormal(Bounds bounds, int attempt)
        {
            var size = bounds.size;
            int axis;
            if (attempt == 0)
            {
                if (size.y >= size.x && size.y >= size.z)
                {
                    axis = 1;
                }
                else if (size.x >= size.z)
                {
                    axis = 0;
                }
                else
                {
                    axis = 2;
                }
            }
            else
            {
                axis = attempt % 3;
            }

            return axis switch
            {
                0 => Vector3.right,
                1 => Vector3.up,
                _ => Vector3.forward,
            };
        }

        private static void ComputeProjectedExtents(
            Bounds bounds,
            Vector3 center,
            Vector3 axisU,
            Vector3 axisV,
            Vector3 axisN,
            out float minU,
            out float maxU,
            out float minV,
            out float maxV,
            out float thickness
        )
        {
            var bMin = bounds.min;
            var bMax = bounds.max;
            minU = float.MaxValue;
            maxU = float.MinValue;
            minV = float.MaxValue;
            maxV = float.MinValue;
            var minN = float.MaxValue;
            var maxN = float.MinValue;

            for (var ix = 0; ix < 2; ix++)
            {
                for (var iy = 0; iy < 2; iy++)
                {
                    for (var iz = 0; iz < 2; iz++)
                    {
                        var rel = new Vector3(
                            (ix == 0 ? bMin.x : bMax.x) - center.x,
                            (iy == 0 ? bMin.y : bMax.y) - center.y,
                            (iz == 0 ? bMin.z : bMax.z) - center.z
                        );
                        var u = Vector3.Dot(rel, axisU);
                        var v = Vector3.Dot(rel, axisV);
                        var n = Vector3.Dot(rel, axisN);
                        minU = Mathf.Min(minU, u);
                        maxU = Mathf.Max(maxU, u);
                        minV = Mathf.Min(minV, v);
                        maxV = Mathf.Max(maxV, v);
                        minN = Mathf.Min(minN, n);
                        maxN = Mathf.Max(maxN, n);
                    }
                }
            }

            thickness = Mathf.Max(DestructionConstants.MinColliderExtent, maxN - minN);
        }

        private static float SampleDeterministicNoise(int ix, int iy, int seed)
        {
            unchecked
            {
                uint h = (uint)seed ^ (uint)(ix * 374761393) ^ (uint)(iy * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0x00FFFFFFu) / 8388607.5f - 1f;
            }
        }

        private static CutterNode CreateNode(List<FractureTriangle> triangles, bool hasOpenCut)
        {
            var bounds = MeshPlaneClipper.ComputeTrianglesBounds(triangles);
            var size = bounds.size;
            var boundsVol =
                Mathf.Max(DestructionConstants.MinColliderExtent, size.x)
                * Mathf.Max(DestructionConstants.MinColliderExtent, size.y)
                * Mathf.Max(DestructionConstants.MinColliderExtent, size.z);
            var signedVol = MeshPlaneClipper.ComputeSignedVolume(triangles);
            var score = signedVol > 1e-5f ? signedVol : boundsVol;
            return new CutterNode
            {
                Triangles = triangles,
                Bounds = bounds,
                Score = score,
                HasOpenCut = hasOpenCut,
                Unsplittable = false,
            };
        }

        private static int SelectLargestSplittableNode(List<CutterNode> nodes)
        {
            var bestIdx = -1;
            var bestScore = -1f;
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].Unsplittable)
                {
                    continue;
                }

                if (nodes[i].Score > bestScore)
                {
                    bestScore = nodes[i].Score;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }
    }
}
