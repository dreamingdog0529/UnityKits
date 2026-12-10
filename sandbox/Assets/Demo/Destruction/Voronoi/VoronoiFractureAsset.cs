using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Sandbox
{
    public enum DemoFractureMethod
    {
        Voronoi = 0,
        PlaneSlicing = 1,
        Radial = 2,
        BrickGrid = 3,
        Splinter = 4,
        NoiseCutter = 5,
    }

    [Serializable]
    public struct VoronoiChunkData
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

    [CreateAssetMenu(fileName = "VoronoiFractureAsset", menuName = "UnityKits.Destruction/Voronoi Fracture Asset")]
    public sealed class VoronoiFractureAsset : ScriptableObject
    {
        public const int MinCellCount = 2;
        public const int MaxCellCount = 128;
        public const int DefaultCellCount = 24;
        public const int DefaultRandomSeed = 42;
        public const float DefaultUniformScale = 3f;
        public const float DefaultTotalMass = 40f;
        public const float DefaultChunkStrainThreshold = 15f;
        public const float DefaultAnchorHeightThreshold = 0.25f;
        public const float DefaultPlaneAngleJitter = 0.15f;
        public const int DefaultRadialSpokeCount = 8;
        public const int DefaultRadialRingCount = 3;
        public const int DefaultRadialDepthSlices = 1;
        public const float DefaultRadialAngleJitter = 0.12f;
        public const float DefaultRunningBondOffset = 0.5f;
        public const float DefaultFiberElongation = 5f;
        public const float DefaultNoiseIrregularity = 0.45f;
        public const int DefaultNoiseSurfaceSubdivisions = 3;

        // Kenney CityKitCommercial colormap.png のコンクリートグレー領域の UV 座標
        public static readonly Vector2 DefaultInteriorCapUv = new Vector2(0.4385f, 0.0166f);
        public static readonly Vector3 DefaultRadialCenterNormalized = new Vector3(0.5f, 0.55f, 0.5f);
        public static readonly Vector3Int DefaultBrickGridDivisions = new Vector3Int(4, 4, 2);

        [SerializeField]
        private GameObject _sourceModel;

        [SerializeField]
        private Material _exteriorMaterial;

        [SerializeField]
        private DemoFractureMethod _fractureMethod = DemoFractureMethod.Voronoi;

        [SerializeField]
        [Range(MinCellCount, MaxCellCount)]
        private int _cellCount = DefaultCellCount;

        [SerializeField]
        private int _randomSeed = DefaultRandomSeed;

        [SerializeField]
        [Range(0f, 0.45f)]
        private float _planeAngleJitter = DefaultPlaneAngleJitter;

        [SerializeField]
        private Vector3 _radialCenterNormalized = DefaultRadialCenterNormalized;

        [SerializeField]
        [Range(3, 24)]
        private int _radialSpokeCount = DefaultRadialSpokeCount;

        [SerializeField]
        [Range(1, 6)]
        private int _radialRingCount = DefaultRadialRingCount;

        [SerializeField]
        [Range(1, 4)]
        private int _radialDepthSlices = DefaultRadialDepthSlices;

        [SerializeField]
        [Range(0f, 0.35f)]
        private float _radialAngleJitter = DefaultRadialAngleJitter;

        [SerializeField]
        private Vector3Int _brickGridDivisions = DefaultBrickGridDivisions;

        [SerializeField]
        [Range(0f, 0.5f)]
        private float _runningBondOffset = DefaultRunningBondOffset;

        [SerializeField]
        private Vector3 _fiberDirection = Vector3.up;

        [SerializeField]
        [Range(1.5f, 12f)]
        private float _fiberElongation = DefaultFiberElongation;

        [SerializeField]
        [Range(0f, 1f)]
        private float _noiseIrregularity = DefaultNoiseIrregularity;

        [SerializeField]
        [Range(2, 6)]
        private int _noiseSurfaceSubdivisions = DefaultNoiseSurfaceSubdivisions;

        [SerializeField]
        [Min(0.1f)]
        private float _uniformScale = DefaultUniformScale;

        [SerializeField]
        [Min(0.1f)]
        private float _totalMass = DefaultTotalMass;

        [SerializeField]
        [Min(0.1f)]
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
        private VoronoiChunkData[] _chunks = Array.Empty<VoronoiChunkData>();

        public GameObject SourceModel => _sourceModel;
        public Material ExteriorMaterial => _exteriorMaterial;
        public DemoFractureMethod FractureMethod => _fractureMethod;
        public int CellCount => Mathf.Clamp(_cellCount, MinCellCount, MaxCellCount);
        public int RandomSeed => _randomSeed;
        public float PlaneAngleJitter => Mathf.Clamp(_planeAngleJitter, 0f, 0.45f);
        public Vector3 RadialCenterNormalized => _radialCenterNormalized;
        public int RadialSpokeCount => Mathf.Clamp(_radialSpokeCount, 3, 24);
        public int RadialRingCount => Mathf.Clamp(_radialRingCount, 1, 6);
        public int RadialDepthSlices => Mathf.Clamp(_radialDepthSlices, 1, 4);
        public float RadialAngleJitter => Mathf.Clamp(_radialAngleJitter, 0f, 0.35f);
        public Vector3Int BrickGridDivisions => _brickGridDivisions;
        public float RunningBondOffset => Mathf.Clamp(_runningBondOffset, 0f, 0.5f);
        public Vector3 FiberDirection => _fiberDirection;
        public float FiberElongation => Mathf.Clamp(_fiberElongation, 1.5f, 12f);
        public float NoiseIrregularity => Mathf.Clamp(_noiseIrregularity, 0f, 1f);
        public int NoiseSurfaceSubdivisions => Mathf.Clamp(_noiseSurfaceSubdivisions, 2, 6);
        public float UniformScale => Mathf.Max(0.1f, _uniformScale);
        public float TotalMass => Mathf.Max(0.1f, _totalMass);
        public float DefaultStrainThreshold => Mathf.Max(0.1f, _defaultStrainThreshold);
        public float AnchorHeightThreshold => Mathf.Max(0f, _anchorHeightThreshold);
        public Vector2 InteriorCapUv => _interiorCapUv;
        public Vector3 SourceBoundsSize => _sourceBoundsSize;
        public Vector3 SourceBoundsCenter => _sourceBoundsCenter;
        public Vector3 SourceNormalizationOffset => _sourceNormalizationOffset;
        public IReadOnlyList<VoronoiChunkData> Chunks => _chunks ?? Array.Empty<VoronoiChunkData>();

        internal void ConfigureSource(
            GameObject sourceModel,
            Material exteriorMaterial,
            int cellCount,
            int randomSeed,
            float uniformScale,
            float totalMass,
            float defaultStrainThreshold,
            float anchorHeightThreshold,
            Vector2 interiorCapUv
        )
        {
            _sourceModel = sourceModel;
            _exteriorMaterial = exteriorMaterial;
            _cellCount = Mathf.Clamp(cellCount, MinCellCount, MaxCellCount);
            _randomSeed = randomSeed;
            _uniformScale = Mathf.Max(0.1f, uniformScale);
            _totalMass = Mathf.Max(0.1f, totalMass);
            _defaultStrainThreshold = Mathf.Max(0.1f, defaultStrainThreshold);
            _anchorHeightThreshold = Mathf.Max(0f, anchorHeightThreshold);
            _interiorCapUv = interiorCapUv;
        }

        internal void ConfigureFractureMethod(DemoFractureMethod method)
        {
            _fractureMethod = method;
            switch (method)
            {
                case DemoFractureMethod.PlaneSlicing:
                    _cellCount = 16;
                    _planeAngleJitter = DefaultPlaneAngleJitter;
                    break;
                case DemoFractureMethod.Radial:
                    _radialCenterNormalized = DefaultRadialCenterNormalized;
                    _radialSpokeCount = DefaultRadialSpokeCount;
                    _radialRingCount = DefaultRadialRingCount;
                    _radialDepthSlices = DefaultRadialDepthSlices;
                    _radialAngleJitter = DefaultRadialAngleJitter;
                    break;
                case DemoFractureMethod.BrickGrid:
                    _brickGridDivisions = DefaultBrickGridDivisions;
                    _runningBondOffset = DefaultRunningBondOffset;
                    break;
                case DemoFractureMethod.Splinter:
                    _cellCount = 20;
                    _fiberDirection = Vector3.up;
                    _fiberElongation = DefaultFiberElongation;
                    break;
                case DemoFractureMethod.NoiseCutter:
                    _cellCount = 12;
                    _noiseIrregularity = DefaultNoiseIrregularity;
                    _noiseSurfaceSubdivisions = DefaultNoiseSurfaceSubdivisions;
                    break;
                case DemoFractureMethod.Voronoi:
                default:
                    _cellCount = DefaultCellCount;
                    break;
            }
        }

        internal void SetExteriorMaterial(Material exteriorMaterial)
        {
            _exteriorMaterial = exteriorMaterial;
        }

        internal void SetBakedData(
            Vector3 sourceBoundsCenter,
            Vector3 sourceBoundsSize,
            Vector3 sourceNormalizationOffset,
            VoronoiChunkData[] chunks
        )
        {
            _sourceBoundsCenter = sourceBoundsCenter;
            _sourceBoundsSize = sourceBoundsSize;
            _sourceNormalizationOffset = sourceNormalizationOffset;
            _chunks = chunks ?? Array.Empty<VoronoiChunkData>();
        }
    }
}
