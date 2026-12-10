using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public static class FractureConstants
    {
        public const int MinPieceCount = FracturedMeshAsset.MinPieceCount;
        public const int MaxPieceCount = FracturedMeshAsset.MaxPieceCount;
        public const int DefaultPieceCount = FracturedMeshAsset.DefaultPieceCount;
        public const int DefaultSeed = FracturedMeshAsset.DefaultRandomSeed;
        public const float MinAngleJitter = 0f;
        public const float MaxAngleJitter = FracturedMeshAsset.MaxPlaneAngleJitter;
        public const float DefaultPlaneAngleJitter = FracturedMeshAsset.DefaultPlaneAngleJitter;
        public const int MinRadialSpokes = FracturedMeshAsset.MinRadialSpokeCount;
        public const int MaxRadialSpokes = FracturedMeshAsset.MaxRadialSpokeCount;
        public const int DefaultRadialSpokes = FracturedMeshAsset.DefaultRadialSpokeCount;
        public const int MinRadialRings = FracturedMeshAsset.MinRadialRingCount;
        public const int MaxRadialRings = FracturedMeshAsset.MaxRadialRingCount;
        public const int DefaultRadialRings = FracturedMeshAsset.DefaultRadialRingCount;
        public const int MinRadialDepthSlices = FracturedMeshAsset.MinRadialDepthSlices;
        public const int MaxRadialDepthSlices = FracturedMeshAsset.MaxRadialDepthSlices;
        public const int DefaultRadialDepthSlices = FracturedMeshAsset.DefaultRadialDepthSlices;
        public const float MaxRadialAngleJitter = FracturedMeshAsset.MaxRadialAngleJitter;
        public const float DefaultRadialAngleJitter = FracturedMeshAsset.DefaultRadialAngleJitter;
        public const int MinGridDivision = FracturedMeshAsset.MinGridDivision;
        public const int MaxGridDivision = FracturedMeshAsset.MaxGridDivision;
        public const float MinRunningBondOffset = 0f;
        public const float MaxRunningBondOffset = FracturedMeshAsset.MaxRunningBondOffset;
        public const float DefaultRunningBondOffset = FracturedMeshAsset.DefaultRunningBondOffset;
        public const float MinFiberElongation = FracturedMeshAsset.MinFiberElongation;
        public const float MaxFiberElongation = FracturedMeshAsset.MaxFiberElongation;
        public const float DefaultFiberElongation = FracturedMeshAsset.DefaultFiberElongation;
        public const int MaxNoiseCutterPieces = FracturedMeshAsset.MaxNoiseCutterPieces;
        public const float MinNoiseIrregularity = 0f;
        public const float MaxNoiseIrregularity = 1f;
        public const float DefaultNoiseIrregularity = FracturedMeshAsset.DefaultNoiseIrregularity;
        public const int MinNoiseSubdivisions = FracturedMeshAsset.MinNoiseSurfaceSubdivisions;
        public const int MaxNoiseSubdivisions = FracturedMeshAsset.MaxNoiseSurfaceSubdivisions;
        public const int DefaultNoiseSubdivisions = FracturedMeshAsset.DefaultNoiseSurfaceSubdivisions;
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
