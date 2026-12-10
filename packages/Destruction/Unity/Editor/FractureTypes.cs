using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public enum FractureMethodKind
    {
        Voronoi = 0,
        PlaneSlicing = 1,
        Radial = 2,
        BrickGrid = 3,
        Splinter = 4,
        NoiseCutter = 5,
    }

    public static class FractureConstants
    {
        public const int MinPieceCount = 2;
        public const int MaxPieceCount = 128;
        public const int DefaultPieceCount = 24;
        public const int DefaultSeed = 42;
        public const float MinAngleJitter = 0f;
        public const float MaxAngleJitter = 0.45f;
        public const float DefaultPlaneAngleJitter = 0.15f;
        public const int MinRadialSpokes = 3;
        public const int MaxRadialSpokes = 24;
        public const int DefaultRadialSpokes = 8;
        public const int MinRadialRings = 1;
        public const int MaxRadialRings = 6;
        public const int DefaultRadialRings = 3;
        public const int MinRadialDepthSlices = 1;
        public const int MaxRadialDepthSlices = 4;
        public const int DefaultRadialDepthSlices = 1;
        public const float DefaultRadialAngleJitter = 0.12f;
        public const int MinGridDivision = 1;
        public const int MaxGridDivision = 16;
        public const float MinRunningBondOffset = 0f;
        public const float MaxRunningBondOffset = 0.5f;
        public const float DefaultRunningBondOffset = 0.5f;
        public const float MinFiberElongation = 1.5f;
        public const float MaxFiberElongation = 12f;
        public const float DefaultFiberElongation = 5f;
        public const int MaxNoiseCutterPieces = 64;
        public const float MinNoiseIrregularity = 0f;
        public const float MaxNoiseIrregularity = 1f;
        public const float DefaultNoiseIrregularity = 0.45f;
        public const int MinNoiseSubdivisions = 2;
        public const int MaxNoiseSubdivisions = 6;
        public const int DefaultNoiseSubdivisions = 3;
    }

    public readonly struct FractureVertex
    {
        private const float NormalZeroThresholdSq = 1e-12f;

        public readonly Vector3 Position;
        public readonly Vector3 Normal;
        public readonly Vector2 Uv;

        public FractureVertex(Vector3 position, Vector3 normal, Vector2 uv)
        {
            Position = position;
            Normal = normal;
            Uv = uv;
        }

        public static FractureVertex Lerp(in FractureVertex a, in FractureVertex b, float t)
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

            return new FractureVertex(Vector3.Lerp(a.Position, b.Position, t), normal, Vector2.Lerp(a.Uv, b.Uv, t));
        }
    }

    public readonly struct FractureTriangle
    {
        public readonly FractureVertex A;
        public readonly FractureVertex B;
        public readonly FractureVertex C;

        public FractureTriangle(in FractureVertex a, in FractureVertex b, in FractureVertex c)
        {
            A = a;
            B = b;
            C = c;
        }
    }

    public readonly struct FractureInput
    {
        public readonly IReadOnlyList<FractureTriangle> Triangles;
        public readonly Bounds SourceBounds;
        public readonly Vector2 InteriorCapUv;

        public FractureInput(IReadOnlyList<FractureTriangle> triangles, Bounds sourceBounds, Vector2 interiorCapUv)
        {
            Triangles = triangles;
            SourceBounds = sourceBounds;
            InteriorCapUv = interiorCapUv;
        }
    }

    public sealed class FracturePieceResult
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
        public bool IsConvex { get; internal set; } = true;

        internal FracturePieceResult() { }

        public FracturePieceResult(
            Vector3[] vertices,
            Vector3[] normals,
            Vector2[] uvs,
            int[] triangles,
            Vector3 localPosition,
            Vector3 halfExtents,
            float volume,
            float minY,
            Vector3[] colliderVertices,
            bool isConvex = true
        )
        {
            Vertices = vertices ?? Array.Empty<Vector3>();
            Normals = normals ?? Array.Empty<Vector3>();
            Uvs = uvs ?? Array.Empty<Vector2>();
            Triangles = triangles ?? Array.Empty<int>();
            LocalPosition = localPosition;
            HalfExtents = halfExtents;
            Volume = volume;
            MinY = minY;
            ColliderVertices = colliderVertices ?? Array.Empty<Vector3>();
            IsConvex = isConvex;
        }
    }

    public interface IMeshFractureMethod
    {
        FractureMethodKind Kind { get; }

        IReadOnlyList<FracturePieceResult> Fracture(in FractureInput input);
    }
}
