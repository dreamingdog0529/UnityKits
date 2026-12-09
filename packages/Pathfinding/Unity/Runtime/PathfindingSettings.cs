using System;

namespace UnityKits.Pathfinding
{
    [Serializable]
    public sealed class AvoidanceSettings
    {
        private float _cellSize = 2.0f;
        private float _staticObstacleTimeHorizon = 0.6f;
        private float _priorityWeightScale = 0.5f;
        private float _lodTimeSliceDistance = 30.0f;
        private float _lodSeparationDistance = 80.0f;
        private int _timeSliceIntervalFrames = 3;
        private float _velocitySmoothing = 0.25f;
        private int _initialCapacity = 256;
        private bool _enableStaticBoundaryConstraints = true;

        public float CellSize
        {
            get => _cellSize;
            set => _cellSize = SanitizeRange(value, 0.25f, 32f, 2.0f);
        }

        public float StaticObstacleTimeHorizon
        {
            get => _staticObstacleTimeHorizon;
            set => _staticObstacleTimeHorizon = SanitizeRange(value, 0.1f, 5f, 0.6f);
        }

        public float PriorityWeightScale
        {
            get => _priorityWeightScale;
            set => _priorityWeightScale = SanitizeRange(value, 0f, 1f, 0.5f);
        }

        public float LodTimeSliceDistance
        {
            get => _lodTimeSliceDistance;
            set => _lodTimeSliceDistance = SanitizeMin(value, 1f, 30.0f);
        }

        public float LodSeparationDistance
        {
            get => _lodSeparationDistance;
            set => _lodSeparationDistance = SanitizeMin(value, _lodTimeSliceDistance, 80.0f);
        }

        public int TimeSliceIntervalFrames
        {
            get => _timeSliceIntervalFrames;
            set => _timeSliceIntervalFrames = Math.Clamp(value, 1, 30);
        }

        public float VelocitySmoothing
        {
            get => _velocitySmoothing;
            set => _velocitySmoothing = SanitizeRange(value, 0f, 1f, 0.25f);
        }

        public int InitialCapacity
        {
            get => _initialCapacity;
            set => _initialCapacity = Math.Clamp(value, 16, 65536);
        }

        public bool EnableStaticBoundaryConstraints
        {
            get => _enableStaticBoundaryConstraints;
            set => _enableStaticBoundaryConstraints = value;
        }

        public AvoidanceSettings WithCellSize(float cellSize)
        {
            CellSize = cellSize;
            return this;
        }

        public AvoidanceSettings WithStaticObstacleTimeHorizon(float horizon)
        {
            StaticObstacleTimeHorizon = horizon;
            return this;
        }

        public AvoidanceSettings WithPriorityWeightScale(float scale)
        {
            PriorityWeightScale = scale;
            return this;
        }

        public AvoidanceSettings WithLodDistances(float timeSliceDistance, float separationDistance)
        {
            LodTimeSliceDistance = timeSliceDistance;
            LodSeparationDistance = separationDistance;
            return this;
        }

        public AvoidanceSettings WithTimeSliceIntervalFrames(int intervalFrames)
        {
            TimeSliceIntervalFrames = intervalFrames;
            return this;
        }

        public AvoidanceSettings WithVelocitySmoothing(float smoothing)
        {
            VelocitySmoothing = smoothing;
            return this;
        }

        public AvoidanceSettings WithInitialCapacity(int capacity)
        {
            InitialCapacity = capacity;
            return this;
        }

        public AvoidanceSettings WithStaticBoundaryConstraints(bool enabled)
        {
            EnableStaticBoundaryConstraints = enabled;
            return this;
        }

        public AvoidanceSettings Validate()
        {
            CellSize = _cellSize;
            StaticObstacleTimeHorizon = _staticObstacleTimeHorizon;
            PriorityWeightScale = _priorityWeightScale;
            LodTimeSliceDistance = _lodTimeSliceDistance;
            LodSeparationDistance = _lodSeparationDistance;
            TimeSliceIntervalFrames = _timeSliceIntervalFrames;
            VelocitySmoothing = _velocitySmoothing;
            InitialCapacity = _initialCapacity;
            return this;
        }

