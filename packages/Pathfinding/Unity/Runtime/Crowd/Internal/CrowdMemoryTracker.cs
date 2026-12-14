using System;
using System.Collections.Generic;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal enum CrowdTrackerMemoryOwner : byte
    {
        SharedCells = 0,
        SharedOther = 1,
        Ground = 2,
        Surface = 3,
        Air = 4,
    }

    internal enum CrowdTier3Band : byte
    {
        BandA = 0,
        BandB = 1,
        Stop = 2,
    }

    internal readonly struct CrowdTierCaps
    {
        public readonly long TotalBudgetBytes;
        public readonly long SharedMaxBytes;
        public readonly bool SharedMaxIsExclusive;
        public readonly long SharedOtherMaxBytes;
        public readonly int GroundMaxLruTiles;
        public readonly long GroundLruMaxBytes;
        public readonly long GroundStaticMaxBytes;
        public readonly long GroundTotalMaxBytes;
        public readonly long SurfaceStaticMaxBytes;
        public readonly long SurfaceLruMaxBytes;
        public readonly long SurfaceTotalStrictCapBytes;
        public readonly long AirMaxBytes;

        public CrowdTierCaps(
            long totalBudgetBytes,
            long sharedMaxBytes,
            bool sharedMaxIsExclusive,
            long sharedOtherMaxBytes,
            int groundMaxLruTiles,
            long groundLruMaxBytes,
            long groundStaticMaxBytes,
            long groundTotalMaxBytes,
            long surfaceStaticMaxBytes,
            long surfaceLruMaxBytes,
            long surfaceTotalStrictCapBytes,
            long airMaxBytes
        )
        {
            TotalBudgetBytes = totalBudgetBytes;
            SharedMaxBytes = sharedMaxBytes;
            SharedMaxIsExclusive = sharedMaxIsExclusive;
            SharedOtherMaxBytes = sharedOtherMaxBytes;
            GroundMaxLruTiles = groundMaxLruTiles;
            GroundLruMaxBytes = groundLruMaxBytes;
            GroundStaticMaxBytes = groundStaticMaxBytes;
            GroundTotalMaxBytes = groundTotalMaxBytes;
            SurfaceStaticMaxBytes = surfaceStaticMaxBytes;
            SurfaceLruMaxBytes = surfaceLruMaxBytes;
            SurfaceTotalStrictCapBytes = surfaceTotalStrictCapBytes;
            AirMaxBytes = airMaxBytes;
        }
    }

    internal sealed class CrowdMemoryTracker
    {
        public const long BytesPerKiB = 1024L;
        public const long BytesPerMiB = 1024L * 1024L;

        public const int Tier1Ground16Tiles = 512;
        public const int Tier2Ground16Tiles = 1024;
        public const int Tier3BandAGround16Tiles = 1024;
        public const int Tier3BandBGround16Tiles = 896;

        public const int Tier3BandAMaxNonUniformChunks = 3712;
        public const int Tier3BandBMaxNonUniformChunks = 4223;
        public const int Tier3StopMinNonUniformChunks = 4224;

        private readonly Dictionary<int, (CrowdTrackerMemoryOwner Owner, long Bytes)> _ledger = new Dictionary<
            int,
            (CrowdTrackerMemoryOwner, long)
        >(64);
        private readonly HashSet<int> _borrowedAliases = new HashSet<int>();
        private int _nextAllocationId = 1;

        public CrowdTierCaps Caps { get; }

        public long SharedBytes { get; private set; }
        public long SharedOtherBytes { get; private set; }
        public long GroundBytes { get; private set; }
        public long SurfaceBytes { get; private set; }
        public long AirBytes { get; private set; }
        public long TotalBytes => SharedBytes + GroundBytes + SurfaceBytes + AirBytes;

        // Peak concurrent live bytes (per owner and simultaneous total peak; never sums peaks from different timestamps)
        public long PeakSharedBytes { get; private set; }
        public long PeakSharedOtherBytes { get; private set; }
        public long PeakGroundBytes { get; private set; }
        public long PeakSurfaceBytes { get; private set; }
        public long PeakAirBytes { get; private set; }
        public long PeakTotalBytes { get; private set; }

        // Ledger-tracked concurrent bytes
        public long LedgerSharedCellsBytes { get; private set; }
        public long LedgerSharedOtherBytes { get; private set; }
        public long LedgerGroundBytes { get; private set; }
        public long LedgerSurfaceBytes { get; private set; }
        public long LedgerAirBytes { get; private set; }
        public long LedgerTotalBytes =>
            LedgerSharedCellsBytes + LedgerSharedOtherBytes + LedgerGroundBytes + LedgerSurfaceBytes + LedgerAirBytes;
        public long LedgerPeakTotalBytes { get; private set; }
        public long LedgerPeakSharedBytes { get; private set; }
        public long LedgerPeakSharedOtherBytes { get; private set; }
        public int LiveLedgerAllocationCount => _ledger.Count;

        public CrowdMemoryTracker(CrowdMemoryTier tier, bool useGround32x32Fallback)
        {
            Caps = ResolveCaps(tier, useGround32x32Fallback);
        }

        public static CrowdTier3Band ClassifyTier3Band(int nonUniformChunkCount)
        {
            if (nonUniformChunkCount <= Tier3BandAMaxNonUniformChunks)
            {
                return CrowdTier3Band.BandA;
            }

            if (nonUniformChunkCount <= Tier3BandBMaxNonUniformChunks)
            {
                return CrowdTier3Band.BandB;
            }

            return CrowdTier3Band.Stop;
        }

        public static CrowdTierCaps ResolveCaps(CrowdMemoryTier tier, bool useGround32x32Fallback)
        {
            var tileDivisor = useGround32x32Fallback ? 4 : 1;
            return tier switch
            {
                CrowdMemoryTier.Tier1Budget64MiB => new CrowdTierCaps(
                    totalBudgetBytes: 64L * BytesPerMiB,
                    sharedMaxBytes: 22L * BytesPerMiB,
                    sharedMaxIsExclusive: false,
                    sharedOtherMaxBytes: 6L * BytesPerMiB,
                    groundMaxLruTiles: Tier1Ground16Tiles / tileDivisor,
                    groundLruMaxBytes: 8L * BytesPerMiB,
                    groundStaticMaxBytes: 6L * BytesPerMiB,
                    groundTotalMaxBytes: 14L * BytesPerMiB,
                    surfaceStaticMaxBytes: 8L * BytesPerMiB,
                    surfaceLruMaxBytes: 10L * BytesPerMiB,
                    surfaceTotalStrictCapBytes: 18L * BytesPerMiB,
                    airMaxBytes: 6L * BytesPerMiB
                ),
                CrowdMemoryTier.Tier2Budget128MiB => new CrowdTierCaps(
                    totalBudgetBytes: 128L * BytesPerMiB,
                    sharedMaxBytes: 52L * BytesPerMiB,
                    sharedMaxIsExclusive: false,
                    sharedOtherMaxBytes: 6784L * BytesPerKiB,
                    groundMaxLruTiles: Tier2Ground16Tiles / tileDivisor,
                    groundLruMaxBytes: 16L * BytesPerMiB,
                    groundStaticMaxBytes: 12L * BytesPerMiB,
                    groundTotalMaxBytes: 28L * BytesPerMiB,
                    surfaceStaticMaxBytes: 10L * BytesPerMiB,
                    surfaceLruMaxBytes: 10L * BytesPerMiB,
                    surfaceTotalStrictCapBytes: 20L * BytesPerMiB,
                    airMaxBytes: 12L * BytesPerMiB
                ),
                CrowdMemoryTier.Tier3BandBBudget128MiB => new CrowdTierCaps(
                    totalBudgetBytes: 128L * BytesPerMiB,
                    sharedMaxBytes: 72L * BytesPerMiB,
                    sharedMaxIsExclusive: true,
                    sharedOtherMaxBytes: 6L * BytesPerMiB,
                    groundMaxLruTiles: Tier3BandBGround16Tiles / tileDivisor,
                    groundLruMaxBytes: 12L * BytesPerMiB,
                    groundStaticMaxBytes: 10L * BytesPerMiB,
                    groundTotalMaxBytes: 22L * BytesPerMiB,
                    surfaceStaticMaxBytes: 8L * BytesPerMiB,
                    surfaceLruMaxBytes: 10L * BytesPerMiB,
                    surfaceTotalStrictCapBytes: 18L * BytesPerMiB,
                    airMaxBytes: 12L * BytesPerMiB
                ),
                _ => new CrowdTierCaps(
                    totalBudgetBytes: 128L * BytesPerMiB,
                    sharedMaxBytes: 64L * BytesPerMiB,
                    sharedMaxIsExclusive: false,
                    sharedOtherMaxBytes: 6L * BytesPerMiB,
                    groundMaxLruTiles: Tier3BandAGround16Tiles / tileDivisor,
                    groundLruMaxBytes: 14L * BytesPerMiB,
                    groundStaticMaxBytes: 10L * BytesPerMiB,
                    groundTotalMaxBytes: 24L * BytesPerMiB,
                    surfaceStaticMaxBytes: 10L * BytesPerMiB,
                    surfaceLruMaxBytes: 10L * BytesPerMiB,
                    surfaceTotalStrictCapBytes: 20L * BytesPerMiB,
                    airMaxBytes: 12L * BytesPerMiB
                ),
            };
        }

        public int RecordAllocation(CrowdTrackerMemoryOwner owner, long bytes)
        {
            if (bytes < 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(bytes), bytes, "Allocation bytes must be non-negative.");
            }

            var id = _nextAllocationId++;
            _ledger[id] = (owner, bytes);
            AddOwnerBytes(owner, bytes);
            UpdateLedgerPeaks();
            return id;
        }

        // Records reallocation with concurrent old + new liveness before old buffer is freed.
        public int RecordReallocation(int oldAllocationId, CrowdTrackerMemoryOwner owner, long newBytes)
        {
            var newId = RecordAllocation(owner, newBytes);
            RecordFree(oldAllocationId);
            return newId;
        }

        // Borrowed aliases add 0 bytes and must reference a live tracked allocation.
        public bool RegisterBorrowAlias(int existingAllocationId)
        {
            if (!_ledger.ContainsKey(existingAllocationId))
            {
                return false;
            }

            _borrowedAliases.Add(existingAllocationId);
            return true;
        }

        public bool RecordFree(int allocationId)
        {
            if (!_ledger.TryGetValue(allocationId, out var entry))
            {
                return false;
            }

            _ledger.Remove(allocationId);
            _borrowedAliases.Remove(allocationId);
            AddOwnerBytes(entry.Owner, -entry.Bytes);
            return true;
        }

        public void SetSubsystemBytes(
            long sharedBytes,
            long groundBytes,
            long surfaceBytes,
            long airBytes,
            long sharedOtherBytes = 0L
        )
        {
            SharedBytes = Math.Max(0L, sharedBytes);
            SharedOtherBytes = Math.Max(0L, sharedOtherBytes);
            GroundBytes = Math.Max(0L, groundBytes);
            SurfaceBytes = Math.Max(0L, surfaceBytes);
            AirBytes = Math.Max(0L, airBytes);

            if (SharedBytes > PeakSharedBytes)
            {
                PeakSharedBytes = SharedBytes;
            }

            if (SharedOtherBytes > PeakSharedOtherBytes)
            {
                PeakSharedOtherBytes = SharedOtherBytes;
            }

            if (GroundBytes > PeakGroundBytes)
            {
                PeakGroundBytes = GroundBytes;
            }

            if (SurfaceBytes > PeakSurfaceBytes)
            {
                PeakSurfaceBytes = SurfaceBytes;
            }

            if (AirBytes > PeakAirBytes)
            {
                PeakAirBytes = AirBytes;
            }

            var total = TotalBytes;
            if (total > PeakTotalBytes)
            {
                PeakTotalBytes = total;
            }
        }

        public double TotalMiB => TotalBytes / (double)BytesPerMiB;

        private void AddOwnerBytes(CrowdTrackerMemoryOwner owner, long delta)
        {
            switch (owner)
            {
                case CrowdTrackerMemoryOwner.SharedCells:
                    LedgerSharedCellsBytes += delta;
                    break;
                case CrowdTrackerMemoryOwner.SharedOther:
                    LedgerSharedOtherBytes += delta;
                    break;
                case CrowdTrackerMemoryOwner.Ground:
                    LedgerGroundBytes += delta;
                    break;
                case CrowdTrackerMemoryOwner.Surface:
                    LedgerSurfaceBytes += delta;
                    break;
                case CrowdTrackerMemoryOwner.Air:
                    LedgerAirBytes += delta;
                    break;
            }
        }

        private void UpdateLedgerPeaks()
        {
            var shared = LedgerSharedCellsBytes + LedgerSharedOtherBytes;
            if (shared > LedgerPeakSharedBytes)
            {
                LedgerPeakSharedBytes = shared;
            }

            if (LedgerSharedOtherBytes > LedgerPeakSharedOtherBytes)
            {
                LedgerPeakSharedOtherBytes = LedgerSharedOtherBytes;
            }

            var total = LedgerTotalBytes;
            if (total > LedgerPeakTotalBytes)
            {
                LedgerPeakTotalBytes = total;
            }
        }
    }
}
