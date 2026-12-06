using System;
using UnityEngine;

namespace UnityKits.Pathfinding
{
    [Serializable]
    public sealed class PathfindingSettings
    {
        [SerializeField]
        private int _maxDirtyChunksPerFrame = 8;

        [SerializeField]
        private int _maxQueriesPerFrame = 32;

        [SerializeField]
        private int _maxNodeExpansions = 16384;

        [SerializeField]
        private int _maxWaypointsPerPath = 512;

        [SerializeField]
        private int _hpaChunkDistanceThreshold = 2;

        [SerializeField]
        private bool _useHpaStar = true;

        [SerializeField]
        private AvoidanceSettings _avoidance = new();

        public AvoidanceSettings Avoidance => _avoidance ??= new AvoidanceSettings();

        public int MaxDirtyChunksPerFrame
        {
            get => _maxDirtyChunksPerFrame;
            set => _maxDirtyChunksPerFrame = Mathf.Clamp(value, 1, 256);
        }

        public int MaxQueriesPerFrame
        {
            get => _maxQueriesPerFrame;
            set => _maxQueriesPerFrame = Mathf.Clamp(value, 1, 512);
        }

        public int MaxNodeExpansions
        {
            get => _maxNodeExpansions;
            set => _maxNodeExpansions = Mathf.Clamp(value, 16, 1048576);
        }

        public int MaxWaypointsPerPath
        {
            get => _maxWaypointsPerPath;
            set => _maxWaypointsPerPath = Mathf.Clamp(value, 16, 4096);
        }

        public int HpaChunkDistanceThreshold
        {
            get => _hpaChunkDistanceThreshold;
            set => _hpaChunkDistanceThreshold = Mathf.Clamp(value, 1, 64);
        }

        public bool UseHpaStar
        {
            get => _useHpaStar;
            set => _useHpaStar = value;
        }

        public void Validate()
        {
            MaxDirtyChunksPerFrame = _maxDirtyChunksPerFrame;
            MaxQueriesPerFrame = _maxQueriesPerFrame;
            MaxNodeExpansions = _maxNodeExpansions;
            MaxWaypointsPerPath = _maxWaypointsPerPath;
            HpaChunkDistanceThreshold = _hpaChunkDistanceThreshold;
            Avoidance.Validate();
        }
    }
}
