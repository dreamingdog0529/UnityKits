using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction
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

    [Serializable]
    public struct FracturedChunkData
    {
        public Mesh Mesh;
        public Vector3 LocalPosition;
        public Vector3 HalfExtents;
        public float Mass;
        public float StrainThreshold;
        public bool IsAnchor;
        public Vector3[] ColliderVertices;
        public bool IsNonConvex;

        public bool IsConvex => !IsNonConvex;
    }

    [CreateAssetMenu(fileName = "FracturedMeshAsset", menuName = "UnityKits/Destruction/Fractured Mesh Asset")]
    public sealed class FracturedMeshAsset : ScriptableObject
    {
        public const int MinPieceCount = 2;
        public const int MaxPieceCount = 128;
        public const int DefaultPieceCount = 24;
        public const int DefaultRandomSeed = 42;
        public const float MinUniformScale = 0.01f;
        public const float DefaultUniformScale = 1f;
        public const float MinTotalMass = 0.1f;
        public const float DefaultTotalMass = 40f;
        public const float MinStrainThreshold = 0.1f;
        public const float DefaultChunkStrainThreshold = 15f;
        public const float DefaultAnchorHeightThreshold = 0.25f;
        public const float MaxPlaneAngleJitter = 0.45f;
        public const float DefaultPlaneAngleJitter = 0.15f;
        public const int MinRadialSpokeCount = 3;
        public const int MaxRadialSpokeCount = 24;
        public const int DefaultRadialSpokeCount = 8;
        public const int MinRadialRingCount = 1;
        public const int MaxRadialRingCount = 6;
        public const int DefaultRadialRingCount = 3;
        public const int MinRadialDepthSlices = 1;
        public const int MaxRadialDepthSlices = 4;
        public const int DefaultRadialDepthSlices = 1;
        public const float MaxRadialAngleJitter = 0.35f;
        public const float DefaultRadialAngleJitter = 0.12f;
        public const int MinGridDivision = 1;
        public const int MaxGridDivision = 16;
        public const float MaxRunningBondOffset = 0.5f;
        public const float DefaultRunningBondOffset = 0.5f;
        public const float MinFiberElongation = 1.5f;
        public const float MaxFiberElongation = 12f;
        public const float DefaultFiberElongation = 5f;
        public const int MaxNoiseCutterPieces = 64;
        public const float DefaultNoiseIrregularity = 0.45f;
        public const int MinNoiseSurfaceSubdivisions = 2;
        public const int MaxNoiseSurfaceSubdivisions = 6;
        public const int DefaultNoiseSurfaceSubdivisions = 3;

        public static readonly Vector2 DefaultInteriorCapUv = Vector2.zero;
        public static readonly Vector3 DefaultRadialCenterNormalized = new Vector3(0.5f, 0.5f, 0.5f);
        public static readonly Vector3Int DefaultBrickGridDivisions = new Vector3Int(4, 4, 2);

        [SerializeField]
        private GameObject _sourceModel;

        [SerializeField]
        private Material _exteriorMaterial;

        [SerializeField]
        private FractureMethodKind _fractureMethod = FractureMethodKind.Voronoi;

        [SerializeField]
        [Range(MinPieceCount, MaxPieceCount)]
        private int _pieceCount = DefaultPieceCount;

        [SerializeField]
        private int _randomSeed = DefaultRandomSeed;

        [SerializeField]
        [Range(0f, MaxPlaneAngleJitter)]
        private float _planeAngleJitter = DefaultPlaneAngleJitter;

        [SerializeField]
        private Vector3 _radialCenterNormalized = DefaultRadialCenterNormalized;

        [SerializeField]
        [Range(MinRadialSpokeCount, MaxRadialSpokeCount)]
        private int _radialSpokeCount = DefaultRadialSpokeCount;

        [SerializeField]
        [Range(MinRadialRingCount, MaxRadialRingCount)]
        private int _radialRingCount = DefaultRadialRingCount;

        [SerializeField]
        [Range(MinRadialDepthSlices, MaxRadialDepthSlices)]
        private int _radialDepthSlices = DefaultRadialDepthSlices;

        [SerializeField]
        [Range(0f, MaxRadialAngleJitter)]
        private float _radialAngleJitter = DefaultRadialAngleJitter;

        [SerializeField]
        private Vector3Int _brickGridDivisions = DefaultBrickGridDivisions;

        [SerializeField]
        [Range(0f, MaxRunningBondOffset)]
        private float _runningBondOffset = DefaultRunningBondOffset;

        [SerializeField]
        private Vector3 _fiberDirection = Vector3.up;

        [SerializeField]
        [Range(MinFiberElongation, MaxFiberElongation)]
        private float _fiberElongation = DefaultFiberElongation;

        [SerializeField]
        [Range(0f, 1f)]
        private float _noiseIrregularity = DefaultNoiseIrregularity;

        [SerializeField]
        [Range(MinNoiseSurfaceSubdivisions, MaxNoiseSurfaceSubdivisions)]
        private int _noiseSurfaceSubdivisions = DefaultNoiseSurfaceSubdivisions;

        [SerializeField]
        [Min(MinUniformScale)]
        private float _uniformScale = DefaultUniformScale;

        [SerializeField]
        [Min(MinTotalMass)]
        private float _totalMass = DefaultTotalMass;

        [SerializeField]
        [Min(MinStrainThreshold)]
        private float _defaultStrainThreshold = DefaultChunkStrainThreshold;

        [SerializeField]
        [Min(0f)]
        private float _anchorHeightThreshold = DefaultAnchorHeightThreshold;

        [SerializeField]
        private Vector2 _interiorCapUv = DefaultInteriorCapUv;

        [SerializeField]
        private Vector3 _sourceBoundsSize;

        [SerializeField]
        private Vector3 _sourceBoundsCenter;

        [SerializeField]
        private Vector3 _sourceNormalizationOffset;

        [SerializeField]
        private FracturedChunkData[] _chunks = Array.Empty<FracturedChunkData>();

        public GameObject SourceModel => _sourceModel;
        public Material ExteriorMaterial => _exteriorMaterial;
        public FractureMethodKind FractureMethod => _fractureMethod;
        public int PieceCount => Mathf.Clamp(_pieceCount, MinPieceCount, MaxPieceCount);
        public int RandomSeed => _randomSeed;
        public float PlaneAngleJitter =>
            SanitizeClamped(_planeAngleJitter, 0f, MaxPlaneAngleJitter, DefaultPlaneAngleJitter);
        public Vector3 RadialCenterNormalized =>
            SanitizeFiniteVector3(_radialCenterNormalized, DefaultRadialCenterNormalized);
        public int RadialSpokeCount => Mathf.Clamp(_radialSpokeCount, MinRadialSpokeCount, MaxRadialSpokeCount);
        public int RadialRingCount => Mathf.Clamp(_radialRingCount, MinRadialRingCount, MaxRadialRingCount);
        public int RadialDepthSlices => Mathf.Clamp(_radialDepthSlices, MinRadialDepthSlices, MaxRadialDepthSlices);
        public float RadialAngleJitter =>
            SanitizeClamped(_radialAngleJitter, 0f, MaxRadialAngleJitter, DefaultRadialAngleJitter);
        public Vector3Int BrickGridDivisions =>
            new Vector3Int(
                Mathf.Clamp(_brickGridDivisions.x, MinGridDivision, MaxGridDivision),
                Mathf.Clamp(_brickGridDivisions.y, MinGridDivision, MaxGridDivision),
                Mathf.Clamp(_brickGridDivisions.z, MinGridDivision, MaxGridDivision)
            );
        public float RunningBondOffset =>
            SanitizeClamped(_runningBondOffset, 0f, MaxRunningBondOffset, DefaultRunningBondOffset);
        public Vector3 FiberDirection => SanitizeFiniteVector3(_fiberDirection, Vector3.up);
        public float FiberElongation =>
            SanitizeClamped(_fiberElongation, MinFiberElongation, MaxFiberElongation, DefaultFiberElongation);
        public float NoiseIrregularity => SanitizeClamped(_noiseIrregularity, 0f, 1f, DefaultNoiseIrregularity);
        public int NoiseSurfaceSubdivisions =>
            Mathf.Clamp(_noiseSurfaceSubdivisions, MinNoiseSurfaceSubdivisions, MaxNoiseSurfaceSubdivisions);
        public float UniformScale => SanitizeMin(_uniformScale, MinUniformScale, DefaultUniformScale);
        public float TotalMass => SanitizeMin(_totalMass, MinTotalMass, DefaultTotalMass);
        public float DefaultStrainThreshold =>
            SanitizeMin(_defaultStrainThreshold, MinStrainThreshold, DefaultChunkStrainThreshold);
        public float AnchorHeightThreshold => SanitizeMin(_anchorHeightThreshold, 0f, DefaultAnchorHeightThreshold);
        public Vector2 InteriorCapUv => SanitizeFiniteVector2(_interiorCapUv, DefaultInteriorCapUv);
        public Vector3 SourceBoundsSize => _sourceBoundsSize;
        public Vector3 SourceBoundsCenter => _sourceBoundsCenter;
        public Vector3 SourceNormalizationOffset => _sourceNormalizationOffset;
        public IReadOnlyList<FracturedChunkData> Chunks => _chunks ?? Array.Empty<FracturedChunkData>();
        public bool HasBakedData => _chunks != null && _chunks.Length > 0;

        internal void ConfigureParameters(
            GameObject sourceModel,
            Material exteriorMaterial,
            FractureMethodKind fractureMethod,
            int pieceCount,
            int randomSeed,
            float planeAngleJitter,
            Vector3 radialCenterNormalized,
            int radialSpokeCount,
            int radialRingCount,
            int radialDepthSlices,
            float radialAngleJitter,
            Vector3Int brickGridDivisions,
            float runningBondOffset,
            Vector3 fiberDirection,
            float fiberElongation,
            float noiseIrregularity,
            int noiseSurfaceSubdivisions,
            float uniformScale,
            float totalMass,
            float defaultStrainThreshold,
            float anchorHeightThreshold,
            Vector2 interiorCapUv
        )
        {
            _sourceModel = sourceModel;
            _exteriorMaterial = exteriorMaterial;
            _fractureMethod = fractureMethod;
            _pieceCount = Mathf.Clamp(pieceCount, MinPieceCount, MaxPieceCount);
            _randomSeed = randomSeed;
            _planeAngleJitter = SanitizeClamped(planeAngleJitter, 0f, MaxPlaneAngleJitter, DefaultPlaneAngleJitter);
            _radialCenterNormalized = SanitizeFiniteVector3(radialCenterNormalized, DefaultRadialCenterNormalized);
            _radialSpokeCount = Mathf.Clamp(radialSpokeCount, MinRadialSpokeCount, MaxRadialSpokeCount);
            _radialRingCount = Mathf.Clamp(radialRingCount, MinRadialRingCount, MaxRadialRingCount);
            _radialDepthSlices = Mathf.Clamp(radialDepthSlices, MinRadialDepthSlices, MaxRadialDepthSlices);
            _radialAngleJitter = SanitizeClamped(radialAngleJitter, 0f, MaxRadialAngleJitter, DefaultRadialAngleJitter);
            _brickGridDivisions = new Vector3Int(
                Mathf.Clamp(brickGridDivisions.x, MinGridDivision, MaxGridDivision),
                Mathf.Clamp(brickGridDivisions.y, MinGridDivision, MaxGridDivision),
                Mathf.Clamp(brickGridDivisions.z, MinGridDivision, MaxGridDivision)
            );
            _runningBondOffset = SanitizeClamped(runningBondOffset, 0f, MaxRunningBondOffset, DefaultRunningBondOffset);
            _fiberDirection = SanitizeFiniteVector3(fiberDirection, Vector3.up);
            _fiberElongation = SanitizeClamped(
                fiberElongation,
                MinFiberElongation,
                MaxFiberElongation,
                DefaultFiberElongation
            );
            _noiseIrregularity = SanitizeClamped(noiseIrregularity, 0f, 1f, DefaultNoiseIrregularity);
            _noiseSurfaceSubdivisions = Mathf.Clamp(
                noiseSurfaceSubdivisions,
                MinNoiseSurfaceSubdivisions,
                MaxNoiseSurfaceSubdivisions
            );
            _uniformScale = SanitizeMin(uniformScale, MinUniformScale, DefaultUniformScale);
            _totalMass = SanitizeMin(totalMass, MinTotalMass, DefaultTotalMass);
            _defaultStrainThreshold = SanitizeMin(
                defaultStrainThreshold,
                MinStrainThreshold,
                DefaultChunkStrainThreshold
            );
            _anchorHeightThreshold = SanitizeMin(anchorHeightThreshold, 0f, DefaultAnchorHeightThreshold);
            _interiorCapUv = SanitizeFiniteVector2(interiorCapUv, DefaultInteriorCapUv);
        }

        internal void SetBakedData(
            Vector3 sourceBoundsCenter,
            Vector3 sourceBoundsSize,
            Vector3 sourceNormalizationOffset,
            FracturedChunkData[] chunks
        )
        {
            _sourceBoundsCenter = sourceBoundsCenter;
            _sourceBoundsSize = sourceBoundsSize;
            _sourceNormalizationOffset = sourceNormalizationOffset;
            _chunks = chunks ?? Array.Empty<FracturedChunkData>();
        }

        private static float SanitizeClamped(float value, float min, float max, float fallback)
        {
            return float.IsFinite(value) ? Mathf.Clamp(value, min, max) : fallback;
        }

        private static float SanitizeMin(float value, float min, float fallback)
        {
            return float.IsFinite(value) ? Mathf.Max(min, value) : fallback;
        }

        private static Vector2 SanitizeFiniteVector2(Vector2 value, Vector2 fallback)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) ? value : fallback;
        }

        private static Vector3 SanitizeFiniteVector3(Vector3 value, Vector3 fallback)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z) ? value : fallback;
        }
    }
}
