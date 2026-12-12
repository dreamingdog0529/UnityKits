using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    internal enum GateComparisonOperator : byte
    {
        LessThan = 0,
        LessThanOrEqual = 1,
        Equal = 2,
        GreaterThanOrEqual = 3,
    }

    internal enum GateDensityProfile : byte
    {
        Normal = 0,
        Dense = 1,
        WideDispersion = 2,
    }

    internal enum GateClockKind : byte
    {
        OuterWallClock = 0,
        FixedStepClock = 1,
        DualClock = 2,
    }

    internal readonly struct GateCaseContract
    {
        public readonly string CaseId;
        public readonly string ScenarioGroup;
        public readonly CrowdMemoryTier Tier;
        public readonly int TotalAgents;
        public readonly int GroundAgents;
        public readonly int SurfaceAgents;
        public readonly int AirAgents;
        public readonly int GoalCount;
        public readonly GateDensityProfile Density;
        public readonly bool LowAltitudeOptIn;
        public readonly GateClockKind ClockKind;
        public readonly string ComparisonBaselineCaseId;
        public readonly double TotalP95LimitMs;
        public readonly GateComparisonOperator TotalP95Op;
        public readonly double TotalMaxLimitMs;
        public readonly GateComparisonOperator TotalMaxOp;
        public readonly double SharedP95LimitMs;
        public readonly double SyncP95LimitMs;
        public readonly double GroundP95LimitMs;
        public readonly GateComparisonOperator GroundP95Op;
        public readonly double SurfaceP95LimitMs;
        public readonly double AirP95LimitMs;
        public readonly double AirMaxLimitMs;
        public readonly GateComparisonOperator AirMaxOp;
        public readonly bool UseStressUnitLimitsForSurfaceAndAir;

        public GateCaseContract(
            string caseId,
            string scenarioGroup,
            CrowdMemoryTier tier,
            int groundAgents,
            int surfaceAgents,
            int airAgents,
            int goalCount,
            GateDensityProfile density,
            bool lowAltitudeOptIn,
            GateClockKind clockKind,
            string comparisonBaselineCaseId,
            double totalP95LimitMs,
            GateComparisonOperator totalP95Op,
            double totalMaxLimitMs,
            GateComparisonOperator totalMaxOp,
            double sharedP95LimitMs,
            double syncP95LimitMs,
            double groundP95LimitMs,
            GateComparisonOperator groundP95Op,
            double surfaceP95LimitMs,
            double airP95LimitMs,
            double airMaxLimitMs,
            GateComparisonOperator airMaxOp,
            bool useStressUnitLimitsForSurfaceAndAir = false
        )
        {
            CaseId = caseId;
            ScenarioGroup = scenarioGroup;
            Tier = tier;
            TotalAgents = groundAgents + surfaceAgents + airAgents;
            GroundAgents = groundAgents;
            SurfaceAgents = surfaceAgents;
            AirAgents = airAgents;
            GoalCount = goalCount;
            Density = density;
            LowAltitudeOptIn = lowAltitudeOptIn;
            ClockKind = clockKind;
            ComparisonBaselineCaseId = comparisonBaselineCaseId;
            TotalP95LimitMs = totalP95LimitMs;
            TotalP95Op = totalP95Op;
            TotalMaxLimitMs = totalMaxLimitMs;
            TotalMaxOp = totalMaxOp;
            SharedP95LimitMs = sharedP95LimitMs;
            SyncP95LimitMs = syncP95LimitMs;
            GroundP95LimitMs = groundP95LimitMs;
            GroundP95Op = groundP95Op;
            SurfaceP95LimitMs = surfaceP95LimitMs;
            AirP95LimitMs = airP95LimitMs;
            AirMaxLimitMs = airMaxLimitMs;
            AirMaxOp = airMaxOp;
            UseStressUnitLimitsForSurfaceAndAir = useStressUnitLimitsForSurfaceAndAir;
        }
    }

    internal readonly struct GateMemoryTierBudget
    {
        public readonly CrowdMemoryTier Tier;
        public readonly int StoredChunks;
        public readonly long TotalMaxExclusiveBytes;
        public readonly long SharedMaxBytes;
        public readonly GateComparisonOperator SharedOp;
        public readonly long GroundMaxBytes;
        public readonly long SurfaceMaxBytes;
        public readonly long AirMaxBytes;
        public readonly long GroundStaticMaxBytes;
        public readonly int GroundLruMaxTiles;
        public readonly long GroundLruMaxBytes;
        public readonly long SharedOtherMaxBytes;

        public GateMemoryTierBudget(
            CrowdMemoryTier tier,
            int storedChunks,
            long totalMaxExclusiveBytes,
            long sharedMaxBytes,
            GateComparisonOperator sharedOp,
            long groundMaxBytes,
            long surfaceMaxBytes,
            long airMaxBytes,
            long groundStaticMaxBytes,
            int groundLruMaxTiles,
            long groundLruMaxBytes,
            long sharedOtherMaxBytes
        )
        {
            Tier = tier;
            StoredChunks = storedChunks;
            TotalMaxExclusiveBytes = totalMaxExclusiveBytes;
            SharedMaxBytes = sharedMaxBytes;
            SharedOp = sharedOp;
            GroundMaxBytes = groundMaxBytes;
            SurfaceMaxBytes = surfaceMaxBytes;
            AirMaxBytes = airMaxBytes;
            GroundStaticMaxBytes = groundStaticMaxBytes;
            GroundLruMaxTiles = groundLruMaxTiles;
            GroundLruMaxBytes = groundLruMaxBytes;
            SharedOtherMaxBytes = sharedOtherMaxBytes;
        }
    }

    // Single source of truth for Phase F frozen gate thresholds, case matrix, and contract hash.
    internal static class CrowdGateContract
    {
        public const int ContractVersion = 1;
        public const long BytesPerMiB = 1048576L;
        public const int FixedFps = 60;
        public const float FixedDeltaTimeSeconds = 1.0f / FixedFps;
        public const int WarmupFrames = 60;
        public const int SteadyFrames = 300;
        public const int TailTrackingFrames = 61;

        public const int SeedPrimary = 41;
        public const int SeedSecondary = 42;
        public const int SeedTertiary = 43;

        // CPU thresholds (ms)
        public const double Total1000P95MaxExclusiveMs = 3.50;
        public const double Total1000MaxExclusiveMs = 6.00;
        public const double Total3000P95MaxExclusiveMs = 8.00;
        public const double Total3000MaxExclusiveMs = 12.00;
        public const double Air450MaxExclusiveMs = 1.80;
        public const double MultiGoalRatioMaxInclusive = 1.35;
        public const double OptInP50IncreaseRatioMaxInclusive = 1.30;
        public const double TransformSyncGate2TriggerMs = 1.00;

        // Destruction thresholds (ms)
        public const double DestructionDeltaMaxInclusiveMs = 4.40;
        public const double DestructionFrame0TotalMaxInclusiveMs = 7.90;
        public const double DestructionFrame0TotalMaxExclusiveMs = 8.00;
        public const double DestructionFollowupTotalMaxInclusiveMs = 7.60;
        public const double DestructionFollowupDeltaMaxInclusiveMs = 4.10;
        public const double DestructionNormalPortionMaxInclusiveMs = 3.50;
        public const double DestructionOccupancyMaxInclusiveMs = 0.30;
        public const double DestructionSyncMaxInclusiveMs = 0.10;
        public const double DestructionChamferMaxInclusiveMs = 1.45;
        public const double DestructionGroundMaxInclusiveMs = 0.90;
        public const double DestructionSurfaceMaxInclusiveMs = 0.95;
        public const double DestructionAirMaxInclusiveMs = 0.70;
        public const double Destruction16ReflectionMaxExclusiveMs = 500.0;
        public const int Destruction16ReflectionMaxSteps = 29;
        public const int NormalGoalTrackingMaxSteps = 30;

        // Quality / penetration / deadlock thresholds
        public const double OrcaEtaP99MaxInclusive = 0.10;
        public const double OrcaEtaMaxInclusive = 0.25;
        public const int OrcaSustainedPenetrationMaxSteps = 12;
        public const double SoftEtaP95MaxInclusive = 0.25;
        public const double SoftEtaMaxInclusive = 0.50;
        public const double DeadlockSpeedThresholdMetersPerSecond = 0.05;
        public const int DeadlockMaxSteps = 60;
        public const double AirApertureUnpassedRateMaxExclusive = 0.02;
        public const double OverpassLateralDeviationMaxExclusiveMeters = 0.35;
        public const int LruMissRateDenominator = 20; // 20 * misses <= requests (<= 5%)

        // Non-uniform chunk tier classification boundaries
        public const int Tier3BandAMaxNonUniformChunks = 3712;
        public const int Tier3BandBMaxNonUniformChunks = 4223;
        public const int Tier3StopMinNonUniformChunks = 4224;

        public static readonly GateMemoryTierBudget[] MemoryBudgets =
        {
            new GateMemoryTierBudget(
                CrowdMemoryTier.Tier1Budget64MiB,
                storedChunks: 1024,
                totalMaxExclusiveBytes: 64L * BytesPerMiB,
                sharedMaxBytes: 22L * BytesPerMiB,
                sharedOp: GateComparisonOperator.LessThanOrEqual,
                groundMaxBytes: 14L * BytesPerMiB,
                surfaceMaxBytes: 18L * BytesPerMiB,
                airMaxBytes: 6L * BytesPerMiB,
                groundStaticMaxBytes: 6L * BytesPerMiB,
                groundLruMaxTiles: 512,
                groundLruMaxBytes: 8L * BytesPerMiB,
                sharedOtherMaxBytes: 6L * BytesPerMiB
            ),
            new GateMemoryTierBudget(
                CrowdMemoryTier.Tier2Budget128MiB,
                storedChunks: 2904,
                totalMaxExclusiveBytes: 128L * BytesPerMiB,
                sharedMaxBytes: 52L * BytesPerMiB,
                sharedOp: GateComparisonOperator.LessThanOrEqual,
                groundMaxBytes: 28L * BytesPerMiB,
                surfaceMaxBytes: 20L * BytesPerMiB,
                airMaxBytes: 12L * BytesPerMiB,
                groundStaticMaxBytes: 12L * BytesPerMiB,
                groundLruMaxTiles: 1024,
                groundLruMaxBytes: 16L * BytesPerMiB,
                sharedOtherMaxBytes: 6784L * 1024L // 6.625 MiB
            ),
            new GateMemoryTierBudget(
                CrowdMemoryTier.Tier3BandABudget128MiB,
                storedChunks: 6144,
                totalMaxExclusiveBytes: 128L * BytesPerMiB,
                sharedMaxBytes: 64L * BytesPerMiB,
                sharedOp: GateComparisonOperator.LessThanOrEqual,
                groundMaxBytes: 24L * BytesPerMiB,
                surfaceMaxBytes: 20L * BytesPerMiB,
                airMaxBytes: 12L * BytesPerMiB,
                groundStaticMaxBytes: 10L * BytesPerMiB,
                groundLruMaxTiles: 1024,
                groundLruMaxBytes: 14L * BytesPerMiB,
                sharedOtherMaxBytes: 6L * BytesPerMiB
            ),
            new GateMemoryTierBudget(
                CrowdMemoryTier.Tier3BandBBudget128MiB,
                storedChunks: 6144,
                totalMaxExclusiveBytes: 128L * BytesPerMiB,
                sharedMaxBytes: 72L * BytesPerMiB,
                sharedOp: GateComparisonOperator.LessThan,
                groundMaxBytes: 22L * BytesPerMiB,
                surfaceMaxBytes: 18L * BytesPerMiB,
                airMaxBytes: 12L * BytesPerMiB,
                groundStaticMaxBytes: 10L * BytesPerMiB,
                groundLruMaxTiles: 896,
                groundLruMaxBytes: 12L * BytesPerMiB,
                sharedOtherMaxBytes: 6L * BytesPerMiB
            ),
        };

        public static readonly GateCaseContract[] RequiredCases = BuildRequiredCases();

        public static string ComputeContractHashSha256()
        {
            var sb = new StringBuilder(4096);
            sb.Append("v=").Append(ContractVersion).Append('\n');
            for (var i = 0; i < MemoryBudgets.Length; i++)
            {
                var m = MemoryBudgets[i];
                sb.Append("mem:")
                    .Append(m.Tier)
                    .Append('|')
                    .Append(m.StoredChunks)
                    .Append('|')
                    .Append(m.TotalMaxExclusiveBytes)
                    .Append('|')
                    .Append(m.SharedMaxBytes)
                    .Append('|')
                    .Append(m.SharedOp)
                    .Append('|')
                    .Append(m.GroundMaxBytes)
                    .Append('|')
                    .Append(m.SurfaceMaxBytes)
                    .Append('|')
                    .Append(m.AirMaxBytes)
                    .Append('\n');
            }

            for (var i = 0; i < RequiredCases.Length; i++)
            {
                var c = RequiredCases[i];
                sb.Append("case:")
                    .Append(c.CaseId)
                    .Append('|')
                    .Append(c.Tier)
                    .Append('|')
                    .Append(c.GroundAgents)
                    .Append('/')
                    .Append(c.SurfaceAgents)
                    .Append('/')
                    .Append(c.AirAgents)
                    .Append('|')
                    .Append(c.GoalCount)
                    .Append('|')
                    .Append(c.Density)
                    .Append('|')
                    .Append(c.LowAltitudeOptIn ? '1' : '0')
                    .Append('|')
                    .Append(c.TotalP95LimitMs.ToString("R"))
                    .Append('|')
                    .Append(c.TotalMaxLimitMs.ToString("R"))
                    .Append('|')
                    .Append(c.ComparisonBaselineCaseId)
                    .Append('\n');
            }

            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
            var hex = new StringBuilder(bytes.Length * 2);
            for (var i = 0; i < bytes.Length; i++)
            {
                hex.Append(bytes[i].ToString("x2"));
            }

            return hex.ToString();
        }

        private static GateCaseContract[] BuildRequiredCases()
        {
            var list = new List<GateCaseContract>(32)
            {
                // Scenario A: 96x32x96 @0.75m equal distribution 300 & 900
                CreateStandard1000Case(
                    "A_300_4g_off",
                    "A",
                    CrowdMemoryTier.Tier1Budget64MiB,
                    100,
                    100,
                    100,
                    4,
                    GateDensityProfile.Normal,
                    false,
                    string.Empty
                ),
                new GateCaseContract(
                    "A_900_4g_off",
                    "A",
                    CrowdMemoryTier.Tier1Budget64MiB,
                    300,
                    300,
                    300,
                    4,
                    GateDensityProfile.Normal,
                    false,
                    GateClockKind.OuterWallClock,
                    string.Empty,
                    Total1000P95MaxExclusiveMs,
                    GateComparisonOperator.LessThan,
                    Total1000MaxExclusiveMs,
                    GateComparisonOperator.LessThan,
                    0.35,
                    0.20,
                    1.65,
                    GateComparisonOperator.LessThanOrEqual,
                    2.15,
                    1.15,
                    Air450MaxExclusiveMs,
                    GateComparisonOperator.LessThan,
                    useStressUnitLimitsForSurfaceAndAir: true
                ),
                // Scenario D: G-1 wide dispersion 1,000 agents, 4 goals
                CreateStandard1000Case(
                    "G1_D_T3_1000_4g_off",
                    "G-1",
                    CrowdMemoryTier.Tier3BandABudget128MiB,
                    600,
                    250,
                    150,
                    4,
                    GateDensityProfile.WideDispersion,
                    false,
                    string.Empty
                ),
                // Scenario G-2: Destruction 1/4/8/16 chunks (Tier 1, 1,000 agents, 4 goals)
                CreateStandard1000Case(
                    "G2_T1_1000_4g_dest1",
                    "G-2",
                    CrowdMemoryTier.Tier1Budget64MiB,
                    600,
                    250,
                    150,
                    4,
                    GateDensityProfile.Normal,
                    false,
                    string.Empty,
                    GateClockKind.DualClock
                ),
                CreateStandard1000Case(
                    "G2_T1_1000_4g_dest4",
                    "G-2",
                    CrowdMemoryTier.Tier1Budget64MiB,
                    600,
                    250,
                    150,
                    4,
                    GateDensityProfile.Normal,
                    false,
                    string.Empty,
                    GateClockKind.DualClock
                ),
                CreateStandard1000Case(
                    "G2_T1_1000_4g_dest8",
                    "G-2",
                    CrowdMemoryTier.Tier1Budget64MiB,
                    600,
                    250,
                    150,
                    4,
                    GateDensityProfile.Normal,
                    false,
                    string.Empty,
                    GateClockKind.DualClock
                ),
                CreateStandard1000Case(
                    "G2_T1_1000_4g_dest16",
                    "G-2",
                    CrowdMemoryTier.Tier1Budget64MiB,
                    600,
                    250,
                    150,
                    4,
                    GateDensityProfile.Normal,
                    false,
                    string.Empty,
                    GateClockKind.DualClock
                ),
                // Scenario G-3: Ground congestion & overpass (strict < 1.65 and < 3.65)
                new GateCaseContract(
                    "G3_Ground_600",
                    "G-3",
                    CrowdMemoryTier.Tier1Budget64MiB,
                    600,
                    0,
                    0,
                    1,
                    GateDensityProfile.Normal,
                    false,
                    GateClockKind.OuterWallClock,
                    string.Empty,
                    Total1000P95MaxExclusiveMs,
                    GateComparisonOperator.LessThan,
                    Total1000MaxExclusiveMs,
                    GateComparisonOperator.LessThan,
                    0.35,
                    0.20,
                    1.65,
                    GateComparisonOperator.LessThan,
                    0.95,
                    0.50,
                    1.10,
                    GateComparisonOperator.LessThanOrEqual
                ),
                new GateCaseContract(
                    "G3_Ground_1800",
                    "G-3",
                    CrowdMemoryTier.Tier2Budget128MiB,
                    1800,
                    0,
                    0,
                    1,
                    GateDensityProfile.Normal,
                    false,
                    GateClockKind.OuterWallClock,
                    string.Empty,
                    Total3000P95MaxExclusiveMs,
                    GateComparisonOperator.LessThan,
                    Total3000MaxExclusiveMs,
                    GateComparisonOperator.LessThan,
                    0.60,
                    0.25,
                    3.65,
                    GateComparisonOperator.LessThan,
                    2.15,
                    1.15,
                    Air450MaxExclusiveMs,
                    GateComparisonOperator.LessThan
                ),
            };

            // Scenario B/C/G-4: 1,000 agents on Tier 1 & Tier 2 with 1/4/8/16 goals
            var tiers = new[] { CrowdMemoryTier.Tier1Budget64MiB, CrowdMemoryTier.Tier2Budget128MiB };
            var tierTags = new[] { "T1", "T2" };
            var goalCounts1000 = new[] { 1, 4, 8, 16 };
            for (var t = 0; t < tiers.Length; t++)
            {
                var base4g = $"G4_{tierTags[t]}_1000_4g_norm_off";
                for (var g = 0; g < goalCounts1000.Length; g++)
                {
                    var gc = goalCounts1000[g];
                    var cmp = gc == 8 || gc == 16 ? base4g : string.Empty;
                    list.Add(
                        CreateStandard1000Case(
                            $"G4_{tierTags[t]}_1000_{gc}g_norm_off",
                            "G-4",
                            tiers[t],
                            600,
                            250,
                            150,
                            gc,
                            GateDensityProfile.Normal,
                            false,
                            cmp
                        )
                    );
                }

                // Normal opt-in & Dense off/on pairs
                list.Add(
                    CreateStandard1000Case(
                        $"G4_{tierTags[t]}_1000_4g_norm_on",
                        "G-4",
                        tiers[t],
                        600,
                        250,
                        150,
                        4,
                        GateDensityProfile.Normal,
                        true,
                        base4g
                    )
                );
                var denseOff = $"G4_{tierTags[t]}_1000_4g_dense_off";
                list.Add(
                    CreateStandard1000Case(
                        denseOff,
                        "G-4",
                        tiers[t],
                        600,
                        250,
                        150,
                        4,
                        GateDensityProfile.Dense,
                        false,
                        string.Empty
                    )
                );
                list.Add(
                    CreateStandard1000Case(
                        $"G4_{tierTags[t]}_1000_4g_dense_on",
                        "G-4",
                        tiers[t],
                        600,
                        250,
                        150,
                        4,
                        GateDensityProfile.Dense,
                        true,
                        denseOff
                    )
                );

                // 3,000 agents: 4/8 goals + opt-in pairs (normal & dense)
                var base3000Off = $"G4_{tierTags[t]}_3000_4g_norm_off";
                list.Add(
                    CreateStress3000Case(
                        base3000Off,
                        "G-4",
                        tiers[t],
                        4,
                        GateDensityProfile.Normal,
                        false,
                        string.Empty
                    )
                );
                list.Add(
                    CreateStress3000Case(
                        $"G4_{tierTags[t]}_3000_8g_norm_off",
                        "G-4",
                        tiers[t],
                        8,
                        GateDensityProfile.Normal,
                        false,
                        base3000Off
                    )
                );
                list.Add(
                    CreateStress3000Case(
                        $"G4_{tierTags[t]}_3000_4g_norm_on",
                        "G-4",
                        tiers[t],
                        4,
                        GateDensityProfile.Normal,
                        true,
                        base3000Off
                    )
                );
                var dense3000Off = $"G4_{tierTags[t]}_3000_4g_dense_off";
                list.Add(
                    CreateStress3000Case(
                        dense3000Off,
                        "G-4",
                        tiers[t],
                        4,
                        GateDensityProfile.Dense,
                        false,
                        string.Empty
                    )
                );
                list.Add(
                    CreateStress3000Case(
                        $"G4_{tierTags[t]}_3000_4g_dense_on",
                        "G-4",
                        tiers[t],
                        4,
                        GateDensityProfile.Dense,
                        true,
                        dense3000Off
                    )
                );
            }

            // Air 450 aperture with 16 moving goals
            list.Add(
                CreateStress3000Case(
                    "G4_Air450_Aperture_16g",
                    "G-4",
                    CrowdMemoryTier.Tier2Budget128MiB,
                    16,
                    GateDensityProfile.Normal,
                    false,
                    string.Empty
                )
            );

            return list.ToArray();
        }

        private static GateCaseContract CreateStandard1000Case(
            string id,
            string group,
            CrowdMemoryTier tier,
            int g,
            int s,
            int a,
            int goals,
            GateDensityProfile density,
            bool optIn,
            string baselineId,
            GateClockKind clock = GateClockKind.OuterWallClock
        ) =>
            new GateCaseContract(
                id,
                group,
                tier,
                g,
                s,
                a,
                goals,
                density,
                optIn,
                clock,
                baselineId,
                Total1000P95MaxExclusiveMs,
                GateComparisonOperator.LessThan,
                Total1000MaxExclusiveMs,
                GateComparisonOperator.LessThan,
                0.35,
                0.20,
                1.65,
                GateComparisonOperator.LessThanOrEqual,
                0.95,
                0.50,
                1.10,
                GateComparisonOperator.LessThanOrEqual
            );

        private static GateCaseContract CreateStress3000Case(
            string id,
            string group,
            CrowdMemoryTier tier,
            int goals,
            GateDensityProfile density,
            bool optIn,
            string baselineId
        ) =>
            new GateCaseContract(
                id,
                group,
                tier,
                1800,
                750,
                450,
                goals,
                density,
                optIn,
                GateClockKind.OuterWallClock,
                baselineId,
                Total3000P95MaxExclusiveMs,
                GateComparisonOperator.LessThan,
                Total3000MaxExclusiveMs,
                GateComparisonOperator.LessThan,
                0.60,
                0.25,
                3.65,
                GateComparisonOperator.LessThanOrEqual,
                2.15,
                1.15,
                Air450MaxExclusiveMs,
                GateComparisonOperator.LessThan
            );
    }
}
