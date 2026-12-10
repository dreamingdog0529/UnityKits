using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public readonly struct VoronoiFractureSettings
    {
        public readonly int CellCount;
        public readonly int Seed;

        public VoronoiFractureSettings(
            int cellCount = FractureConstants.DefaultPieceCount,
            int seed = FractureConstants.DefaultSeed
        )
        {
            CellCount = Mathf.Clamp(cellCount, FractureConstants.MinPieceCount, FractureConstants.MaxPieceCount);
            Seed = seed;
        }
    }

    public sealed class VoronoiFractureMethod : IMeshFractureMethod
    {
        private const float SiteJitterMargin = 0.15f;
        private const int MaxGridSlots = 4096;

        private readonly VoronoiFractureSettings _settings;

        public VoronoiFractureMethod(VoronoiFractureSettings settings)
        {
            _settings = settings;
        }

        public FractureMethodKind Kind => FractureMethodKind.Voronoi;

        public static Vector3[] GenerateSites(Bounds bounds, int cellCount, int seed)
        {
            var clampedCount = Mathf.Clamp(cellCount, FractureConstants.MinPieceCount, FractureConstants.MaxPieceCount);
            var min = bounds.min;
            var size = bounds.size;
            if (!MeshPlaneClipper.IsFinite(min) || !MeshPlaneClipper.IsFinite(size))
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

        public IReadOnlyList<FracturePieceResult> Fracture(in FractureInput input)
        {
            var results = new List<FracturePieceResult>();
            if (input.Triangles == null || input.Triangles.Count == 0)
            {
                return results;
            }

            var sites = GenerateSites(input.SourceBounds, _settings.CellCount, _settings.Seed);
            var neighborOrder = new int[sites.Length];
            var neighborDistSq = new float[sites.Length];
            var planes = new List<ClipPlane>(sites.Length);

            for (var i = 0; i < sites.Length; i++)
            {
                var siteA = sites[i];
                for (var j = 0; j < sites.Length; j++)
                {
                    neighborOrder[j] = j;
                    neighborDistSq[j] = (sites[j] - siteA).sqrMagnitude;
                }

                Array.Sort(neighborDistSq, neighborOrder);
                planes.Clear();

                for (var n = 0; n < sites.Length; n++)
                {
                    var j = neighborOrder[n];
                    if (i == j)
                    {
                        continue;
                    }

                    var delta = sites[j] - siteA;
                    if (delta.sqrMagnitude <= MeshPlaneClipper.VectorZeroThresholdSq)
                    {
                        continue;
                    }

                    planes.Add(new ClipPlane((siteA + sites[j]) * 0.5f, delta.normalized));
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
    }
}
