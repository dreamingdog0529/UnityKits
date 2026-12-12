namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal readonly struct CrowdFrameBudgetAllocation
    {
        public readonly int DestructionChunksBudget;
        public readonly int GroundTileRebuildBudget;
        public readonly int SurfaceChunkRebuildBudget;
        public readonly int AirQueryBudget;
        public readonly bool AmortizationFrozenForDestruction;

        public CrowdFrameBudgetAllocation(
            int destructionChunksBudget,
            int groundTileRebuildBudget,
            int surfaceChunkRebuildBudget,
            int airQueryBudget,
            bool amortizationFrozenForDestruction
        )
        {
            DestructionChunksBudget = destructionChunksBudget;
            GroundTileRebuildBudget = groundTileRebuildBudget;
            SurfaceChunkRebuildBudget = surfaceChunkRebuildBudget;
            AirQueryBudget = airQueryBudget;
            AmortizationFrozenForDestruction = amortizationFrozenForDestruction;
        }
    }

    // Coordinates per-frame budgets and enforces the amortization freeze rule during active destruction frames
    // so non-destruction global refreshes never stack on top of a destruction spike.
    internal sealed class CrowdFrameBudgetScheduler
    {
        private const int MinActiveDestructionGroundTiles = 1;
        private const int MinActiveDestructionSurfaceChunks = 1;
        private const int MinActiveDestructionAirQueries = 1;

        private readonly CrowdWorldSettings _settings;

        public CrowdFrameBudgetScheduler(CrowdWorldSettings settings)
        {
            _settings = settings;
        }

        public CrowdFrameBudgetAllocation ComputeFrameAllocation(int pendingDestructionChunks)
        {
            var destructionActive = pendingDestructionChunks > 0;
            if (destructionActive)
            {
                // Freeze background amortized refreshes on destruction frames to guarantee < 8.00ms spike ceiling
                return new CrowdFrameBudgetAllocation(
                    destructionChunksBudget: _settings.MaxDestructionChunksPerFrame,
                    groundTileRebuildBudget: MinActiveDestructionGroundTiles,
                    surfaceChunkRebuildBudget: MinActiveDestructionSurfaceChunks,
                    airQueryBudget: MinActiveDestructionAirQueries,
                    amortizationFrozenForDestruction: true
                );
            }

            return new CrowdFrameBudgetAllocation(
                destructionChunksBudget: 0,
                groundTileRebuildBudget: _settings.MaxGroundTileRebuildsPerFrame,
                surfaceChunkRebuildBudget: _settings.MaxSurfaceChunkRebuildsPerFrame,
                airQueryBudget: _settings.MaxAirQueriesPerFrame,
                amortizationFrozenForDestruction: false
            );
        }
    }
}
