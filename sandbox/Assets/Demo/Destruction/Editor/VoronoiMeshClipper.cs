using System;
using System.Collections.Generic;
using UnityEngine;
using UnityKits.Destruction.Editor;

namespace UnityKits.Destruction.Sandbox.Editor
{
    public readonly struct VoronoiVertex
    {
        public readonly Vector3 Position;
        public readonly Vector3 Normal;
        public readonly Vector2 Uv;

        public VoronoiVertex(Vector3 position, Vector3 normal, Vector2 uv)
        {
            Position = position;
            Normal = normal;
            Uv = uv;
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
        internal FracturePieceResult Piece { get; }

        public Vector3[] Vertices => Piece.Vertices;
        public Vector3[] Normals => Piece.Normals;
        public Vector2[] Uvs => Piece.Uvs;
        public int[] Triangles => Piece.Triangles;
        public Vector3 LocalPosition => Piece.LocalPosition;
        public Vector3 HalfExtents => Piece.HalfExtents;
        public float Volume => Piece.Volume;
        public float MinY => Piece.MinY;
        public Vector3[] ColliderVertices => Piece.ColliderVertices;

        internal VoronoiCellResult(FracturePieceResult piece)
        {
            Piece = piece ?? throw new ArgumentNullException(nameof(piece));
        }
    }

    public static class VoronoiMeshClipper
    {
        public static Vector3[] GenerateSites(Bounds bounds, int cellCount, int seed)
        {
            return VoronoiFractureMethod.GenerateSites(bounds, cellCount, seed);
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

            var converted = new List<FractureTriangle>(sourceTriangles.Count);
            for (var i = 0; i < sourceTriangles.Count; i++)
            {
                var tri = sourceTriangles[i];
                converted.Add(
                    new FractureTriangle(
                        new FractureVertex(tri.A.Position, tri.A.Normal, tri.A.Uv),
                        new FractureVertex(tri.B.Position, tri.B.Normal, tri.B.Uv),
                        new FractureVertex(tri.C.Position, tri.C.Normal, tri.C.Uv)
                    )
                );
            }

            var method = new VoronoiFractureMethod(new VoronoiFractureSettings(cellCount, seed));
            var pieces = method.Fracture(new FractureInput(converted, sourceBounds, interiorCapUv));
            for (var i = 0; i < pieces.Count; i++)
            {
                results.Add(new VoronoiCellResult(pieces[i]));
            }

            return results;
        }

        public static Mesh BuildUnityMesh(VoronoiCellResult cell, string meshName)
        {
            if (cell == null)
            {
                throw new ArgumentNullException(nameof(cell));
            }

            return MeshPlaneClipper.BuildUnityMesh(cell.Piece, meshName);
        }

        public static float[] ComputeNormalizedMasses(IReadOnlyList<VoronoiCellResult> cells, float totalMass)
        {
            if (cells == null)
            {
                throw new ArgumentNullException(nameof(cells));
            }

            var volumes = new float[cells.Count];
            for (var i = 0; i < cells.Count; i++)
            {
                volumes[i] = cells[i].Volume;
            }

            return MeshPlaneClipper.ComputeNormalizedMasses(volumes, totalMass);
        }
    }
}
