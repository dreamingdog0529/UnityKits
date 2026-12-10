using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public readonly struct BrickGridFractureSettings
    {
        public readonly Vector3Int GridDivisions;
        public readonly float RunningBondOffset;

        public BrickGridFractureSettings(
            Vector3Int gridDivisions,
            float runningBondOffset = FractureConstants.DefaultRunningBondOffset
        )
        {
            var nx = Mathf.Clamp(gridDivisions.x, FractureConstants.MinGridDivision, FractureConstants.MaxGridDivision);
            var ny = Mathf.Clamp(gridDivisions.y, FractureConstants.MinGridDivision, FractureConstants.MaxGridDivision);
            var nz = Mathf.Clamp(gridDivisions.z, FractureConstants.MinGridDivision, FractureConstants.MaxGridDivision);
            if (nx * ny * nz < FractureConstants.MinPieceCount)
            {
                ny = FractureConstants.MinPieceCount;
            }

            GridDivisions = new Vector3Int(nx, ny, nz);
            RunningBondOffset = Mathf.Clamp(
                float.IsFinite(runningBondOffset) ? runningBondOffset : FractureConstants.DefaultRunningBondOffset,
                FractureConstants.MinRunningBondOffset,
                FractureConstants.MaxRunningBondOffset
            );
        }

        public static BrickGridFractureSettings Default => new BrickGridFractureSettings(new Vector3Int(4, 4, 2));
    }

    public sealed class BrickGridFractureMethod : IMeshFractureMethod
    {
        private const float StaggerEpsilon = 1e-4f;

        private readonly BrickGridFractureSettings _settings;

        public BrickGridFractureMethod(BrickGridFractureSettings settings)
        {
            _settings = settings;
        }

        public FractureMethodKind Kind => FractureMethodKind.BrickGrid;

        public IReadOnlyList<FracturePieceResult> Fracture(in FractureInput input)
        {
            var results = new List<FracturePieceResult>();
            if (input.Triangles == null || input.Triangles.Count == 0)
            {
                return results;
            }

            var bounds = input.SourceBounds;
            var min = bounds.min;
            var size = bounds.size;

            var nx = _settings.GridDivisions.x;
            var ny = _settings.GridDivisions.y;
            var nz = _settings.GridDivisions.z;

            var dx = Mathf.Max(size.x, DestructionConstants.MinColliderExtent) / nx;
            var dy = Mathf.Max(size.y, DestructionConstants.MinColliderExtent) / ny;
            var dz = Mathf.Max(size.z, DestructionConstants.MinColliderExtent) / nz;

            var planes = new List<ClipPlane>(6);
            var xCuts = new List<float>(nx + 2);

            for (var iy = 0; iy < ny; iy++)
            {
                var yMin = min.y + iy * dy;
                var yMax = min.y + (iy + 1) * dy;

                BuildRowXCuts(min.x, min.x + size.x, dx, nx, iy, _settings.RunningBondOffset, xCuts);

                for (var iz = 0; iz < nz; iz++)
                {
                    var zMin = min.z + iz * dz;
                    var zMax = min.z + (iz + 1) * dz;

                    for (var ix = 0; ix + 1 < xCuts.Count; ix++)
                    {
                        var xMin = xCuts[ix];
                        var xMax = xCuts[ix + 1];

                        planes.Clear();
                        if (ix > 0)
                        {
                            planes.Add(new ClipPlane(new Vector3(xMin, 0f, 0f), Vector3.left));
                        }

                        if (ix + 2 < xCuts.Count)
                        {
                            planes.Add(new ClipPlane(new Vector3(xMax, 0f, 0f), Vector3.right));
                        }

                        if (iy > 0)
                        {
                            planes.Add(new ClipPlane(new Vector3(0f, yMin, 0f), Vector3.down));
                        }

                        if (iy < ny - 1)
                        {
                            planes.Add(new ClipPlane(new Vector3(0f, yMax, 0f), Vector3.up));
                        }

                        if (iz > 0)
                        {
                            planes.Add(new ClipPlane(new Vector3(0f, 0f, zMin), Vector3.back));
                        }

                        if (iz < nz - 1)
                        {
                            planes.Add(new ClipPlane(new Vector3(0f, 0f, zMax), Vector3.forward));
                        }

                        var piece = MeshPlaneClipper.ClipByConvexPlanes(
                            input.Triangles,
                            bounds,
                            planes,
                            input.InteriorCapUv,
                            isConvex: true
                        );
                        if (piece != null)
                        {
                            results.Add(piece);
                        }
                    }
                }
            }

            return results;
        }

        private static void BuildRowXCuts(
            float minX,
            float maxX,
            float dx,
            int nx,
            int rowIndex,
            float runningBondOffset,
            List<float> cuts
        )
        {
            cuts.Clear();
            cuts.Add(minX);

            var useStagger = (rowIndex & 1) == 1 && runningBondOffset > StaggerEpsilon && nx > 1;
            if (useStagger)
            {
                var offset = runningBondOffset * dx;
                for (var i = 0; i < nx; i++)
                {
                    var x = minX + offset + i * dx;
                    if (x > minX + StaggerEpsilon && x < maxX - StaggerEpsilon)
                    {
                        cuts.Add(x);
                    }
                }
            }
            else
            {
                for (var i = 1; i < nx; i++)
                {
                    cuts.Add(minX + i * dx);
                }
            }

            cuts.Add(maxX);
        }
    }
}
