using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Sandbox
{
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

        // Kenney CityKitCommercial colormap.png のコンクリートグレー領域の UV 座標
        public static readonly Vector2 DefaultInteriorCapUv = new Vector2(0.4385f, 0.0166f);

        [SerializeField]
        private GameObject _sourceModel;

        [SerializeField]
        private Material _exteriorMaterial;

        [SerializeField]
        [Range(MinCellCount, MaxCellCount)]
        private int _cellCount = DefaultCellCount;

        [SerializeField]
        private int _randomSeed = DefaultRandomSeed;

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
        public int CellCount => Mathf.Clamp(_cellCount, MinCellCount, MaxCellCount);
        public int RandomSeed => _randomSeed;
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
