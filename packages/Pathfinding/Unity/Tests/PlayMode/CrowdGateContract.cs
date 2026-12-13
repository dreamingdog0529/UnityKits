using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
        GreaterThan = 4,
    }

    internal enum GateDensityProfile : byte
    {
        Normal = 0,
        Dense = 1,
        WideDispersion = 2,
        LegacyDense = 3,
        NotApplicable = 4,
    }

    internal enum GateClockKind : byte
    {
        OuterWallClock = 0,
        FixedStepClock = 1,
        DualClock = 2,
        EditModeProfiler = 3,
    }

    internal readonly struct GateRational
    {
        public readonly long Num;
        public readonly long Den;

        public GateRational(long num, long den)
        {
            if (den <= 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(den), "Denominator must be positive.");
            }

            Num = num;
            Den = den;
        }

        public double ToDouble() => (double)Num / Den;
    }

    internal readonly struct GateComparisonEdge
    {
        public readonly string BaselineCaseId;
        public readonly string Kind;
        public readonly GateComparisonOperator Operator;
        public readonly GateRational Value;
        public readonly string Metric,
            Unit,
            Window,
            ZeroDenominator;
        public readonly bool SameProcess;

        public GateComparisonEdge(
            string baselineCaseId,
            string kind,
            GateComparisonOperator op,
            GateRational value,
            string metric,
            string unit,
            string window,
            string zeroDenominator,
            bool sameProcess
        )
        {
            BaselineCaseId = baselineCaseId ?? string.Empty;
            Kind = kind ?? string.Empty;
            Operator = op;
            Value = value;
            Metric = metric;
            Unit = unit;
            Window = window;
            ZeroDenominator = zeroDenominator;
            SameProcess = sameProcess;
        }
    }

    internal readonly struct GateCaseContract
    {
        // Keep the full parsed input alongside the indexed fields. No second parse or file access.
        public readonly IReadOnlyDictionary<string, object> Fields;
        public readonly string CaseId;
        public readonly string Group;
        public readonly string Terrain;
        public readonly string ExtentToken;
        public readonly string CellToken;
        public readonly string TierToken;
        public readonly int GroundAgents;
        public readonly int SurfaceAgents;
        public readonly int AirAgents;
        public readonly int TotalAgents;
        public readonly int GoalCount;
        public readonly GateDensityProfile Density;
        public readonly string SwitchLowAltitude;
        public readonly string AvoidanceMode;
        public readonly string EventName;
        public readonly string ControlKind;
        public readonly string WindowId;
        public readonly string DeadlineId;
        public readonly string[] DeadlineIds;
        public readonly GateClockKind ClockKind;
        public readonly string MemoryTierRef;
        public readonly string QualityProfile;
        public readonly string TestFullName;
        public readonly string InitialStateSha256;
        public readonly string OfficialCounterpartCaseId;
        public readonly int[] FireFrames;
        public readonly string[] AliasRefs;
        public readonly GateComparisonEdge[] ComparisonEdges;
        public readonly string[] RequiredRawStreams;
        public readonly string[] EvidenceTypes;
        public readonly string[] Stages;
        public readonly string[] MandatoryInvariants;
        public readonly string[] KnownNegativeIds;

        public GateCaseContract(
            Dictionary<string, object> fields,
            string caseId,
            string group,
            string terrain,
            string extentToken,
            string cellToken,
            string tierToken,
            int groundAgents,
            int surfaceAgents,
            int airAgents,
            int goalCount,
            GateDensityProfile density,
            string switchLowAltitude,
            string avoidanceMode,
            string eventName,
            string controlKind,
            string windowId,
            string deadlineId,
            string[] deadlineIds,
            GateClockKind clockKind,
            string memoryTierRef,
            string qualityProfile,
            string testFullName,
            string initialStateSha256,
            string officialCounterpartCaseId,
            int[] fireFrames,
            string[] aliasRefs,
            GateComparisonEdge[] comparisonEdges,
            string[] requiredRawStreams,
            string[] evidenceTypes,
            string[] stages,
            string[] mandatoryInvariants,
            string[] knownNegativeIds
        )
        {
            Fields = fields;
            CaseId = caseId;
            Group = group;
            Terrain = terrain;
            ExtentToken = extentToken;
            CellToken = cellToken;
            TierToken = tierToken;
            GroundAgents = groundAgents;
            SurfaceAgents = surfaceAgents;
            AirAgents = airAgents;
            TotalAgents = groundAgents + surfaceAgents + airAgents;
            GoalCount = goalCount;
            Density = density;
            SwitchLowAltitude = switchLowAltitude;
            AvoidanceMode = avoidanceMode;
            EventName = eventName;
            ControlKind = controlKind;
            WindowId = windowId;
            DeadlineId = deadlineId;
            DeadlineIds = deadlineIds ?? Array.Empty<string>();
            ClockKind = clockKind;
            MemoryTierRef = memoryTierRef;
            QualityProfile = qualityProfile;
            TestFullName = testFullName;
            InitialStateSha256 = initialStateSha256 ?? string.Empty;
            OfficialCounterpartCaseId = officialCounterpartCaseId ?? string.Empty;
            FireFrames = fireFrames ?? Array.Empty<int>();
            AliasRefs = aliasRefs ?? Array.Empty<string>();
            ComparisonEdges = comparisonEdges ?? Array.Empty<GateComparisonEdge>();
            RequiredRawStreams = requiredRawStreams ?? Array.Empty<string>();
            EvidenceTypes = evidenceTypes ?? Array.Empty<string>();
            Stages = stages ?? Array.Empty<string>();
            MandatoryInvariants = mandatoryInvariants ?? Array.Empty<string>();
            KnownNegativeIds = knownNegativeIds ?? Array.Empty<string>();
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
        public readonly int GroundLru32x32MaxTiles;
        public readonly long GroundLruMaxBytes;
        public readonly long SurfaceStaticMaxBytes;
        public readonly long SurfaceLruMaxBytes;
        public readonly int SurfaceLruMaxChunks;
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
            int groundLru32x32MaxTiles,
            long groundLruMaxBytes,
            long surfaceStaticMaxBytes,
            long surfaceLruMaxBytes,
            int surfaceLruMaxChunks,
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
            GroundLru32x32MaxTiles = groundLru32x32MaxTiles;
            GroundLruMaxBytes = groundLruMaxBytes;
            SurfaceStaticMaxBytes = surfaceStaticMaxBytes;
            SurfaceLruMaxBytes = surfaceLruMaxBytes;
            SurfaceLruMaxChunks = surfaceLruMaxChunks;
            SharedOtherMaxBytes = sharedOtherMaxBytes;
        }
    }

    internal sealed class CrowdContractException : Exception
    {
        public readonly string ViolationId;

        public CrowdContractException(string violationId, string message)
            : base($"[{violationId}] {message}")
        {
            ViolationId = violationId;
        }
    }

    internal sealed class CrowdFrozenContract
    {
        public readonly IReadOnlyDictionary<string, object> Sections;
        public readonly int SchemaVersion;

        public IReadOnlyDictionary<string, object> ResolvePopulation(string caseId, int seed)
        {
            var scenario = (Dictionary<string, object>)CasesById[caseId].Fields["scenario_spec"];
            var ids = (Dictionary<string, object>)scenario["population_by_seed"];
            var id = (string)ids[seed.ToString(CultureInfo.InvariantCulture)];
            return (Dictionary<string, object>)((Dictionary<string, object>)Sections["populations"])[id];
        }

        public readonly string ContractSha256;
        public readonly long ContractByteLength;
        public readonly string PlanSha256;
        public readonly string DesignReviewRSha256;
        public readonly GateCaseContract[] Cases;
        public readonly Dictionary<string, GateCaseContract> CasesById;
        public readonly Dictionary<string, string[]> StageCaseIds;
        public readonly Dictionary<string, string[]> TestEntrypointCaseIds;
        public readonly Dictionary<string, string> GroupCReferences;
        public readonly HashSet<string> ViolationIds;

        public CrowdFrozenContract(
            Dictionary<string, object> sections,
            int schemaVersion,
            string contractSha256,
            long contractByteLength,
            string planSha256,
            string designReviewRSha256,
            GateCaseContract[] cases,
            Dictionary<string, GateCaseContract> casesById,
            Dictionary<string, string[]> stageCaseIds,
            Dictionary<string, string[]> testEntrypointCaseIds,
            Dictionary<string, string> groupCReferences,
            HashSet<string> violationIds
        )
        {
            Sections = sections;
            SchemaVersion = schemaVersion;
            ContractSha256 = contractSha256;
            ContractByteLength = contractByteLength;
            PlanSha256 = planSha256;
            DesignReviewRSha256 = designReviewRSha256;
            Cases = cases;
            CasesById = casesById;
            StageCaseIds = stageCaseIds;
            TestEntrypointCaseIds = testEntrypointCaseIds;
            GroupCReferences = groupCReferences;
            ViolationIds = violationIds;
        }

        public bool TryGetCase(string caseId, out GateCaseContract gateCase) =>
            CasesById.TryGetValue(caseId, out gateCase);

        public string[] GetPlannedCaseIdsForStage(string stage)
        {
            if (string.IsNullOrWhiteSpace(stage) || !StageCaseIds.TryGetValue(stage, out var ids))
            {
                throw new CrowdContractException("CASE_SET", $"Unknown stage '{stage}' in frozen contract.");
            }

            return ids;
        }

        public string[] GetPlannedCaseIdsForTest(string testFullName)
        {
            if (
                string.IsNullOrWhiteSpace(testFullName) || !TestEntrypointCaseIds.TryGetValue(testFullName, out var ids)
            )
            {
                throw new CrowdContractException(
                    "CASE_SET",
                    $"Test entrypoint '{testFullName}' is not registered in frozen contract."
                );
            }

            return ids;
        }
    }

    // Frozen contract loader and constants shared across PlayMode verification and gate tests.
    // Authority for the canonical contract digest belongs solely to the external launcher freeze record.
    internal static class CrowdGateContract
    {
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void RecordEditorEnvironment()
        {
            if (Environment.GetEnvironmentVariable("CROWD_LOG_EDITOR_ENVIRONMENT") != "1")
                return;

            var options = Unity.Burst.BurstCompiler.Options;
            UnityEngine.Debug.Log(
                $"CrowdEditor Mono={Type.GetType("Mono.Runtime") != null} Burst={options.EnableBurstCompilation} "
                    + $"Safety={options.EnableBurstSafetyChecks} ForceSafety={options.ForceEnableBurstSafetyChecks} "
                    + $"Workers={Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount} Hz={System.Diagnostics.Stopwatch.Frequency}"
            );
        }
#endif

        public const string FrozenContractPathEnvVar = "CROWD_GATES_CONTRACT_PATH";
        public const string FrozenContractSha256EnvVar = "CROWD_GATES_CONTRACT_SHA256";

        public const string ExpectedPlanSha256 = "d1e61d19b119587db2c4bc3b80259d634e3353c98644de2f08747c45ad9faa9a";
        public const string ExpectedDesignReviewRSha256 =
            "e01c80365877ac3f2952476fb9377b294e767ff4b71d68405b6acd56a65448d8";
        public const string ExpectedDemoVolumeAssetSha256 =
            "06acabeb8c21c71e8856e8b22b65ccb8dba032ef3c71ba3ba7aae3ca4a901d2e";
        public const string ExpectedDemoVolumeAssetGuid = "f9819ec2151b0d3efa12d5823e146b54";

        public const int ExpectedSchemaVersion = 3;
        public const int CaseIdTokenCount = 12;
        public const long BytesPerMiB = 1048576L;
        public const long BytesPerKiB = 1024L;
        public const int FixedFps = 60;
        public const float FixedDeltaTimeSeconds = 1.0f / FixedFps;
        public const int WarmupFrames = 60;
        public const int SteadyFrames = 300;
        public const int TailTrackingFrames = 61;
        public const int AperturePassFrames = 600;
        public const int CompletionWaitMaxFrames = 30;

        public const int SeedPrimary = 41;
        public const int SeedSecondary = 42;
        public const int SeedTertiary = 43;

        // Quality / penetration / deadlock thresholds
        public const double OrcaEtaP99MaxInclusive = 0.10;
        public const double OrcaEtaMaxInclusive = 0.25;
        public const int OrcaSustainedPenetrationMaxSteps = 12;
        public const double SoftEtaP95MaxInclusive = 0.25;
        public const double SoftEtaMaxInclusive = 0.50;
        public const double DeadlockSpeedThresholdMetersPerSecond = 0.05;
        public const int DeadlockMaxSteps = 60;
        public const int AirApertureTotalAgents = 450;
        public const int AirApertureMaxUnpassed = 8;
        public const int LruMissRateDenominator = 20;

        // Non-uniform chunk tier classification boundaries
        public const int Tier3BandAMaxNonUniformChunks = 3712;
        public const int Tier3BandBMaxNonUniformChunks = 4223;
        public const int Tier3StopMinNonUniformChunks = 4224;

        // Violation IDs
        public const string ViolationAnchorMissing = "ANCHOR_MISSING";
        public const string ViolationAnchorDigest = "ANCHOR_DIGEST";
        public const string ViolationContractDiverged = "CONTRACT_DIVERGED";
        public const string ViolationToolDiverged = "TOOL_DIVERGED";
        public const string ViolationCaseSet = "CASE_SET";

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
                groundLru32x32MaxTiles: 128,
                groundLruMaxBytes: 8L * BytesPerMiB,
                surfaceStaticMaxBytes: 8L * BytesPerMiB,
                surfaceLruMaxBytes: 10L * BytesPerMiB,
                surfaceLruMaxChunks: 426,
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
                groundLru32x32MaxTiles: 256,
                groundLruMaxBytes: 16L * BytesPerMiB,
                surfaceStaticMaxBytes: 10L * BytesPerMiB,
                surfaceLruMaxBytes: 10L * BytesPerMiB,
                surfaceLruMaxChunks: 426,
                sharedOtherMaxBytes: 6784L * BytesPerKiB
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
                groundLru32x32MaxTiles: 256,
                groundLruMaxBytes: 14L * BytesPerMiB,
                surfaceStaticMaxBytes: 10L * BytesPerMiB,
                surfaceLruMaxBytes: 10L * BytesPerMiB,
                surfaceLruMaxChunks: 426,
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
                groundLru32x32MaxTiles: 224,
                groundLruMaxBytes: 12L * BytesPerMiB,
                surfaceStaticMaxBytes: 8L * BytesPerMiB,
                surfaceLruMaxBytes: 10L * BytesPerMiB,
                surfaceLruMaxChunks: 426,
                sharedOtherMaxBytes: 6L * BytesPerMiB
            ),
        };

        public static string ComputeSha256Hex(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(bytes);
            var sb = new StringBuilder(hash.Length * 2);
            for (var i = 0; i < hash.Length; i++)
            {
                sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }

        public static CrowdFrozenContract LoadFromEnvironment()
        {
            var path = Environment.GetEnvironmentVariable(FrozenContractPathEnvVar);
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new CrowdContractException(
                    ViolationAnchorMissing,
                    $"Environment variable '{FrozenContractPathEnvVar}' is not set."
                );
            }

            var expectedSha = Environment.GetEnvironmentVariable(FrozenContractSha256EnvVar);
            if (string.IsNullOrWhiteSpace(expectedSha))
            {
                throw new CrowdContractException(
                    ViolationAnchorDigest,
                    $"Environment variable '{FrozenContractSha256EnvVar}' is not set."
                );
            }

            if (!File.Exists(path))
            {
                throw new CrowdContractException(
                    ViolationAnchorMissing,
                    $"Frozen contract file not found at '{path}'."
                );
            }

            var bytes = File.ReadAllBytes(path);
            return LoadFromFrozenBytes(bytes, expectedSha.Trim());
        }

        public static CrowdFrozenContract LoadFromFrozenBytes(byte[] contractUtf8Bytes, string expectedSha256Hex)
        {
            if (contractUtf8Bytes == null || contractUtf8Bytes.Length == 0)
            {
                throw new CrowdContractException(ViolationAnchorMissing, "Frozen contract byte payload is empty.");
            }

            if (string.IsNullOrWhiteSpace(expectedSha256Hex))
            {
                throw new CrowdContractException(ViolationAnchorDigest, "Expected contract SHA-256 must be provided.");
            }

            var actualSha = ComputeSha256Hex(contractUtf8Bytes);
            if (!string.Equals(actualSha, expectedSha256Hex, StringComparison.OrdinalIgnoreCase))
            {
                throw new CrowdContractException(
                    ViolationContractDiverged,
                    $"Frozen contract digest mismatch: expected '{expectedSha256Hex}', actual '{actualSha}'."
                );
            }

            var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(
                contractUtf8Bytes
            );
            var root = StrictJsonReader.ParseObject(text);

            var schemaVersion = (int)RequireInt64(root, "contract_schema_version");
            if (schemaVersion != ExpectedSchemaVersion)
            {
                throw new CrowdContractException(
                    ViolationContractDiverged,
                    $"Unexpected contract_schema_version: {schemaVersion}."
                );
            }

            var provenance = RequireObject(root, "normative_provenance");
            var planSha = RequireString(provenance, "plan_sha256");
            var reviewSha = RequireString(provenance, "design_review_r_sha256");
            if (
                !string.Equals(planSha, ExpectedPlanSha256, StringComparison.Ordinal)
                || !string.Equals(reviewSha, ExpectedDesignReviewRSha256, StringComparison.Ordinal)
            )
            {
                throw new CrowdContractException(
                    ViolationContractDiverged,
                    "Normative provenance hashes do not match Plan/Review R."
                );
            }

            var violationList = RequireArray(root, "violation_ids");
            var violationSet = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < violationList.Count; i++)
            {
                violationSet.Add(RequireStringElement(violationList[i], "violation_ids"));
            }

            // Require deterministic hash, PRNG, and legacy H policy sections.
            RequireObject(root, "initial_state_hash_spec");
            RequireObject(root, "prng_spec");
            RequireObject(root, "f_reopen_legacy_h_policy");

            foreach (
                var section in new[]
                {
                    "windows",
                    "deadlines",
                    "quality_profiles",
                    "cpu_profiles",
                    "settings_contract",
                    "input_bounds",
                    "fixed_clock",
                    "memory_tiers",
                    "measurement_rules",
                    "launch_plan",
                    "input_schema",
                    "terrain_specs",
                    "populations",
                    "stage_rules",
                    "threshold_controls",
                    "ground_adjustment",
                    "raw_stream_schemas",
                    "artifact_schemas",
                }
            )
            {
                RequireObject(root, section);
            }
            var rawStreamSchemas = RequireObject(root, "raw_stream_schemas");
            var universalJoinColumns = new[]
            {
                "run_id",
                "candidate_sha",
                "trial",
                "seed",
                "case_id",
                "process_id",
                "execution_frame",
                "step_world_id",
                "step_id",
                "sequence",
            };
            foreach (var rsKv in rawStreamSchemas)
            {
                var streamObj = RequireObjectElement(rsKv.Value, rsKv.Key);
                var colsObj = RequireObject(streamObj, "columns");
                for (var u = 0; u < universalJoinColumns.Length; u++)
                {
                    if (!colsObj.ContainsKey(universalJoinColumns[u]))
                    {
                        throw new CrowdContractException(
                            ViolationContractDiverged,
                            $"raw_stream_schemas['{rsKv.Key}'] is missing universal join column '{universalJoinColumns[u]}'."
                        );
                    }
                }
            }

            var artifactSchemas = RequireObject(root, "artifact_schemas");
            var anchorFields = RequireObject(RequireObject(artifactSchemas, "anchor.json"), "fields");
            foreach (
                var anchorKey in new[]
                {
                    "impl_id",
                    "run_id",
                    "contract_schema_version",
                    "f_reopen_commit_sha",
                    "f_reopen_tree_sha",
                    "contract_byte_length",
                    "contract_sha256",
                    "plan_sha256",
                    "design_review_r_sha256",
                    "design_sha256",
                    "sealed_at_utc",
                }
            )
            {
                if (!anchorFields.ContainsKey(anchorKey))
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"artifact_schemas['anchor.json'] is missing required field '{anchorKey}'."
                    );
                }
            }

            var groundAdj = RequireObject(root, "ground_adjustment");
            var fourOrigins = RequireObject(groundAdj, "four_origins");
            foreach (
                var originKey in new[] { "W0_1_ground_bytes", "W0_1_tile_p95", "G1_ground_bytes", "G3_ground_p95" }
            )
            {
                RequireArray(fourOrigins, originKey);
            }
            RequireObject(groundAdj, "tile32_lru_caps");

            var fixtures = RequireObject(root, "normal_fixtures");
            var thresholdControls = RequireObject(root, "threshold_controls");
            var fixtureIds = new HashSet<string>(thresholdControls.Keys, StringComparer.Ordinal);
            foreach (var tcKv in thresholdControls)
            {
                var tcObj = RequireObjectElement(tcKv.Value, tcKv.Key);
                var tcMut = RequireObject(tcObj, "mutation");
                ValidateMutationSchema(tcKv.Key, tcMut, rawStreamSchemas, artifactSchemas, fixtures);
            }

            var stopStages = new Dictionary<string, string>(StringComparer.Ordinal);
            var negBaselines = new Dictionary<string, string>(StringComparer.Ordinal);
            var negTargetArtifacts = new Dictionary<string, string>(StringComparer.Ordinal);
            var negCatalogArr = RequireArray(root, "negative_catalog");
            var negCatalogMap = new Dictionary<string, string>(negCatalogArr.Count, StringComparer.Ordinal);
            for (var i = 0; i < negCatalogArr.Count; i++)
            {
                var nObj = RequireObjectElement(negCatalogArr[i], "negative_catalog");
                var nid = RequireString(nObj, "id");
                if (!fixtureIds.Add(nid))
                    throw new CrowdContractException(ViolationContractDiverged, $"Duplicate fixture ID '{nid}'.");

                var nviol = RequireString(nObj, "expected_violation");
                var mutObj = RequireObject(nObj, "mutation");
                var baselineId = RequireString(mutObj, "normal_baseline_case_id");
                var targetArtifact = RequireString(mutObj, "target_artifact");
                var targetField = RequireString(mutObj, "target_field");
                if (
                    string.IsNullOrEmpty(baselineId)
                    || string.IsNullOrEmpty(targetArtifact)
                    || string.IsNullOrEmpty(targetField)
                    || string.IsNullOrEmpty(RequireString(mutObj, "change_kind"))
                    || !mutObj.ContainsKey("row_selector")
                    || !mutObj.ContainsKey("baseline_value")
                    || !mutObj.ContainsKey("mutated_value")
                    || mutObj["baseline_value"] is bool
                    || mutObj["mutated_value"] is bool
                    || mutObj["recompute_derived"] is not bool
                )
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"negative_catalog entry '{nid}' is missing executable baseline/mutation fields."
                    );
                }

                ValidateMutationSchema(nid, mutObj, rawStreamSchemas, artifactSchemas, fixtures);

                stopStages.Add(nid, RequireString(nObj, "expected_stop_stage"));
                negBaselines.Add(nid, baselineId);
                negTargetArtifacts.Add(nid, targetArtifact);
                if (!violationSet.Contains(nviol))
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"negative_catalog entry '{nid}' references unknown violation '{nviol}'."
                    );
                }

                if (negCatalogMap.ContainsKey(nid))
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Duplicate negative_catalog id '{nid}'."
                    );
                }

                negCatalogMap.Add(nid, nviol);
            }

            if (fixtures.Count != fixtureIds.Count)
                throw new CrowdContractException(ViolationContractDiverged, "Unknown fixture IDs.");

            var rawCases = RequireArray(root, "cases");
            var parsedCases = new GateCaseContract[rawCases.Count];
            var casesById = new Dictionary<string, GateCaseContract>(rawCases.Count, StringComparer.Ordinal);
            var referencedNegIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < rawCases.Count; i++)
            {
                var cObj = RequireObjectElement(rawCases[i], "cases");
                var parsed = ParseCase(cObj, negCatalogMap, referencedNegIds);
                ValidateInputs(root, cObj, parsed, stopStages);
                if (casesById.ContainsKey(parsed.CaseId))
                {
                    throw new CrowdContractException(
                        ViolationCaseSet,
                        $"Duplicate case_id '{parsed.CaseId}' in frozen contract."
                    );
                }

                parsedCases[i] = parsed;
                casesById.Add(parsed.CaseId, parsed);
            }

            ValidateHpaFixtureSchemas(root, fixtures, casesById, rawStreamSchemas);

            if (referencedNegIds.Count != negCatalogMap.Count)
            {
                throw new CrowdContractException(
                    ViolationContractDiverged,
                    $"negative_catalog ({negCatalogMap.Count}) does not match referenced case known_negatives ({referencedNegIds.Count})."
                );
            }

            foreach (var kv in negBaselines)
            {
                if (!casesById.TryGetValue(kv.Value, out var baselineCase))
                {
                    throw new CrowdContractException(
                        ViolationCaseSet,
                        $"negative_catalog entry '{kv.Key}' references missing normal_baseline_case_id '{kv.Value}'."
                    );
                }

                if (Array.IndexOf(baselineCase.Stages, stopStages[kv.Key]) < 0)
                {
                    throw new CrowdContractException(
                        ViolationCaseSet,
                        $"negative_catalog entry '{kv.Key}' baseline '{kv.Value}' does not belong to stop stage '{stopStages[kv.Key]}'."
                    );
                }

                var baselineExecKind = OptionalString(
                    (Dictionary<string, object>)baselineCase.Fields,
                    "execution_kind"
                );
                if (
                    string.Equals(baselineExecKind, "archive", StringComparison.Ordinal)
                    || string.Equals(baselineCase.ControlKind, "conditional", StringComparison.Ordinal)
                    || string.Equals(baselineCase.ControlKind, "negative_probe", StringComparison.Ordinal)
                )
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"negative_catalog entry '{kv.Key}' baseline '{kv.Value}' cannot be archive/conditional/negative_probe."
                    );
                }

                var targetArt = negTargetArtifacts[kv.Key];
                if (
                    targetArt.StartsWith("raw_json.", StringComparison.Ordinal)
                    && !string.Equals(targetArt, "raw_json.summary", StringComparison.Ordinal)
                )
                {
                    var reqStream = targetArt.Substring("raw_json.".Length);
                    if (Array.IndexOf(baselineCase.RequiredRawStreams, reqStream) < 0)
                    {
                        throw new CrowdContractException(
                            ViolationContractDiverged,
                            $"negative_catalog entry '{kv.Key}' targets stream '{reqStream}' not required by baseline '{kv.Value}'."
                        );
                    }
                }
            }

            // Verify every 4-origin ground_adjustment chain shares identical terrain_spec_ref with its origin.
            foreach (var originKv in fourOrigins)
            {
                var chainsArr = RequireArrayElement(originKv.Value, originKv.Key);
                for (var ci = 0; ci < chainsArr.Count; ci++)
                {
                    var chArr = RequireArrayElement(chainsArr[ci], originKv.Key);
                    if (chArr.Count < 2)
                        continue;
                    var originId = RequireStringElement(chArr[0], originKv.Key);
                    var originTerrain = RequireString(
                        RequireObject((Dictionary<string, object>)casesById[originId].Fields, "scenario_spec"),
                        "terrain_spec_ref"
                    );
                    for (var si = 1; si < chArr.Count; si++)
                    {
                        var stepId = RequireStringElement(chArr[si], originKv.Key);
                        var stepTerrain = RequireString(
                            RequireObject((Dictionary<string, object>)casesById[stepId].Fields, "scenario_spec"),
                            "terrain_spec_ref"
                        );
                        if (!string.Equals(originTerrain, stepTerrain, StringComparison.Ordinal))
                        {
                            throw new CrowdContractException(
                                ViolationContractDiverged,
                                $"ground_adjustment chain '{originKv.Key}' case '{stepId}' terrain_spec_ref diverges from origin '{originId}'."
                            );
                        }
                    }
                }
            }

            // Verify every comparison edge and official counterpart targets an existing case_id.
            for (var i = 0; i < parsedCases.Length; i++)
            {
                var edges = parsedCases[i].ComparisonEdges;
                for (var e = 0; e < edges.Length; e++)
                {
                    if (!casesById.ContainsKey(edges[e].BaselineCaseId))
                    {
                        throw new CrowdContractException(
                            ViolationCaseSet,
                            $"Case '{parsedCases[i].CaseId}' references missing baseline '{edges[e].BaselineCaseId}'."
                        );
                    }
                }

                if (
                    !string.IsNullOrEmpty(parsedCases[i].OfficialCounterpartCaseId)
                    && !casesById.ContainsKey(parsedCases[i].OfficialCounterpartCaseId)
                )
                {
                    throw new CrowdContractException(
                        ViolationCaseSet,
                        $"Case '{parsedCases[i].CaseId}' references missing counterpart '{parsedCases[i].OfficialCounterpartCaseId}'."
                    );
                }
            }

            var groupCRefArr = RequireArray(root, "group_c_references");
            var groupCReferences = new Dictionary<string, string>(groupCRefArr.Count, StringComparer.Ordinal);
            for (var i = 0; i < groupCRefArr.Count; i++)
            {
                var rObj = RequireObjectElement(groupCRefArr[i], "group_c_references");
                var aliasId = RequireString(rObj, "c_alias_id");
                var targetId = RequireString(rObj, "target_case_id");
                if (!casesById.ContainsKey(targetId))
                {
                    throw new CrowdContractException(
                        ViolationCaseSet,
                        $"Group C alias '{aliasId}' targets unknown case_id '{targetId}'."
                    );
                }

                groupCReferences.Add(aliasId, targetId);
            }

            var soMatrixArr = RequireArray(root, "so_load_control_matrix");
            for (var i = 0; i < soMatrixArr.Count; i++)
            {
                var mObj = RequireObjectElement(soMatrixArr[i], "so_load_control_matrix");
                var fwd = RequireObject(mObj, "forward_pair");
                var rev = RequireObject(mObj, "reverse_pair");
                var pairIds = new[]
                {
                    RequireString(fwd, "first_enabled_case_id"),
                    RequireString(fwd, "second_disabled_case_id"),
                    RequireString(rev, "first_disabled_case_id"),
                    RequireString(rev, "second_enabled_case_id"),
                };
                for (var p = 0; p < pairIds.Length; p++)
                {
                    if (!casesById.ContainsKey(pairIds[p]))
                    {
                        throw new CrowdContractException(
                            ViolationCaseSet,
                            $"so_load_control_matrix references missing case_id '{pairIds[p]}'."
                        );
                    }
                }

                var unloadedId = OptionalString(mObj, "isolated_unloaded_case_id");
                if (!string.IsNullOrEmpty(unloadedId) && !casesById.ContainsKey(unloadedId))
                {
                    throw new CrowdContractException(
                        ViolationCaseSet,
                        $"so_load_control_matrix references missing unloaded case_id '{unloadedId}'."
                    );
                }
            }

            var stagesObj = RequireObject(root, "stages");
            var stageCaseIds = new Dictionary<string, string[]>(stagesObj.Count, StringComparer.Ordinal);
            foreach (var kv in stagesObj)
            {
                var arr = RequireArrayElement(kv.Value, kv.Key);
                var ids = ToStringArray(arr, kv.Key);
                var stageSet = new HashSet<string>(ids, StringComparer.Ordinal);
                if (
                    stageSet.Count != ids.Length
                    || RequireInt64(RequireObject(RequireObject(root, "stage_rules"), kv.Key), "planned_case_count")
                        != ids.Length
                )
                    throw new CrowdContractException(ViolationCaseSet, kv.Key);
                for (var i = 0; i < ids.Length; i++)
                {
                    if (!casesById.ContainsKey(ids[i]))
                    {
                        throw new CrowdContractException(
                            ViolationCaseSet,
                            $"Stage '{kv.Key}' references unknown case_id '{ids[i]}'."
                        );
                    }
                }

                for (var i = 0; i < parsedCases.Length; i++)
                {
                    var hasStage = Array.IndexOf(parsedCases[i].Stages, kv.Key) >= 0;
                    if (hasStage != stageSet.Contains(parsedCases[i].CaseId))
                    {
                        throw new CrowdContractException(
                            ViolationCaseSet,
                            $"Stage '{kv.Key}' bidirectional mismatch on case '{parsedCases[i].CaseId}'."
                        );
                    }
                }

                stageCaseIds.Add(kv.Key, ids);
            }

            var mapped = new HashSet<string>(StringComparer.Ordinal);
            var teObj = RequireObject(root, "test_entrypoints");
            var testEntrypointCaseIds = new Dictionary<string, string[]>(teObj.Count, StringComparer.Ordinal);
            foreach (var kv in teObj)
            {
                var arr = RequireArrayElement(kv.Value, kv.Key);
                var ids = ToStringArray(arr, kv.Key);
                foreach (var id in ids)
                {
                    if (!mapped.Add(id) || !casesById.TryGetValue(id, out var row) || row.TestFullName != kv.Key)
                        throw new CrowdContractException(ViolationCaseSet, id);
                }
                testEntrypointCaseIds.Add(kv.Key, ids);
            }

            if (mapped.Count != parsedCases.Length)
                throw new CrowdContractException(ViolationCaseSet, "Incomplete test entrypoint coverage.");
            return new CrowdFrozenContract(
                root,
                schemaVersion,
                actualSha,
                contractUtf8Bytes.LongLength,
                planSha,
                reviewSha,
                parsedCases,
                casesById,
                stageCaseIds,
                testEntrypointCaseIds,
                groupCReferences,
                violationSet
            );
        }

        private static bool SameFixtureValue(object left, object right)
        {
            if (left is List<object> a && right is List<object> b)
            {
                if (a.Count != b.Count)
                    return false;
                for (var i = 0; i < a.Count; i++)
                    if (!SameFixtureValue(a[i], b[i]))
                        return false;
                return true;
            }
            if (left is Dictionary<string, object> x && right is Dictionary<string, object> y)
            {
                if (x.Count != y.Count)
                    return false;
                foreach (var pair in x)
                    if (!y.TryGetValue(pair.Key, out var value) || !SameFixtureValue(pair.Value, value))
                        return false;
                return true;
            }
            return Equals(left, right);
        }

        private static void ValidateMutationSchema(
            string entryId,
            Dictionary<string, object> mutObj,
            Dictionary<string, object> rawStreamSchemas,
            Dictionary<string, object> artifactSchemas,
            Dictionary<string, object> fixtures
        )
        {
            var targetArtifact = RequireString(mutObj, "target_artifact");
            var targetField = RequireString(mutObj, "target_field");
            var changeKind = RequireString(mutObj, "change_kind");
            var rowSelector = RequireObject(mutObj, "row_selector");

            Dictionary<string, object> schemaFields;
            if (
                targetArtifact.StartsWith("raw_json.", StringComparison.Ordinal)
                && !string.Equals(targetArtifact, "raw_json.summary", StringComparison.Ordinal)
            )
            {
                var streamName = targetArtifact.Substring("raw_json.".Length);
                var streamObj = RequireObject(rawStreamSchemas, streamName);
                schemaFields = RequireObject(streamObj, "columns");
            }
            else
            {
                var artObj = RequireObject(artifactSchemas, targetArtifact);
                schemaFields = RequireObject(artObj, "fields");
            }

            if (!schemaFields.TryGetValue(targetField, out var fieldDefObj))
            {
                throw new CrowdContractException(
                    ViolationContractDiverged,
                    $"Mutation entry '{entryId}' target_field '{targetField}' not frozen in '{targetArtifact}'."
                );
            }

            var fieldDef = RequireObjectElement(fieldDefObj, targetField);
            if (fieldDef.TryGetValue("derived", out var derivedObj) && derivedObj is bool isDerived && isDerived)
            {
                throw new CrowdContractException(
                    ViolationContractDiverged,
                    $"Mutation entry '{entryId}' targets derived field '{targetArtifact}.{targetField}'."
                );
            }

            var fixture = RequireObject(fixtures, entryId);
            var join = RequireObject(fixture, "join");
            var stream = RequireString(fixture, "stream");
            if (
                targetArtifact.StartsWith("raw_json.", StringComparison.Ordinal)
                && targetArtifact != "raw_json.summary"
                && targetArtifact != "raw_json." + stream
            )
                throw new CrowdContractException(ViolationContractDiverged, $"Wrong source stream for '{entryId}'.");

            var controlMetric = OptionalString(mutObj, "metric");
            if (controlMetric == "channel_alloc" || controlMetric == "solve_alloc")
            {
                if (RequireString(fixture, "hpa_table") != controlMetric)
                    throw new CrowdContractException(ViolationContractDiverged, $"Wrong H fixture for '{entryId}'.");
            }

            var requiresLowerBound =
                (controlMetric == "orca_sustained_violation_ratio" || controlMetric == "dest_fge1_occupancy")
                && OptionalString(mutObj, "position") == "below";
            if (requiresLowerBound != mutObj.ContainsKey("lower_bound"))
                throw new CrowdContractException(
                    ViolationContractDiverged,
                    $"Lower-bound rule scope differs for '{entryId}'."
                );
            if (requiresLowerBound)
            {
                var lowerBound = RequireObject(mutObj, "lower_bound");
                ValidateLowerBoundMutation(entryId, mutObj, lowerBound, targetArtifact, targetField);
            }

            var keys = RequireObject(RequireObject(rawStreamSchemas, stream), "columns");
            var sequence = RequireInt64(rowSelector, "sequence");
            var rows = RequireArray(fixture, "rows");
            var columns = RequireArray(fixture, "columns");
            var index = columns.IndexOf(targetField);
            if (
                RequireString(mutObj, "fixture_id") != entryId
                || RequireString(mutObj, "normal_baseline_case_id") != RequireString(join, "case_id")
                || sequence < 1
                || sequence > rows.Count
                || index < 0
                || columns.LastIndexOf(targetField) != index
                || rows[(int)sequence - 1] is not List<object> selected
                || selected.Count != columns.Count
                || !mutObj.TryGetValue("baseline_value", out var baseline)
                || !SameFixtureValue(selected[index], baseline)
                || !mutObj.TryGetValue("mutated_value", out var replacement)
                || (changeKind == "replace_value" && SameFixtureValue(baseline, replacement))
                || selected[0] is not long frame
                || RequireInt64(rowSelector, "execution_frame") != frame
                || RequireInt64(rowSelector, "step_id") != frame
                || RequireInt64(join, "trial") < 1
                || RequireInt64(join, "seed") < 1
                || string.IsNullOrEmpty(RequireString(join, "process_id"))
                || rowSelector.Count != join.Count + 3
            )
                throw new CrowdContractException(ViolationContractDiverged, $"Invalid fixture for '{entryId}'.");

            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i] is not List<object> row || row.Count != columns.Count || row[0] is not long)
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Malformed row {i + 1} in '{entryId}'."
                    );
            }

            foreach (var pair in join)
            {
                if (!rowSelector.TryGetValue(pair.Key, out var value) || !Equals(value, pair.Value))
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Fixture key mismatch in '{entryId}'."
                    );
            }
            foreach (var selKey in rowSelector.Keys)
            {
                if (!keys.ContainsKey(selKey))
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Mutation entry '{entryId}' row_selector key '{selKey}' is not a frozen column of '{targetArtifact}'."
                    );
                }
            }

            if (fieldDef.TryGetValue("type", out var typeObj) && typeObj is string fieldType)
            {
                var isIntType =
                    string.Equals(fieldType, "int64", StringComparison.Ordinal)
                    || string.Equals(fieldType, "uint64", StringComparison.Ordinal)
                    || string.Equals(fieldType, "int32", StringComparison.Ordinal);
                if (isIntType)
                {
                    if (!mutObj.TryGetValue("baseline_value", out var baseVal) || baseVal is not long)
                    {
                        throw new CrowdContractException(
                            ViolationContractDiverged,
                            $"Mutation entry '{entryId}' baseline_value must be exact integer for '{targetArtifact}.{targetField}' ({fieldType})."
                        );
                    }

                    if (!mutObj.TryGetValue("mutated_value", out var mutVal))
                    {
                        throw new CrowdContractException(
                            ViolationContractDiverged,
                            $"Mutation entry '{entryId}' missing mutated_value."
                        );
                    }

                    var allowNullForOmit =
                        mutVal == null && string.Equals(changeKind, "omit_field", StringComparison.Ordinal);
                    if (!allowNullForOmit && mutVal is not long)
                    {
                        throw new CrowdContractException(
                            ViolationContractDiverged,
                            $"Mutation entry '{entryId}' mutated_value must be exact integer for '{targetArtifact}.{targetField}' ({fieldType})."
                        );
                    }
                }
            }
        }

        // The only full row templates available here are the normalized H synthetic
        // controls. Projected controls elsewhere in the catalog are not promoted
        // to full cases, and none of these rows may be substituted for a live run.
        private static void ValidateHpaFixtureSchemas(
            Dictionary<string, object> root,
            Dictionary<string, object> fixtures,
            Dictionary<string, GateCaseContract> casesById,
            Dictionary<string, object> rawSchemas
        )
        {
            var hpa = RequireObject(RequireObject(root, "fixture_encoding"), "hpa");
            var materialization = RequireObject(hpa, "materialization");
            var tables = RequireObject(hpa, "tables");
            var bindings = RequireObject(materialization, "injected_fields");
            if (
                RequireInt64(materialization, "version") != 1
                || RequireString(materialization, "scope") != "normalized_synthetic_h_only"
                || RequireString(materialization, "empty_stream") != "job_edge"
                || RequireInt64(materialization, "frame") != 61
                || RequireInt64(materialization, "sequence_base") != 1
                || RequireString(materialization, "artifact_container") != "separate_from_raw_payload"
            )
                throw new CrowdContractException(ViolationContractDiverged, "Unsupported H fixture materialization.");

            var neededTables = new HashSet<string>(StringComparer.Ordinal);
            var payloads = RequireObject(materialization, "artifact_payload_formats");
            foreach (var pair in fixtures)
            {
                var fixture = RequireObjectElement(pair.Value, pair.Key);
                if (!fixture.TryGetValue("hpa_table", out var tableIdObj))
                    continue;

                var tableId = RequireStringElement(tableIdObj, pair.Key);
                var table = RequireObject(tables, tableId);
                var join = RequireObject(fixture, "join");
                var caseId = RequireString(join, "case_id");
                if (
                    !casesById.TryGetValue(caseId, out var hCase)
                    || RequireString((Dictionary<string, object>)hCase.Fields, "group") != "H"
                    || hCase.TestFullName != RequireString(RequireObject(hpa, "case"), "test_full_name")
                    || RequireString(fixture, "stream") != "gc"
                    || RequireObject(fixture, "constants").Count != 0
                    || RequireString(join, "run_id") != "fixture/" + pair.Key
                )
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Invalid H case binding '{pair.Key}'."
                    );

                if (payloads.Count != hCase.EvidenceTypes.Length)
                    throw new CrowdContractException(ViolationContractDiverged, "H fixture artifact set differs.");
                foreach (var artifact in hCase.EvidenceTypes)
                    RequireString(payloads, artifact);

                var observed = new HashSet<string>(table.Keys, StringComparer.Ordinal) { "run", "case", "artifact" };
                if (!observed.SetEquals(hCase.RequiredRawStreams) || observed.Count != table.Count + 3)
                    throw new CrowdContractException(ViolationContractDiverged, "H fixture raw stream set differs.");

                var joined = new HashSet<string>(join.Keys, StringComparer.Ordinal)
                {
                    "frame",
                    "execution_frame",
                    "step_id",
                    "sequence",
                };
                if (joined.Count != join.Count + 4)
                    throw new CrowdContractException(ViolationContractDiverged, "H fixture has duplicate key sources.");

                foreach (var schemaName in new[] { "run", "case" })
                {
                    var schema = RequireObject(RequireObject(rawSchemas, schemaName), "columns");
                    ValidateHpaTemplateRow(
                        RequireObject(hpa, schemaName),
                        schema,
                        joined,
                        RequireArray(bindings, schemaName)
                    );
                }

                foreach (var streamPair in table)
                {
                    var schema = RequireObject(RequireObject(rawSchemas, streamPair.Key), "columns");
                    var rows = RequireArrayElement(streamPair.Value, streamPair.Key);
                    if ((rows.Count == 0) != (streamPair.Key == "job_edge"))
                        throw new CrowdContractException(
                            ViolationContractDiverged,
                            $"Wrong H empty stream '{streamPair.Key}'."
                        );
                    foreach (var row in rows)
                        ValidateHpaTemplateRow(
                            RequireObjectElement(row, streamPair.Key),
                            schema,
                            joined,
                            Array.Empty<object>()
                        );
                }

                var events = RequireArray(table, "gc");
                var columns = ToStringArray(RequireArray(fixture, "columns"), pair.Key);
                var projected = RequireArray(fixture, "rows");
                if (projected.Count != events.Count || columns.Length < 2 || columns[0] != "frame")
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"H allocation projection differs: '{pair.Key}'."
                    );
                for (var i = 0; i < events.Count; i++)
                {
                    var e = RequireObjectElement(events[i], "gc");
                    var row = RequireArrayElement(projected[i], "rows");
                    var offered = new HashSet<string>(StringComparer.Ordinal);
                    if (row.Count != columns.Length || !Equals(row[0], 61L))
                        throw new CrowdContractException(
                            ViolationContractDiverged,
                            $"Malformed H allocation row: '{pair.Key}'."
                        );
                    for (var k = 1; k < row.Count; k++)
                    {
                        if (
                            !offered.Add(columns[k])
                            || !e.TryGetValue(columns[k], out var val)
                            || !SameFixtureValue(val, row[k])
                        )
                            throw new CrowdContractException(
                                ViolationContractDiverged,
                                $"H source row mismatch: '{pair.Key}'."
                            );
                    }
                    if (offered.Count != e.Count)
                        throw new CrowdContractException(
                            ViolationContractDiverged,
                            $"Incomplete H source row: '{pair.Key}'."
                        );
                }

                neededTables.Add(tableId);
            }

            if (neededTables.Count != 2 || !neededTables.SetEquals(tables.Keys))
                throw new CrowdContractException(ViolationContractDiverged, "Missing or unused H allocation table.");
        }

        private static void ValidateHpaTemplateRow(
            Dictionary<string, object> row,
            Dictionary<string, object> schema,
            HashSet<string> joined,
            IReadOnlyList<object> supplied
        )
        {
            var columns = new HashSet<string>(joined, StringComparer.Ordinal);
            foreach (var col in supplied)
            {
                if (!columns.Add(RequireStringElement(col, "injected_fields")))
                    throw new CrowdContractException(ViolationContractDiverged, "Overlapping H generated columns.");
            }
            foreach (var col in row)
            {
                if (
                    !columns.Add(col.Key)
                    || !schema.TryGetValue(col.Key, out var fieldObject)
                    || (col.Value == null && !Equals(RequireObjectElement(fieldObject, col.Key)["nullable"], true))
                )
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Invalid H template column '{col.Key}'."
                    );
            }
            if (!columns.SetEquals(schema.Keys))
                throw new CrowdContractException(ViolationContractDiverged, "Incomplete H template row declaration.");
        }

        private static void ValidateLowerBoundMutation(
            string id,
            Dictionary<string, object> mutation,
            Dictionary<string, object> endpoint,
            string target,
            string field
        )
        {
            var metric = RequireString(mutation, "metric");
            var isOccupancy = metric == "dest_fge1_occupancy";
            var min = RequireObject(endpoint, "minimum");
            var threshold = RequireObject(mutation, "threshold");
            var summary = RequireObject(endpoint, "summary_value");
            if (
                (!isOccupancy && metric != "orca_sustained_violation_ratio")
                || RequireString(mutation, "position") != "below"
                || RequireString(mutation, "op") != "=="
                || RequireString(mutation, "unit") != (isOccupancy ? "ms" : "ratio")
                || RequireString(endpoint, "unit") != RequireString(mutation, "unit")
                || target != (isOccupancy ? "raw_json.interval" : "raw_json.frame")
                || field != (isOccupancy ? "hz" : "contact_begin_step")
                || RequireInt64(mutation, "mutated_value") != -1
                || RequireInt64(min, "num") != 0
                || RequireInt64(min, "den") != 1
                || !SameFixtureValue(threshold, min)
                || !SameFixtureValue(summary, RequireObject(mutation, "value"))
                || RequireInt64(summary, "num") != -1
                || RequireInt64(summary, "den") != 1000000
                || RequireString(endpoint, "summary_field") != "raw_json.summary.values"
                || RequireString(endpoint, "expected_stop_stage") != "candidate"
                || RequireString(endpoint, "expected_violation") != "RAW_SUMMARY"
                || RequireString(endpoint, "summary_reason") != (isOccupancy ? "negative_ms" : "negative_ratio")
                || RequireString(endpoint, "raw_reason") != (isOccupancy ? "nonpositive_frequency" : "negative_step")
            )
                throw new CrowdContractException(ViolationContractDiverged, $"Invalid lower-bound rule for '{id}'.");
        }

        private static void ValidateInputs(
            Dictionary<string, object> root,
            Dictionary<string, object> row,
            GateCaseContract item,
            Dictionary<string, string> stops
        )
        {
            var input = RequireObject(row, "scenario_spec");
            var id = item.CaseId;
            var rawStreamSchemas = RequireObject(root, "raw_stream_schemas");
            var artifactSchemas = RequireObject(root, "artifact_schemas");
            bool HasStream(string name) => Array.IndexOf(item.RequiredRawStreams, name) >= 0;
            if (
                (HasStream("interval") && (!HasStream("job_edge") || !HasStream("clock_anchor")))
                || (HasStream("gc") && (!HasStream("thread_total") || !HasStream("profiler_sample")))
                || (RequireString(row, "group") == "W0_4c" && !HasStream("geometry"))
            )
                throw new CrowdContractException(ViolationContractDiverged, $"Incomplete observations for '{id}'.");

            foreach (var rs in item.RequiredRawStreams)
            {
                if (!rawStreamSchemas.ContainsKey(rs))
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Case '{id}' requires unfrozen raw stream '{rs}'."
                    );
            }
            foreach (var ev in item.EvidenceTypes)
            {
                if (!artifactSchemas.ContainsKey(ev))
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Case '{id}' requires unfrozen evidence_type '{ev}'."
                    );
            }
            var window = RequireObject(RequireObject(root, "windows"), RequireString(row, "window_id"));
            RequireObject(RequireObject(root, "quality_profiles"), RequireString(row, "quality_profile"));
            RequireObject(RequireObject(root, "terrain_specs"), RequireString(input, "terrain_spec_ref"));
            RequireObject(row, "conditional_inputs");
            RequireObject(row, "units");
            foreach (var pair in RequireObject(row, "cpu_limits"))
            {
                var limit = RequireObjectElement(pair.Value, pair.Key);
                ParseOperator(RequireString(limit, "op"));
                RequireString(limit, "unit");
                var value = RequireObject(limit, "value");
                RequireInt64(value, "num");
                if (RequireInt64(value, "den") <= 0)
                    throw new CrowdContractException(ViolationContractDiverged, id);
            }
            foreach (var deadline in item.DeadlineIds)
                RequireObject(RequireObject(root, "deadlines"), deadline);
            foreach (var frame in item.FireFrames)
            {
                var end = RequireInt64(window, window.ContainsKey("tail_end") ? "tail_end" : "steady_end");
                if (frame < 1 || frame > end)
                    throw new CrowdContractException("WINDOW", id);
            }
            foreach (var raw in RequireArray(row, "known_negatives"))
            {
                var probe = RequireObjectElement(raw, id);
                var stage = RequireString(probe, "expected_stop_stage");
                if (stops[RequireString(probe, "id")] != stage || Array.IndexOf(item.Stages, stage) < 0)
                    throw new CrowdContractException(ViolationCaseSet, id);
            }
            var trials = RequireObject(input, "trial_seed_map");
            var seeds = new HashSet<long>();
            foreach (var stage in item.Stages)
            {
                if (stage == "review" || stage == "land")
                    continue;
                var expected = RequireObject(
                    RequireObject(RequireObject(root, "fixed_clock"), "trial_seed_schedule"),
                    stage
                );
                var actual = RequireObject(trials, stage);
                if (actual.Count != expected.Count)
                    throw new CrowdContractException("TRIAL_SET", id);
                foreach (var trial in expected)
                {
                    var list = RequireArray(actual, trial.Key);
                    var required = RequireArrayElement(trial.Value, id);
                    if (list.Count != required.Count)
                        throw new CrowdContractException("TRIAL_SET", id);
                    for (var j = 0; j < list.Count; j++)
                    {
                        if (list[j] is not long seed || !list[j].Equals(required[j]))
                            throw new CrowdContractException("TRIAL_SET", id);
                        seeds.Add(seed);
                    }
                }
            }
            if (seeds.Count == 0 || seeds.Count != RequireArray(input, "seed_set").Count)
                throw new CrowdContractException("TRIAL_SET", id);
            foreach (var seed in seeds)
            {
                var key = seed.ToString(CultureInfo.InvariantCulture);
                var population = RequireObject(
                    RequireObject(root, "populations"),
                    RequireString(RequireObject(input, "population_by_seed"), key)
                );
                var initial = RequireString(RequireObject(input, "initial_state_sha256_by_seed"), key);
                if (
                    !RequireArray(input, "seed_set").Contains(seed)
                    || !IsLowercaseHex64(initial)
                    || (seed == SeedPrimary && initial != item.InitialStateSha256)
                    || !IsLowercaseHex64(RequireString(RequireObject(input, "shared_input_sha256_by_seed"), key))
                    || RequireArray(population, "agents").Count != item.TotalAgents
                    || RequireArray(population, "goals").Count != RequireInt64(row, "goals")
                )
                    throw new CrowdContractException(ViolationContractDiverged, id);
            }
        }

        private static GateCaseContract ParseCase(
            Dictionary<string, object> obj,
            Dictionary<string, string> negCatalogMap,
            HashSet<string> referencedNegIds
        )
        {
            var caseId = RequireString(obj, "case_id");
            var tokens = caseId.Split('.');
            if (tokens.Length != CaseIdTokenCount)
            {
                throw new CrowdContractException(
                    ViolationCaseSet,
                    $"case_id '{caseId}' must have exactly {CaseIdTokenCount} tokens."
                );
            }

            var initialSha = RequireString(obj, "initial_state_sha256");
            if (!IsLowercaseHex64(initialSha))
            {
                throw new CrowdContractException(
                    ViolationContractDiverged,
                    $"case_id '{caseId}' has invalid initial_state_sha256 '{initialSha}'."
                );
            }

            var agentsObj = RequireObject(obj, "agents");
            var g = (int)RequireInt64(agentsObj, "ground");
            var s = (int)RequireInt64(agentsObj, "surface");
            var a = (int)RequireInt64(agentsObj, "air");

            var cmpArr = RequireArray(obj, "comparisons");
            var edges = new GateComparisonEdge[cmpArr.Count];
            for (var i = 0; i < cmpArr.Count; i++)
            {
                var cObj = RequireObjectElement(cmpArr[i], "comparisons");
                var ratObj = RequireObject(cObj, "value");
                edges[i] = new GateComparisonEdge(
                    RequireString(cObj, "baseline_case_id"),
                    RequireString(cObj, "kind"),
                    ParseOperator(RequireString(cObj, "op")),
                    new GateRational(RequireInt64(ratObj, "num"), RequireInt64(ratObj, "den")),
                    RequireString(cObj, "metric"),
                    RequireString(cObj, "unit"),
                    RequireString(cObj, "window"),
                    RequireString(cObj, "zero_denominator"),
                    cObj["same_process"] is bool same
                        ? same
                        : throw new CrowdContractException(ViolationCaseSet, caseId)
                );
            }

            var scenarioObj = RequireObject(obj, "scenario_spec");
            var fireFramesArr = RequireArray(scenarioObj, "fire_frames");
            var fireFrames = new int[fireFramesArr.Count];
            for (var i = 0; i < fireFramesArr.Count; i++)
            {
                if (fireFramesArr[i] is not long fNum)
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"case_id '{caseId}' fire_frames must contain integers."
                    );
                }

                fireFrames[i] = (int)fNum;
            }

            var knArr = RequireArray(obj, "known_negatives");
            if (knArr.Count == 0)
            {
                throw new CrowdContractException(
                    ViolationContractDiverged,
                    $"case_id '{caseId}' must define at least one known_negatives entry."
                );
            }

            var knIds = new string[knArr.Count];
            for (var i = 0; i < knArr.Count; i++)
            {
                var knObj = RequireObjectElement(knArr[i], "known_negatives");
                var knId = RequireString(knObj, "id");
                var knViol = RequireString(knObj, "expected_violation");
                if (
                    !negCatalogMap.TryGetValue(knId, out var catViol)
                    || !string.Equals(catViol, knViol, StringComparison.Ordinal)
                )
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"case_id '{caseId}' known_negative '{knId}' does not match negative_catalog."
                    );
                }

                knIds[i] = knId;
                referencedNegIds.Add(knId);
            }

            return new GateCaseContract(
                obj,
                caseId,
                RequireString(obj, "group"),
                RequireString(obj, "terrain"),
                RequireString(obj, "extent_token"),
                RequireString(obj, "cell_token"),
                RequireString(obj, "tier_token"),
                g,
                s,
                a,
                (int)RequireInt64(obj, "goals"),
                ParseDensity(RequireString(obj, "density")),
                RequireString(obj, "switch_low_altitude"),
                RequireString(obj, "avoidance_mode"),
                RequireString(obj, "event"),
                RequireString(obj, "control_kind"),
                RequireString(obj, "window_id"),
                OptionalString(obj, "deadline_id"),
                ToStringArray(RequireArray(obj, "deadline_ids"), "deadline_ids"),
                ParseClockKind(RequireString(obj, "clock_kind")),
                OptionalString(obj, "memory_tier_ref"),
                RequireString(obj, "quality_profile"),
                RequireString(obj, "test_full_name"),
                initialSha,
                OptionalString(obj, "official_counterpart_case_id"),
                fireFrames,
                ToStringArray(RequireArray(obj, "alias_refs"), "alias_refs"),
                edges,
                ToStringArray(RequireArray(obj, "required_raw_streams"), "required_raw_streams"),
                ToStringArray(RequireArray(obj, "evidence_types"), "evidence_types"),
                ToStringArray(RequireArray(obj, "stages"), "stages"),
                ToStringArray(RequireArray(obj, "mandatory_invariants"), "mandatory_invariants"),
                knIds
            );
        }

        private static bool IsLowercaseHex64(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 64)
            {
                return false;
            }

            for (var i = 0; i < 64; i++)
            {
                var ch = value[i];
                var isDigit = ch >= '0' && ch <= '9';
                var isHex = ch >= 'a' && ch <= 'f';
                if (!isDigit && !isHex)
                {
                    return false;
                }
            }

            return true;
        }

        private static GateComparisonOperator ParseOperator(string op) =>
            op switch
            {
                "<" => GateComparisonOperator.LessThan,
                "<=" => GateComparisonOperator.LessThanOrEqual,
                "==" => GateComparisonOperator.Equal,
                ">=" => GateComparisonOperator.GreaterThanOrEqual,
                ">" => GateComparisonOperator.GreaterThan,
                _ => throw new CrowdContractException(ViolationContractDiverged, $"Unknown operator '{op}'."),
            };

        private static GateDensityProfile ParseDensity(string density) =>
            density switch
            {
                "normal" => GateDensityProfile.Normal,
                "dense" => GateDensityProfile.Dense,
                "wide" => GateDensityProfile.WideDispersion,
                "legacy_dense" => GateDensityProfile.LegacyDense,
                "na" => GateDensityProfile.NotApplicable,
                _ => throw new CrowdContractException(ViolationContractDiverged, $"Unknown density '{density}'."),
            };

        private static GateClockKind ParseClockKind(string clockKind) =>
            clockKind switch
            {
                "outer_wall" => GateClockKind.OuterWallClock,
                "fixed_step" => GateClockKind.FixedStepClock,
                "dual_clock" => GateClockKind.DualClock,
                "editmode_profiler" => GateClockKind.EditModeProfiler,
                _ => throw new CrowdContractException(ViolationContractDiverged, $"Unknown clock_kind '{clockKind}'."),
            };

        private static Dictionary<string, object> RequireObject(Dictionary<string, object> parent, string key)
        {
            if (!parent.TryGetValue(key, out var val) || val is not Dictionary<string, object> dict)
            {
                throw new CrowdContractException(ViolationContractDiverged, $"Missing object key '{key}'.");
            }

            return dict;
        }

        private static Dictionary<string, object> RequireObjectElement(object val, string context)
        {
            if (val is not Dictionary<string, object> dict)
            {
                throw new CrowdContractException(ViolationContractDiverged, $"Expected object element in '{context}'.");
            }

            return dict;
        }

        private static List<object> RequireArray(Dictionary<string, object> parent, string key)
        {
            if (!parent.TryGetValue(key, out var val) || val is not List<object> list)
            {
                throw new CrowdContractException(ViolationContractDiverged, $"Missing array key '{key}'.");
            }

            return list;
        }

        private static List<object> RequireArrayElement(object val, string context)
        {
            if (val is not List<object> list)
            {
                throw new CrowdContractException(ViolationContractDiverged, $"Expected array element in '{context}'.");
            }

            return list;
        }

        private static string RequireString(Dictionary<string, object> parent, string key)
        {
            if (!parent.TryGetValue(key, out var val) || val is not string s)
            {
                throw new CrowdContractException(ViolationContractDiverged, $"Missing string key '{key}'.");
            }

            return s;
        }

        private static string OptionalString(Dictionary<string, object> parent, string key)
        {
            if (!parent.TryGetValue(key, out var val) || val == null)
            {
                return string.Empty;
            }

            if (val is not string s)
            {
                throw new CrowdContractException(ViolationContractDiverged, $"Key '{key}' must be string or null.");
            }

            return s;
        }

        private static string RequireStringElement(object val, string context)
        {
            if (val is not string s)
            {
                throw new CrowdContractException(ViolationContractDiverged, $"Expected string element in '{context}'.");
            }

            return s;
        }

        private static long RequireInt64(Dictionary<string, object> parent, string key)
        {
            if (!parent.TryGetValue(key, out var val) || val is not long num)
            {
                throw new CrowdContractException(ViolationContractDiverged, $"Missing exact integer key '{key}'.");
            }

            return num;
        }

        private static string[] ToStringArray(List<object> arr, string context)
        {
            var result = new string[arr.Count];
            for (var i = 0; i < arr.Count; i++)
            {
                result[i] = RequireStringElement(arr[i], context);
            }

            return result;
        }

        // Strict recursive-descent JSON reader that rejects duplicate keys, floats, and trailing tokens.
        private sealed class StrictJsonReader
        {
            private readonly string _text;
            private int _pos;

            private StrictJsonReader(string text)
            {
                _text = text;
                _pos = 0;
            }

            public static Dictionary<string, object> ParseObject(string text)
            {
                var reader = new StrictJsonReader(text);
                reader.SkipWhitespace();
                var obj = reader.ReadObject();
                reader.SkipWhitespace();
                if (reader._pos != reader._text.Length)
                {
                    throw new CrowdContractException(ViolationContractDiverged, "Trailing tokens after JSON root.");
                }

                return obj;
            }

            private object ReadValue()
            {
                SkipWhitespace();
                if (_pos >= _text.Length)
                {
                    throw new CrowdContractException(ViolationContractDiverged, "Unexpected end of JSON input.");
                }

                var ch = _text[_pos];
                return ch switch
                {
                    '{' => ReadObject(),
                    '[' => ReadArray(),
                    '"' => ReadString(),
                    't' => ReadLiteral("true", true),
                    'f' => ReadLiteral("false", false),
                    'n' => ReadLiteral("null", null),
                    '-' or >= '0' and <= '9' => ReadInt64(),
                    _ => throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Unexpected JSON character '{ch}' at offset {_pos}."
                    ),
                };
            }

            private Dictionary<string, object> ReadObject()
            {
                Expect('{');
                SkipWhitespace();
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                if (Peek('}'))
                {
                    _pos++;
                    return dict;
                }

                while (true)
                {
                    SkipWhitespace();
                    var key = ReadString();
                    if (dict.ContainsKey(key))
                    {
                        throw new CrowdContractException(
                            ViolationContractDiverged,
                            $"Duplicate JSON key '{key}' detected."
                        );
                    }

                    SkipWhitespace();
                    Expect(':');
                    var value = ReadValue();
                    dict.Add(key, value);
                    SkipWhitespace();
                    if (Peek(','))
                    {
                        _pos++;
                        continue;
                    }

                    Expect('}');
                    return dict;
                }
            }

            private List<object> ReadArray()
            {
                Expect('[');
                SkipWhitespace();
                var list = new List<object>();
                if (Peek(']'))
                {
                    _pos++;
                    return list;
                }

                while (true)
                {
                    list.Add(ReadValue());
                    SkipWhitespace();
                    if (Peek(','))
                    {
                        _pos++;
                        continue;
                    }

                    Expect(']');
                    return list;
                }
            }

            private string ReadString()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (_pos < _text.Length)
                {
                    var ch = _text[_pos++];
                    if (ch < ' ')
                        throw new CrowdContractException(ViolationContractDiverged, "Unescaped control character.");
                    if (ch == '"')
                    {
                        return sb.ToString();
                    }

                    if (ch == '\\')
                    {
                        if (_pos >= _text.Length)
                        {
                            throw new CrowdContractException(
                                ViolationContractDiverged,
                                "Unterminated escape sequence."
                            );
                        }

                        var esc = _text[_pos++];
                        switch (esc)
                        {
                            case '"':
                            case '\\':
                            case '/':
                                sb.Append(esc);
                                break;
                            case 'b':
                                sb.Append('\b');
                                break;
                            case 'f':
                                sb.Append('\f');
                                break;
                            case 'n':
                                sb.Append('\n');
                                break;
                            case 'r':
                                sb.Append('\r');
                                break;
                            case 't':
                                sb.Append('\t');
                                break;
                            case 'u':
                                if (_pos + 4 > _text.Length)
                                {
                                    throw new CrowdContractException(
                                        ViolationContractDiverged,
                                        "Incomplete unicode escape."
                                    );
                                }

                                var hex = _text.Substring(_pos, 4);
                                _pos += 4;
                                sb.Append(
                                    (char)ushort.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                                );
                                break;
                            default:
                                throw new CrowdContractException(
                                    ViolationContractDiverged,
                                    $"Invalid JSON escape '\\{esc}'."
                                );
                        }
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }

                throw new CrowdContractException(ViolationContractDiverged, "Unterminated JSON string.");
            }

            private long ReadInt64()
            {
                var start = _pos;
                if (_text[_pos] == '-')
                {
                    _pos++;
                }

                if (
                    _pos >= _text.Length
                    || (_text[_pos] == '0' && _pos + 1 < _text.Length && char.IsDigit(_text[_pos + 1]))
                )
                    throw new CrowdContractException(ViolationContractDiverged, "Invalid integer.");
                while (_pos < _text.Length && _text[_pos] >= '0' && _text[_pos] <= '9')
                {
                    _pos++;
                }

                if (_pos < _text.Length && (_text[_pos] == '.' || _text[_pos] == 'e' || _text[_pos] == 'E'))
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Non-integer float literal is forbidden in frozen contract at offset {start}."
                    );
                }

                var slice = _text.Substring(start, _pos - start);
                if (!long.TryParse(slice, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val))
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Invalid Int64 literal '{slice}' at offset {start}."
                    );
                }

                return val;
            }

            private object ReadLiteral(string literal, object value)
            {
                if (
                    _pos + literal.Length > _text.Length
                    || !string.Equals(_text.Substring(_pos, literal.Length), literal, StringComparison.Ordinal)
                )
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Expected '{literal}' at offset {_pos}."
                    );
                }

                _pos += literal.Length;
                return value;
            }

            private void SkipWhitespace()
            {
                while (_pos < _text.Length)
                {
                    var ch = _text[_pos];
                    if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n')
                    {
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            private bool Peek(char expected) => _pos < _text.Length && _text[_pos] == expected;

            private void Expect(char expected)
            {
                if (_pos >= _text.Length || _text[_pos] != expected)
                {
                    throw new CrowdContractException(
                        ViolationContractDiverged,
                        $"Expected '{expected}' at offset {_pos}."
                    );
                }

                _pos++;
            }
        }
    }
}