        public AvoidanceSettings Clone() =>
            new()
            {
                CellSize = CellSize,
                StaticObstacleTimeHorizon = StaticObstacleTimeHorizon,
                PriorityWeightScale = PriorityWeightScale,
                LodTimeSliceDistance = LodTimeSliceDistance,
                LodSeparationDistance = LodSeparationDistance,
                TimeSliceIntervalFrames = TimeSliceIntervalFrames,
                VelocitySmoothing = VelocitySmoothing,
                InitialCapacity = InitialCapacity,
                EnableStaticBoundaryConstraints = EnableStaticBoundaryConstraints,
            };

        private static float SanitizeRange(float value, float min, float max, float fallback) =>
            float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

        private static float SanitizeMin(float value, float min, float fallback) =>
            float.IsFinite(value) ? MathF.Max(min, value) : MathF.Max(min, fallback);
    }

    [Serializable]
    public sealed class PathfindingSettings
    {
        private int _maxDirtyChunksPerFrame = 8;
        private int _maxQueriesPerFrame = 32;
        private int _maxNodeExpansions = 16384;
        private int _maxWaypointsPerPath = 512;
        private int _hpaChunkDistanceThreshold = 2;
        private bool _useHpaStar = true;
        private AvoidanceSettings _avoidance = new();

        public AvoidanceSettings Avoidance => _avoidance ??= new AvoidanceSettings();

        public int MaxDirtyChunksPerFrame
        {
            get => _maxDirtyChunksPerFrame;
            set => _maxDirtyChunksPerFrame = Math.Clamp(value, 1, 256);
        }

        public int MaxQueriesPerFrame
        {
            get => _maxQueriesPerFrame;
            set => _maxQueriesPerFrame = Math.Clamp(value, 1, 512);
        }

        public int MaxNodeExpansions
        {
            get => _maxNodeExpansions;
            set => _maxNodeExpansions = Math.Clamp(value, 16, 1048576);
        }

        public int MaxWaypointsPerPath
        {
            get => _maxWaypointsPerPath;
            set => _maxWaypointsPerPath = Math.Clamp(value, 16, 4096);
        }

        public int HpaChunkDistanceThreshold
        {
            get => _hpaChunkDistanceThreshold;
            set => _hpaChunkDistanceThreshold = Math.Clamp(value, 1, 64);
        }

        public bool UseHpaStar
        {
            get => _useHpaStar;
            set => _useHpaStar = value;
        }

        public PathfindingSettings WithMaxDirtyChunksPerFrame(int value)
        {
            MaxDirtyChunksPerFrame = value;
            return this;
        }

        public PathfindingSettings WithMaxQueriesPerFrame(int value)
        {
            MaxQueriesPerFrame = value;
            return this;
        }

        public PathfindingSettings WithMaxNodeExpansions(int value)
        {
            MaxNodeExpansions = value;
            return this;
        }

        public PathfindingSettings WithMaxWaypointsPerPath(int value)
        {
            MaxWaypointsPerPath = value;
            return this;
        }

        public PathfindingSettings WithHpaStar(bool enabled, int chunkDistanceThreshold = 2)
        {
            UseHpaStar = enabled;
            HpaChunkDistanceThreshold = chunkDistanceThreshold;
            return this;
        }

        public PathfindingSettings WithAvoidance(Action<AvoidanceSettings> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            configure(Avoidance);
            return this;
        }

        public PathfindingSettings Validate()
        {
            MaxDirtyChunksPerFrame = _maxDirtyChunksPerFrame;
            MaxQueriesPerFrame = _maxQueriesPerFrame;
            MaxNodeExpansions = _maxNodeExpansions;
            MaxWaypointsPerPath = _maxWaypointsPerPath;
            HpaChunkDistanceThreshold = _hpaChunkDistanceThreshold;
            Avoidance.Validate();
            return this;
        }

        public PathfindingSettings Clone() =>
            new()
            {
                MaxDirtyChunksPerFrame = MaxDirtyChunksPerFrame,
                MaxQueriesPerFrame = MaxQueriesPerFrame,
                MaxNodeExpansions = MaxNodeExpansions,
                MaxWaypointsPerPath = MaxWaypointsPerPath,
                HpaChunkDistanceThreshold = HpaChunkDistanceThreshold,
                UseHpaStar = UseHpaStar,
                _avoidance = Avoidance.Clone(),
            };
    }
}
