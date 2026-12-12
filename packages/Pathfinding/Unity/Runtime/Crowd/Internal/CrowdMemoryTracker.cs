using System;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal readonly struct CrowdTierCaps
    {
        public readonly long TotalBudgetBytes;
        public readonly int GroundMaxLruTiles;
        public readonly long GroundLruMaxBytes;
        public readonly long GroundStaticMaxBytes;
        public readonly long SurfaceStaticMaxBytes;
        public readonly long SurfaceLruMaxBytes;
        public readonly long SurfaceTotalStrictCapBytes;
        public readonly long AirMaxBytes;

        public CrowdTierCaps(
            long totalBudgetBytes,
            int groundMaxLruTiles,
            long groundLruMaxBytes,
            long groundStaticMaxBytes,
            long surfaceStaticMaxBytes,
            long surfaceLruMaxBytes,
            long surfaceTotalStrictCapBytes,
            long airMaxBytes
        )
        {
            TotalBudgetBytes = totalBudgetBytes;
            GroundMaxLruTiles = groundMaxLruTiles;
            GroundLruMaxBytes = groundLruMaxBytes;
            GroundStaticMaxBytes = groundStaticMaxBytes;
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

        public CrowdTierCaps Caps { get; }

        public long SharedBytes { get; private set; }
        public long GroundBytes { get; private set; }
        public long SurfaceBytes { get; private set; }
        public long AirBytes { get; private set; }
        public long TotalBytes => SharedBytes + GroundBytes + SurfaceBytes + AirBytes;

        public CrowdMemoryTracker(CrowdMemoryTier tier, bool useGround32x32Fallback)
        {
            Caps = ResolveCaps(tier, useGround32x32Fallback);
        }

        public static CrowdTierCaps ResolveCaps(CrowdMemoryTier tier, bool useGround32x32Fallback)
        {
            var tileDivisor = useGround32x32Fallback ? 4 : 1;
            return tier switch
            {
                CrowdMemoryTier.Tier1Budget64MiB => new CrowdTierCaps(
                    totalBudgetBytes: 64L * BytesPerMiB,
                    groundMaxLruTiles: Tier1Ground16Tiles / tileDivisor,
                    groundLruMaxBytes: 8L * BytesPerMiB,
                    groundStaticMaxBytes: 4L * BytesPerMiB,
                    surfaceStaticMaxBytes: 8L * BytesPerMiB,
                    surfaceLruMaxBytes: 10L * BytesPerMiB,
                    surfaceTotalStrictCapBytes: 18L * BytesPerMiB,
                    airMaxBytes: 4L * BytesPerMiB
                ),
                CrowdMemoryTier.Tier2Budget128MiB => new CrowdTierCaps(
                    totalBudgetBytes: 128L * BytesPerMiB,
                    groundMaxLruTiles: Tier2Ground16Tiles / tileDivisor,
                    groundLruMaxBytes: 16L * BytesPerMiB,
                    groundStaticMaxBytes: 6L * BytesPerMiB,
                    surfaceStaticMaxBytes: 10L * BytesPerMiB,
                    surfaceLruMaxBytes: 9_961_472L,
                    surfaceTotalStrictCapBytes: 20L * BytesPerMiB,
                    airMaxBytes: 6L * BytesPerMiB
                ),
                CrowdMemoryTier.Tier3BandBBudget128MiB => new CrowdTierCaps(
                    totalBudgetBytes: 128L * BytesPerMiB,
                    groundMaxLruTiles: Tier3BandBGround16Tiles / tileDivisor,
                    groundLruMaxBytes: 12L * BytesPerMiB,
                    groundStaticMaxBytes: 8L * BytesPerMiB,
                    surfaceStaticMaxBytes: 8L * BytesPerMiB,
                    surfaceLruMaxBytes: 10L * BytesPerMiB,
                    surfaceTotalStrictCapBytes: 18L * BytesPerMiB,
                    airMaxBytes: 8L * BytesPerMiB
                ),
                _ => new CrowdTierCaps(
                    totalBudgetBytes: 128L * BytesPerMiB,
                    groundMaxLruTiles: Tier3BandAGround16Tiles / tileDivisor,
                    groundLruMaxBytes: 14L * BytesPerMiB,
                    groundStaticMaxBytes: 8L * BytesPerMiB,
                    surfaceStaticMaxBytes: 10L * BytesPerMiB,
                    surfaceLruMaxBytes: 9_961_472L,
                    surfaceTotalStrictCapBytes: 20L * BytesPerMiB,
                    airMaxBytes: 8L * BytesPerMiB
                ),
            };
        }

        public void SetSubsystemBytes(long sharedBytes, long groundBytes, long surfaceBytes, long airBytes)
        {
            SharedBytes = Math.Max(0L, sharedBytes);
            GroundBytes = Math.Max(0L, groundBytes);
            SurfaceBytes = Math.Max(0L, surfaceBytes);
            AirBytes = Math.Max(0L, airBytes);
        }

        public double TotalMiB => TotalBytes / (double)BytesPerMiB;
    }
}
