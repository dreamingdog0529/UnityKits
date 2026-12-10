using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public readonly struct SplinterFractureSettings
    {
        public readonly Vector3 FiberDirection;
        public readonly int PieceCount;
        public readonly float FiberElongation;
        public readonly int Seed;

        public SplinterFractureSettings(
            Vector3 fiberDirection,
            int pieceCount = FractureConstants.DefaultPieceCount,
            float fiberElongation = FractureConstants.DefaultFiberElongation,
            int seed = FractureConstants.DefaultSeed
        )
        {
            var finiteDir = MeshPlaneClipper.IsFinite(fiberDirection) ? fiberDirection : Vector3.up;
            FiberDirection =
                finiteDir.sqrMagnitude > MeshPlaneClipper.VectorZeroThresholdSq ? finiteDir.normalized : Vector3.up;
            PieceCount = Mathf.Clamp(pieceCount, FractureConstants.MinPieceCount, FractureConstants.MaxPieceCount);
            FiberElongation = Mathf.Clamp(
                float.IsFinite(fiberElongation) ? fiberElongation : FractureConstants.DefaultFiberElongation,
                FractureConstants.MinFiberElongation,
                FractureConstants.MaxFiberElongation
            );
            Seed = seed;
        }

        public static SplinterFractureSettings Default => new SplinterFractureSettings(Vector3.up);
    }

    public sealed class SplinterFractureMethod : IMeshFractureMethod
    {
        private readonly SplinterFractureSettings _settings;

        public SplinterFractureMethod(SplinterFractureSettings settings)
        {
            _settings = settings;
        }

        public FractureMethodKind Kind => FractureMethodKind.Splinter;

        public IReadOnlyList<FracturePieceResult> Fracture(in FractureInput input)
        {
            var results = new List<FracturePieceResult>();
            if (input.Triangles == null || input.Triangles.Count == 0)
            {
                return results;
            }

            var fiberAxis = _settings.FiberDirection;
            MeshPlaneClipper.ComputePlaneBasis(fiberAxis, out var axisU, out var axisV);

            var invElongation = 1f / _settings.FiberElongation;
            var invElongationSq = invElongation * invElongation;

            // 繊維軸を 1 / FiberElongation 倍へ圧縮した座標系で母点を配置し、元空間へ逆変換して異方性ボロノイを構築
            var compressedBounds = ComputeCompressedLocalBounds(
                input.SourceBounds,
                axisU,
                axisV,
                fiberAxis,
                invElongation
            );
            var compressedSites = VoronoiFractureMethod.GenerateSites(
                compressedBounds,
                _settings.PieceCount,
                _settings.Seed
            );

            var worldSites = new Vector3[compressedSites.Length];
            for (var i = 0; i < compressedSites.Length; i++)
            {
                var c = compressedSites[i];
                worldSites[i] = axisU * c.x + axisV * c.y + fiberAxis * (c.z * _settings.FiberElongation);
            }

            var neighborOrder = new int[worldSites.Length];
            var neighborDistSq = new float[worldSites.Length];
            var planes = new List<ClipPlane>(worldSites.Length);

            for (var i = 0; i < worldSites.Length; i++)
            {
                var siteA = worldSites[i];
                var compA = compressedSites[i];
                for (var j = 0; j < worldSites.Length; j++)
                {
                    neighborOrder[j] = j;
                    neighborDistSq[j] = (compressedSites[j] - compA).sqrMagnitude;
                }

                Array.Sort(neighborDistSq, neighborOrder);
                planes.Clear();

                for (var n = 0; n < worldSites.Length; n++)
                {
                    var j = neighborOrder[n];
                    if (i == j)
                    {
                        continue;
                    }

                    var delta = worldSites[j] - siteA;
                    if (delta.sqrMagnitude <= MeshPlaneClipper.VectorZeroThresholdSq)
                    {
                        continue;
                    }

                    // S^T S delta により圧縮空間での垂直二等分面を元空間の厳密な平面へ写像
                    var fiberComponent = Vector3.Dot(delta, fiberAxis);
                    var transformedNormal = delta - fiberAxis * ((1f - invElongationSq) * fiberComponent);
                    if (transformedNormal.sqrMagnitude <= MeshPlaneClipper.VectorZeroThresholdSq)
                    {
                        continue;
                    }

                    planes.Add(new ClipPlane((siteA + worldSites[j]) * 0.5f, transformedNormal.normalized));
                }

                var piece = MeshPlaneClipper.ClipByConvexPlanes(
                    input.Triangles,
                    input.SourceBounds,
                    planes,
                    input.InteriorCapUv,
                    isConvex: true
                );
                if (piece != null)
                {
                    results.Add(piece);
                }
            }

            return results;
        }

        private static Bounds ComputeCompressedLocalBounds(
            Bounds sourceBounds,
            Vector3 axisU,
            Vector3 axisV,
            Vector3 fiberAxis,
            float invElongation
        )
        {
            var bMin = sourceBounds.min;
            var bMax = sourceBounds.max;

            var localMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var localMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (var ix = 0; ix < 2; ix++)
            {
                for (var iy = 0; iy < 2; iy++)
                {
                    for (var iz = 0; iz < 2; iz++)
                    {
                        var corner = new Vector3(
                            ix == 0 ? bMin.x : bMax.x,
                            iy == 0 ? bMin.y : bMax.y,
                            iz == 0 ? bMin.z : bMax.z
                        );
                        var projected = new Vector3(
                            Vector3.Dot(corner, axisU),
                            Vector3.Dot(corner, axisV),
                            Vector3.Dot(corner, fiberAxis) * invElongation
                        );
                        localMin = Vector3.Min(localMin, projected);
                        localMax = Vector3.Max(localMax, projected);
                    }
                }
            }

            var result = new Bounds();
            result.SetMinMax(localMin, localMax);
            return result;
        }
    }
}
