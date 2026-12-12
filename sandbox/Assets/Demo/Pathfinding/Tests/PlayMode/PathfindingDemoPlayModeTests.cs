using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.Crowd;
using UnityKits.Sandbox.DemoCommon;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace UnityKits.Sandbox.PathfindingDemo.Tests.PlayMode
{
    public sealed class PathfindingDemoPlayModeTests
    {
        private const string DemoScenePath = DemoSceneCatalog.PathfindingScenePath;
        private const float FixedSimStep = 0.05f;
        private const int MaxSimulationSteps = 700;
        private const int MinGradeSeparatedInterchangeCount = 3;
        private const float WallClimbMinY = 1.0f;
        private const float WallClimbMaxY = 4.0f;
        private const float WallClimbZBand = 2.0f;
        private const float WallMaxHorizontalNormalY = 0.5f;
        private const float DeckLowerElevationTolerance = 0.35f;
        private const float DeckUpperElevationTolerance = 1.05f;
        private const float WestArchDeckMinY = PathfindingDemoConstants.WestArchDeckTopY - DeckLowerElevationTolerance;
        private const float WestArchDeckMaxY = PathfindingDemoConstants.WestArchDeckTopY + DeckUpperElevationTolerance;
        private const float EastArchDeckMinY = PathfindingDemoConstants.EastArchDeckTopY - DeckLowerElevationTolerance;
        private const float EastArchDeckMaxY = PathfindingDemoConstants.EastArchDeckTopY + DeckUpperElevationTolerance;
        private const float HighBridgeDeckMinY =
            PathfindingDemoConstants.HighSkybridgeDeckTopY - DeckLowerElevationTolerance;
        private const float HighBridgeDeckMaxY =
            PathfindingDemoConstants.HighSkybridgeDeckTopY + DeckUpperElevationTolerance;
        private const float BridgeUnderpassMaxY = PathfindingDemoConstants.HighSkybridgeUnderpassClearanceY * 0.5f;
        private const float LowerFloorGoalY =
            PathfindingDemoConstants.LowerFloorTopY + PathfindingDemoConstants.RaycastGoalOffset;
        private const float WestArchGoalY =
            PathfindingDemoConstants.WestArchDeckTopY + PathfindingDemoConstants.RaycastGoalOffset;
        private const float EastArchGoalY =
            PathfindingDemoConstants.EastArchDeckTopY + PathfindingDemoConstants.RaycastGoalOffset;
        private const float HighBridgeGoalY =
            PathfindingDemoConstants.HighSkybridgeDeckTopY + PathfindingDemoConstants.RaycastGoalOffset;
        private const float ArchDeckApproachOffsetX = 7.5f;
        private const float ArchUnderpassSouthOffsetZ = 8.25f;
        private const float EastArchUnderpassNorthOffsetZ = 6.75f;
        private const float HighBridgeWestApproachOffsetX = 10.5f;
        private const float HighBridgeEastApproachOffsetX = 9.0f;
        private const float EastViaductMinX = 26.0f;
        private const float EastInnerRampMidY = 2.625f;
        private const float EastInnerRampZ = 6.0f;
        private const float FrontWallMidY = 2.25f;
        private const float MidAirGoalY = 9.5f;
        private const float PathSampleStepMeters = 0.5f;

        private static readonly Vector3 _eastInnerRampGoal = new Vector3(
            PathfindingDemoConstants.EastArchBeamCenter.x,
            EastInnerRampMidY,
            EastInnerRampZ
        );
        private static readonly Vector3 _midAirGoal = new Vector3(0.0f, MidAirGoalY, 0.0f);

        [Test]
        public void DemoSceneCatalog_RegistersPathfindingDemoAndBuildScene()
        {
            Assert.That(
                DemoSceneCatalog.Demos.Any(d => d.SceneName == DemoSceneCatalog.PathfindingSceneName),
                Is.True,
                "Pathfinding demo must be listed in DemoSceneCatalog.Demos."
            );
            Assert.That(
                DemoSceneCatalog.BuildScenePaths.Contains(DemoSceneCatalog.PathfindingScenePath),
                Is.True,
                "Pathfinding demo scene must be included in BuildScenePaths."
            );
        }

        [UnityTest]
        public IEnumerator DemoScene_LargeMapDimensionsAndProBuilderMeshes_MeetRequirements()
        {
            yield return LoadDemoScene();

            var terrainRoot = GameObject.Find("TerrainRoot");
            Assert.That(terrainRoot, Is.Not.Null, "TerrainRoot must exist in demo scene.");

            var terrainRenderers = terrainRoot.GetComponentsInChildren<MeshRenderer>(includeInactive: false);
            Assert.That(
                terrainRenderers.Length,
                Is.GreaterThanOrEqualTo(15),
                "Terrain objects must be present under TerrainRoot."
            );
            foreach (var r in terrainRenderers)
            {
                Assert.That(
                    r.GetComponent<ProBuilderMesh>(),
                    Is.Not.Null,
                    $"Every terrain MeshRenderer ('{r.name}') must retain a ProBuilderMesh component."
                );
            }

            var pbMeshes = terrainRoot.GetComponentsInChildren<ProBuilderMesh>(includeInactive: false);
            Assert.That(
                pbMeshes.Length,
                Is.GreaterThanOrEqualTo(15),
                "Terrain objects must retain ProBuilderMesh components for Editor editing."
            );

            var hasBounds = false;
            var combinedBounds = new Bounds();
            foreach (var pb in pbMeshes)
            {
#if UNITY_EDITOR
                Assert.That(pb.gameObject.isStatic, Is.True, $"Terrain '{pb.name}' must be marked static.");
#endif
                var col = pb.GetComponent<Collider>();
                Assert.That(col, Is.Not.Null, $"Terrain '{pb.name}' must have a Collider.");
                Assert.That(
                    col is MeshCollider { convex: true },
                    Is.True,
                    $"Terrain '{pb.name}' must have a convex MeshCollider for volume baking."
                );
                if (!hasBounds)
                {
                    combinedBounds = col.bounds;
                    hasBounds = true;
                }
                else
                {
                    combinedBounds.Encapsulate(col.bounds);
                }
            }

            Assert.That(hasBounds, Is.True);
            Assert.That(
                combinedBounds.size.x,
                Is.GreaterThanOrEqualTo(PathfindingDemoConstants.MinRequiredTerrainWidthX),
                $"Terrain X width ({combinedBounds.size.x:F2}m) must be >= {PathfindingDemoConstants.MinRequiredTerrainWidthX:F1}m."
            );
            Assert.That(
                combinedBounds.size.z,
                Is.GreaterThanOrEqualTo(PathfindingDemoConstants.MinRequiredTerrainDepthZ),
                $"Terrain Z depth ({combinedBounds.size.z:F2}m) must be >= {PathfindingDemoConstants.MinRequiredTerrainDepthZ:F1}m."
            );

            var legacyArea =
                PathfindingDemoConstants.LegacyTerrainWidthX * PathfindingDemoConstants.LegacyTerrainDepthZ;
            var actualArea = combinedBounds.size.x * combinedBounds.size.z;
            var areaRatio = actualArea / legacyArea;
            Assert.That(
                areaRatio,
                Is.GreaterThanOrEqualTo(4.0f),
                $"Terrain footprint area ratio ({areaRatio:F2}x) must be >= 4.0x."
            );

            TestContext.WriteLine(
                $"[PathfindingDemoMetrics] TerrainBounds=({combinedBounds.size.x:F2}m x {combinedBounds.size.z:F2}m), Area={actualArea:F1}m2, Ratio={areaRatio:F2}x, ProBuilderMeshes={pbMeshes.Length}"
            );

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_OverpassOverAndUnderRoutes_BothPassableAndCrowdReaches()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            Assert.That(controller, Is.Not.Null);
            Assert.That(
                PathfindingDemoConstants.GradeSeparatedInterchangeCount,
                Is.GreaterThanOrEqualTo(3),
                "Stage must define at least 3 grade-separated interchanges."
            );

            var groundProfile = PathfindingDemoConstants.CreateGroundProfile();
            var verifiedInterchangeCount = 0;

            AssertInterchangeOverAndUnderPassable(
                controller,
                in groundProfile,
                "WestArchOverpass",
                PathfindingDemoConstants.WestArchBeamCenter,
                PathfindingDemoConstants.WestArchBeamSize,
                new Vector3(
                    PathfindingDemoConstants.CandidateSkybridgeViaWestDeck.x,
                    WestArchGoalY,
                    PathfindingDemoConstants.WestArchBeamCenter.z
                ),
                new Vector3(
                    PathfindingDemoConstants.WestArchBeamCenter.x + ArchDeckApproachOffsetX,
                    WestArchGoalY,
                    PathfindingDemoConstants.WestArchBeamCenter.z
                ),
                WestArchDeckMinY,
                WestArchDeckMaxY,
                new Vector3(
                    PathfindingDemoConstants.WestArchBeamCenter.x,
                    LowerFloorGoalY,
                    PathfindingDemoConstants.WestArchBeamCenter.z - ArchUnderpassSouthOffsetZ
                ),
                new Vector3(PathfindingDemoConstants.WestArchBeamCenter.x, LowerFloorGoalY, 0.0f)
            );
            verifiedInterchangeCount++;

            AssertInterchangeOverAndUnderPassable(
                controller,
                in groundProfile,
                "HighSkybridge",
                PathfindingDemoConstants.HighSkybridgeCenter,
                PathfindingDemoConstants.HighSkybridgeSize,
                new Vector3(
                    PathfindingDemoConstants.HighSkybridgeCenter.x - HighBridgeWestApproachOffsetX,
                    HighBridgeGoalY,
                    PathfindingDemoConstants.HighSkybridgeCenter.z
                ),
                new Vector3(
                    PathfindingDemoConstants.HighSkybridgeCenter.x + HighBridgeEastApproachOffsetX,
                    HighBridgeGoalY,
                    PathfindingDemoConstants.HighSkybridgeCenter.z
                ),
                HighBridgeDeckMinY,
                HighBridgeDeckMaxY,
                new Vector3(PathfindingDemoConstants.HighSkybridgeCenter.x, LowerFloorGoalY, 0.0f),
                new Vector3(
                    PathfindingDemoConstants.HighSkybridgeCenter.x,
                    LowerFloorGoalY,
                    PathfindingDemoConstants.DefaultGoalPosition.z
                )
            );
            verifiedInterchangeCount++;

            AssertInterchangeOverAndUnderPassable(
                controller,
                in groundProfile,
                "EastArchOverpass",
                PathfindingDemoConstants.EastArchBeamCenter,
                PathfindingDemoConstants.EastArchBeamSize,
                new Vector3(
                    PathfindingDemoConstants.EastArchBeamCenter.x - ArchDeckApproachOffsetX,
                    EastArchGoalY,
                    PathfindingDemoConstants.EastArchBeamCenter.z
                ),
                new Vector3(
                    PathfindingDemoConstants.CandidateEastViaViaduct.x,
                    EastArchGoalY,
                    PathfindingDemoConstants.EastArchBeamCenter.z
                ),
                EastArchDeckMinY,
                EastArchDeckMaxY,
                new Vector3(
                    PathfindingDemoConstants.EastArchBeamCenter.x,
                    LowerFloorGoalY,
                    PathfindingDemoConstants.EastArchBeamCenter.z - ArchUnderpassSouthOffsetZ
                ),
                new Vector3(
                    PathfindingDemoConstants.EastArchBeamCenter.x,
                    LowerFloorGoalY,
                    PathfindingDemoConstants.EastArchBeamCenter.z + EastArchUnderpassNorthOffsetZ
                )
            );
            verifiedInterchangeCount++;

            Assert.That(
                verifiedInterchangeCount,
                Is.GreaterThanOrEqualTo(MinGradeSeparatedInterchangeCount),
                "At least 3 grade-separated interchanges must be verified on the live scene."
            );
            Assert.That(
                verifiedInterchangeCount,
                Is.EqualTo(PathfindingDemoConstants.GradeSeparatedInterchangeCount),
                "Verified grade-separated interchange count must match PathfindingDemoConstants.GradeSeparatedInterchangeCount."
            );

            var bridgeMinX =
                PathfindingDemoConstants.HighSkybridgeCenter.x - PathfindingDemoConstants.HighSkybridgeSize.x * 0.5f;
            var bridgeMaxX =
                PathfindingDemoConstants.HighSkybridgeCenter.x + PathfindingDemoConstants.HighSkybridgeSize.x * 0.5f;
            var bridgeMinZ =
                PathfindingDemoConstants.HighSkybridgeCenter.z - PathfindingDemoConstants.HighSkybridgeSize.z * 0.5f;
            var bridgeMaxZ =
                PathfindingDemoConstants.HighSkybridgeCenter.z + PathfindingDemoConstants.HighSkybridgeSize.z * 0.5f;

            var underGoal = new Vector3(
                PathfindingDemoConstants.HighSkybridgeCenter.x,
                LowerFloorGoalY,
                PathfindingDemoConstants.DefaultGoalPosition.z
            );
            Assert.That(controller.SetGoalWorld(underGoal), Is.True, "Underpass goal must be reachable by all modes.");
            var groundPassedUnderBridge = false;
            var requiredArrivals = PathfindingDemoConstants.AgentsPerMode / 2;
            var groundPosScratch = new List<Vector3>(PathfindingDemoConstants.AgentsPerMode);
            for (var step = 0; step < MaxSimulationSteps; step++)
            {
                controller.StepSimulation(FixedSimStep);
                if (!groundPassedUnderBridge)
                {
                    controller.CopyAgentPositions(LocomotionMode.Ground, groundPosScratch);
                    for (var i = 0; i < groundPosScratch.Count; i++)
                    {
                        var p = groundPosScratch[i];
                        if (
                            p.x >= bridgeMinX
                            && p.x <= bridgeMaxX
                            && p.z >= bridgeMinZ
                            && p.z <= bridgeMaxZ
                            && p.y <= BridgeUnderpassMaxY
                        )
                        {
                            groundPassedUnderBridge = true;
                            break;
                        }
                    }
                }

                if (groundPassedUnderBridge && controller.CountArrived(LocomotionMode.Ground) >= requiredArrivals)
                {
                    break;
                }
            }

            Assert.That(groundPassedUnderBridge, Is.True, "Ground crowd must actually pass underneath HighSkybridge.");
            Assert.That(
                controller.CountArrived(LocomotionMode.Ground),
                Is.GreaterThanOrEqualTo(requiredArrivals),
                "Ground crowd must reach the underpass destination."
            );

            controller.RestartMode(LocomotionMode.Ground);
            var overDeckGoal = PathfindingDemoConstants.CandidateSkybridgeViaHighBridge;
            Assert.That(controller.SetGoalWorld(overDeckGoal), Is.True, "HighSkybridge deck goal must be reachable.");
            var groundCrossedOverBridge = false;
            for (var step = 0; step < MaxSimulationSteps; step++)
            {
                controller.StepSimulation(FixedSimStep);
                if (!groundCrossedOverBridge)
                {
                    controller.CopyAgentPositions(LocomotionMode.Ground, groundPosScratch);
                    for (var i = 0; i < groundPosScratch.Count; i++)
                    {
                        var p = groundPosScratch[i];
                        if (
                            p.x >= bridgeMinX
                            && p.x <= bridgeMaxX
                            && p.z >= bridgeMinZ
                            && p.z <= bridgeMaxZ
                            && p.y >= HighBridgeDeckMinY
                            && p.y <= HighBridgeDeckMaxY
                        )
                        {
                            groundCrossedOverBridge = true;
                            break;
                        }
                    }
                }

                if (groundCrossedOverBridge && controller.CountArrived(LocomotionMode.Ground) >= requiredArrivals)
                {
                    break;
                }
            }

            Assert.That(
                groundCrossedOverBridge,
                Is.True,
                "Ground crowd must actually traverse OVER HighSkybridge deck."
            );
            Assert.That(
                controller.CountArrived(LocomotionMode.Ground),
                Is.GreaterThanOrEqualTo(requiredArrivals),
                "Ground crowd must reach the HighSkybridge deck destination."
            );

            LogAssert.NoUnexpectedReceived();
        }

        private static void AssertInterchangeOverAndUnderPassable(
            PathfindingDemoController controller,
            in AgentProfile groundProfile,
            string interchangeName,
            Vector3 deckCenter,
            Vector3 deckSize,
            Vector3 overStart,
            Vector3 overGoal,
            float overMinY,
            float overMaxY,
            Vector3 underStart,
            Vector3 underGoal
        )
        {
            var minX = deckCenter.x - deckSize.x * 0.5f;
            var maxX = deckCenter.x + deckSize.x * 0.5f;
            var minZ = deckCenter.z - deckSize.z * 0.5f;
            var maxZ = deckCenter.z + deckSize.z * 0.5f;

            var overPath = new List<Vector3>(64);
            var overStatus = controller.TryFindPathImmediate(overStart, overGoal, in groundProfile, overPath);
            Assert.That(overStatus, Is.EqualTo(PathStatus.Complete), $"{interchangeName} OVER path must be complete.");
            Assert.That(
                PathContainsSampleInBox(overPath, minX, maxX, overMinY, overMaxY, minZ, maxZ),
                Is.True,
                $"{interchangeName} OVER path must cross deck at upper elevation [{overMinY:F2}, {overMaxY:F2}]."
            );

            var underPath = new List<Vector3>(64);
            var underStatus = controller.TryFindPathImmediate(underStart, underGoal, in groundProfile, underPath);
            Assert.That(
                underStatus,
                Is.EqualTo(PathStatus.Complete),
                $"{interchangeName} UNDER path must be complete."
            );
            Assert.That(
                PathContainsSampleInBox(
                    underPath,
                    minX,
                    maxX,
                    PathfindingDemoConstants.LowerFloorTopY,
                    BridgeUnderpassMaxY,
                    minZ,
                    maxZ
                ),
                Is.True,
                $"{interchangeName} UNDER path must pass beneath deck within underpass clearance."
            );
        }

        [UnityTest]
        public IEnumerator DemoScene_MultipleCandidateRoutes_AllReachableDistinctAndShortestMatchesSelected()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            Assert.That(controller, Is.Not.Null);

            var displayModel = controller.RouteDisplayModel;
            Assert.That(
                displayModel.CandidateRoutes.Count,
                Is.GreaterThanOrEqualTo(PathfindingDemoConstants.CandidateRouteCount),
                "At least 3 Ground candidate routes must be evaluated."
            );

            var minCandidateLength = float.MaxValue;
            var minCandidateIndex = -1;
            var maxCandidateLength = 0f;
            var shortestCount = 0;

            for (var i = 0; i < displayModel.CandidateRoutes.Count; i++)
            {
                var candidate = displayModel.CandidateRoutes[i];
                Assert.That(candidate.IsReachable, Is.True, $"Candidate '{candidate.Name}' must be reachable.");
                Assert.That(candidate.LengthMeters, Is.GreaterThan(0f));
                if (candidate.LengthMeters < minCandidateLength)
                {
                    minCandidateLength = candidate.LengthMeters;
                    minCandidateIndex = i;
                }

                if (candidate.LengthMeters > maxCandidateLength)
                {
                    maxCandidateLength = candidate.LengthMeters;
                }

                if (candidate.IsShortest)
                {
                    shortestCount++;
                }

                TestContext.Out.WriteLine(
                    $"[PathfindingDemoMetrics] Candidate[{i}] '{candidate.Name}': {candidate.LengthMeters:F2}m (Shortest={candidate.IsShortest})"
                );
            }

            Assert.That(shortestCount, Is.EqualTo(1), "Exactly one candidate must be marked shortest.");
            Assert.That(
                displayModel.ShortestCandidateIndex,
                Is.EqualTo(minCandidateIndex),
                "ShortestCandidateIndex must match minimum candidate length."
            );
            Assert.That(
                displayModel.CandidateRoutes[minCandidateIndex].IsShortest,
                Is.True,
                "Minimum-length candidate must carry IsShortest=true."
            );

            var bridgeMinX =
                PathfindingDemoConstants.HighSkybridgeCenter.x - PathfindingDemoConstants.HighSkybridgeSize.x * 0.5f;
            var bridgeMaxX =
                PathfindingDemoConstants.HighSkybridgeCenter.x + PathfindingDemoConstants.HighSkybridgeSize.x * 0.5f;
            var bridgeMinZ =
                PathfindingDemoConstants.HighSkybridgeCenter.z - PathfindingDemoConstants.HighSkybridgeSize.z * 0.5f;
            var bridgeMaxZ =
                PathfindingDemoConstants.HighSkybridgeCenter.z + PathfindingDemoConstants.HighSkybridgeSize.z * 0.5f;
            var eastArchMinX =
                PathfindingDemoConstants.EastArchBeamCenter.x - PathfindingDemoConstants.EastArchBeamSize.x * 0.5f;
            var eastArchMaxX =
                PathfindingDemoConstants.EastArchBeamCenter.x + PathfindingDemoConstants.EastArchBeamSize.x * 0.5f;
            var eastArchMinZ =
                PathfindingDemoConstants.EastArchBeamCenter.z - PathfindingDemoConstants.EastArchBeamSize.z * 0.5f;
            var eastArchMaxZ =
                PathfindingDemoConstants.EastArchBeamCenter.z + PathfindingDemoConstants.EastArchBeamSize.z * 0.5f;

            Assert.That(
                controller
                    .CandidatePaths[0]
                    .Any(p =>
                        p.x >= bridgeMinX
                        && p.x <= bridgeMaxX
                        && p.z >= bridgeMinZ
                        && p.z <= bridgeMaxZ
                        && p.y >= HighBridgeDeckMinY
                    ),
                Is.True,
                "Candidate 0 must cross OVER HighSkybridge."
            );
            Assert.That(
                controller
                    .CandidatePaths[1]
                    .Any(p =>
                        p.x >= bridgeMinX
                        && p.x <= bridgeMaxX
                        && p.z >= bridgeMinZ
                        && p.z <= bridgeMaxZ
                        && p.y <= BridgeUnderpassMaxY
                    ),
                Is.True,
                "Candidate 1 must pass UNDER HighSkybridge."
            );
            Assert.That(
                controller
                    .CandidatePaths[2]
                    .Any(p =>
                        p.x >= eastArchMinX
                        && p.x <= eastArchMaxX
                        && p.z >= eastArchMinZ
                        && p.z <= eastArchMaxZ
                        && p.y >= EastArchDeckMinY
                    ) && controller.CandidatePaths[2].Any(p => p.x >= EastViaductMinX),
                Is.True,
                "Candidate 2 must cross OVER EastArchBeam and route via EastViaduct."
            );

            var selectedGroundLength = displayModel.GroundLengthMeters;
            Assert.That(
                selectedGroundLength,
                Is.LessThanOrEqualTo(minCandidateLength + PathfindingDemoConstants.CandidateShortestToleranceMeters),
                $"Unconstrained Ground path ({selectedGroundLength:F2}m) must be <= shortest candidate ({minCandidateLength:F2}m) + tolerance ({PathfindingDemoConstants.CandidateShortestToleranceMeters:F2}m)."
            );
            Assert.That(
                maxCandidateLength,
                Is.GreaterThanOrEqualTo(selectedGroundLength + PathfindingDemoConstants.CandidateMinExtraLengthMeters),
                $"At least one candidate ({maxCandidateLength:F2}m) must be clearly longer than selected ({selectedGroundLength:F2}m)."
            );

            TestContext.Out.WriteLine(
                $"[PathfindingDemoMetrics] SelectedLengths: Ground={displayModel.GroundLengthMeters:F2}m, Surface={displayModel.SurfaceLengthMeters:F2}m, Air={displayModel.AirLengthMeters:F2}m"
            );

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_ScreenTapRaycastGuiRejectionAndLayerPreservingSnapping_WorkCorrectly()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            var camera = Camera.main;
            Assert.That(controller, Is.Not.Null);
            Assert.That(camera, Is.Not.Null);

            // 1. UI panel rejection
            var guiScreenPos = new Vector2(40f, Screen.height - 40f);
            Assert.That(
                controller.IsScreenPointInsideActiveGui(guiScreenPos),
                Is.True,
                "Top-left point must fall inside active GUI panel."
            );
            var goalBeforeGuiTap = controller.CurrentGoal;
            Assert.That(
                controller.TryTapScreenPoint(guiScreenPos, camera),
                Is.False,
                "Tapping inside GUI panel must not change goal."
            );
            Assert.That(controller.CurrentGoal, Is.EqualTo(goalBeforeGuiTap));

            // 2. Screen-coordinate tap -> Raycast -> Goal update -> Display model update -> 3-mode movement
            var targetWorld = new Vector3(12.0f, PathfindingDemoConstants.UpperTerraceTopY, 21.0f);
            var tapScreenPos = camera.WorldToScreenPoint(targetWorld);
            Assert.That(tapScreenPos.z, Is.GreaterThan(0f));
            Assert.That(
                controller.IsScreenPointInsideActiveGui((Vector2)tapScreenPos),
                Is.False,
                "Target screen point must be outside GUI panel."
            );

            var groundLenBefore = controller.RouteDisplayModel.GroundLengthMeters;
            var surfaceLenBefore = controller.RouteDisplayModel.SurfaceLengthMeters;
            var airLenBefore = controller.RouteDisplayModel.AirLengthMeters;
            var tapResult = controller.TryTapScreenPoint((Vector2)tapScreenPos, camera);
            Assert.That(tapResult, Is.True, "Screen tap on UpperTerrace must succeed for all 3 modes.");
            Assert.That(
                Vector3.Distance(
                    controller.CurrentGoal,
                    new Vector3(
                        12.0f,
                        PathfindingDemoConstants.UpperTerraceTopY + PathfindingDemoConstants.RaycastGoalOffset,
                        21.0f
                    )
                ),
                Is.LessThan(1.2f),
                "CurrentGoal must move to tapped terrain location."
            );
            Assert.That(
                Mathf.Abs(controller.RouteDisplayModel.GroundLengthMeters - groundLenBefore),
                Is.GreaterThan(0.5f),
                "Display model Ground path length must update when goal changes."
            );
            Assert.That(
                Mathf.Abs(controller.RouteDisplayModel.SurfaceLengthMeters - surfaceLenBefore),
                Is.GreaterThan(0.5f),
                "Display model Surface path length must update when goal changes."
            );
            Assert.That(
                Mathf.Abs(controller.RouteDisplayModel.AirLengthMeters - airLenBefore),
                Is.GreaterThan(0.5f),
                "Display model Air path length must update when goal changes."
            );
            Assert.That(
                controller.RouteDisplayModel.GroundLengthMeters,
                Is.EqualTo(PathfindingDemoRouteComparison.ComputePathLength(controller.GroundPath)).Within(0.05f)
            );
            Assert.That(
                controller.RouteDisplayModel.SurfaceLengthMeters,
                Is.EqualTo(PathfindingDemoRouteComparison.ComputePathLength(controller.SurfacePath)).Within(0.05f)
            );
            Assert.That(
                controller.RouteDisplayModel.AirLengthMeters,
                Is.EqualTo(PathfindingDemoRouteComparison.ComputePathLength(controller.AirPath)).Within(0.05f)
            );

            var initialGroundDist = Vector3.Distance(
                controller.GetAgentPosition(LocomotionMode.Ground, 0),
                controller.GroundResolvedGoal
            );
            var initialSurfaceDist = Vector3.Distance(
                controller.GetAgentPosition(LocomotionMode.Surface, 0),
                controller.SurfaceResolvedGoal
            );
            var initialAirDist = Vector3.Distance(
                controller.GetAgentPosition(LocomotionMode.Air, 0),
                controller.AirResolvedGoal
            );

            for (var i = 0; i < 60; i++)
            {
                controller.StepSimulation(FixedSimStep);
            }

            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Ground, 0), controller.GroundResolvedGoal),
                Is.LessThan(initialGroundDist - 1.0f),
                "Ground crowd must move toward tapped goal without pressing restart."
            );
            Assert.That(
                Vector3.Distance(
                    controller.GetAgentPosition(LocomotionMode.Surface, 0),
                    controller.SurfaceResolvedGoal
                ),
                Is.LessThan(initialSurfaceDist - 1.0f),
                "Surface crowd must move toward tapped goal without pressing restart."
            );
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Air, 0), controller.AirResolvedGoal),
                Is.LessThan(initialAirDist - 1.0f),
                "Air crowd must move toward tapped goal without pressing restart."
            );

            Assert.That(controller.SetGoalWorld(PathfindingDemoConstants.CandidateSkybridgeViaHighBridge), Is.True);
            Assert.That(
                controller.GroundResolvedGoal.y,
                Is.GreaterThanOrEqualTo(HighBridgeDeckMinY),
                "HighSkybridge top goal must stay on high deck and never snap to lower floor."
            );

            Assert.That(
                controller.SetGoalWorld(PathfindingDemoConstants.CandidateUnderpassViaHighBridgeUnder),
                Is.True
            );
            Assert.That(
                controller.GroundResolvedGoal.y,
                Is.LessThanOrEqualTo(1.5f),
                "HighSkybridge underpass goal must stay on lower floor and never snap to bridge deck."
            );

            Assert.That(controller.SetGoalWorld(PathfindingDemoConstants.CandidateEastViaArchDeck), Is.True);
            Assert.That(
                controller.GroundResolvedGoal.y,
                Is.GreaterThanOrEqualTo(EastArchDeckMinY),
                "EastArch deck goal must stay on arch beam elevation."
            );

            Assert.That(controller.SetGoalWorld(_eastInnerRampGoal), Is.True);
            Assert.That(
                controller.GroundResolvedGoal.y,
                Is.InRange(1.2f, 4.0f),
                "East inner ramp goal must stay on ramp elevation."
            );

            var groundGoalBeforeWall = controller.GroundResolvedGoal;
            var wallGoal = new Vector3(
                0.0f,
                FrontWallMidY,
                PathfindingDemoConstants.UpperWallZ - PathfindingDemoConstants.RaycastGoalOffset
            );
            controller.SetGoalWorld(wallGoal);
            Assert.That(
                controller.SurfaceResolvedGoal.y,
                Is.InRange(1.0f, 4.0f),
                "Vertical wall goal must stay on wall height for Surface mode."
            );
            Assert.That(
                Mathf.Abs(controller.SurfaceResolvedGoal.x),
                Is.LessThan(2.0f),
                "Surface goal must actually move to front wall X=0 (not stay at previous EastInnerRamp)."
            );
            Assert.That(
                Mathf.Abs(controller.SurfaceResolvedGoal.z - PathfindingDemoConstants.UpperWallZ),
                Is.LessThan(1.5f),
                "Surface goal must stay on front wall Z."
            );
            Assert.That(
                controller.SurfaceNote,
                Does.Not.Contain("kept"),
                "Surface must accept the vertical wall goal."
            );
            Assert.That(
                controller.IsGroundUsingNearestGoal,
                Is.True,
                "Ground must resolve unreachable mid-wall goal to nearest reachable point."
            );
            Assert.That(
                controller.GroundResolvedGoal,
                Is.Not.EqualTo(groundGoalBeforeWall),
                "Ground must update goal to nearest reachable point instead of keeping previous goal."
            );
            Assert.That(
                controller.GroundNote,
                Does.Contain("nearest"),
                "Ground status note must indicate nearest reachable fallback."
            );
            Assert.That(
                Vector3.Distance(controller.GroundResolvedGoal, wallGoal),
                Is.LessThan(Vector3.Distance(groundGoalBeforeWall, wallGoal)),
                "Ground nearest resolved goal must be closer to requested wall goal than previous goal."
            );
            Assert.That(
                controller.GroundPath.Count,
                Is.GreaterThan(1),
                "Ground preview path must point to resolved nearest goal."
            );
            Assert.That(
                Vector3.Distance(controller.GroundPath[controller.GroundPath.Count - 1], controller.GroundResolvedGoal),
                Is.LessThan(2.0f),
                "Ground preview path endpoint must match resolved nearest goal."
            );

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_CameraRigGestureDisambiguationAndPostRotationRaycast_WorkCorrectly()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            var camera = Camera.main;
            Assert.That(controller, Is.Not.Null);
            Assert.That(camera, Is.Not.Null);

            var rig = controller.CameraRig;
            rig.ResetView();
            rig.ApplyToCamera(camera);

            var initialTarget = rig.Target;
            var initialYaw = rig.YawDegrees;
            var initialPitch = rig.PitchDegrees;
            var initialDistance = rig.Distance;

            // 1. Short tap below threshold emits tap and does not rotate camera
            rig.BeginPrimaryPointer(new Vector2(600f, 500f), 1.0f, startedOnGui: false);
            rig.MovePrimaryPointer(new Vector2(604f, 503f), dpi: 96f);
            var isTap = rig.EndPrimaryPointer(new Vector2(604f, 503f), 1.12f, endedOnGui: false, out var tapPos);
            Assert.That(isTap, Is.True, "Short movement within threshold must emit tap.");
            Assert.That(tapPos, Is.EqualTo(new Vector2(604f, 503f)));
            Assert.That(rig.YawDegrees, Is.EqualTo(initialYaw));
            Assert.That(rig.PitchDegrees, Is.EqualTo(initialPitch));

            // 2. Swipe above threshold rotates yaw & pitch, preserves target & distance, never emits tap
            rig.BeginPrimaryPointer(new Vector2(600f, 500f), 2.0f, startedOnGui: false);
            rig.MovePrimaryPointer(new Vector2(760f, 420f), dpi: 96f);
            var swipeEmittedTap = rig.EndPrimaryPointer(new Vector2(760f, 420f), 2.2f, endedOnGui: false, out _);
            Assert.That(swipeEmittedTap, Is.False, "Swipe exceeding threshold must never emit tap.");
            Assert.That(
                Mathf.Abs(rig.YawDegrees - initialYaw),
                Is.GreaterThan(5f),
                "Horizontal swipe must change yaw."
            );
            Assert.That(
                Mathf.Abs(rig.PitchDegrees - initialPitch),
                Is.GreaterThan(2f),
                "Vertical swipe must change pitch."
            );
            Assert.That(
                Vector3.Distance(rig.Target, initialTarget),
                Is.LessThan(0.001f),
                "Orbit rotation must preserve focus target."
            );
            Assert.That(
                Mathf.Abs(rig.Distance - initialDistance),
                Is.LessThan(0.001f),
                "Orbit rotation must preserve zoom distance."
            );

            // 2b. Fast 1-frame flick without intermediate MovePrimaryPointer must never emit tap
            var yawBeforeFlick = rig.YawDegrees;
            rig.BeginPrimaryPointer(new Vector2(600f, 500f), 2.5f, startedOnGui: false);
            var flickEmittedTap = rig.EndPrimaryPointer(
                new Vector2(780f, 500f),
                2.55f,
                endedOnGui: false,
                out _,
                dpi: 96f
            );
            Assert.That(flickEmittedTap, Is.False, "Fast 1-frame flick exceeding threshold must not emit tap.");
            Assert.That(
                Mathf.Abs(rig.YawDegrees - yawBeforeFlick),
                Is.GreaterThan(5f),
                "Fast flick must still rotate."
            );

            // 2c. Long press exceeding TapMaxDurationSeconds must not emit tap
            rig.BeginPrimaryPointer(new Vector2(600f, 500f), 2.6f, startedOnGui: false);
            var longPressTap = rig.EndPrimaryPointer(
                new Vector2(602f, 501f),
                2.6f + PathfindingDemoConstants.TapMaxDurationSeconds + 0.1f,
                endedOnGui: false,
                out _,
                dpi: 96f
            );
            Assert.That(longPressTap, Is.False, "Long press exceeding TapMaxDurationSeconds must not emit tap.");

            // 2d. Press outside GUI then release inside GUI must not emit tap
            rig.BeginPrimaryPointer(new Vector2(600f, 500f), 3.2f, startedOnGui: false);
            var releaseOnGuiTap = rig.EndPrimaryPointer(
                new Vector2(602f, 501f),
                3.25f,
                endedOnGui: true,
                out _,
                dpi: 96f
            );
            Assert.That(releaseOnGuiTap, Is.False, "Releasing inside GUI panel must not emit tap.");

            // 3. Pitch clamp exact upper/lower bounds
            rig.Orbit(new Vector2(0f, 5000f));
            Assert.That(
                rig.PitchDegrees,
                Is.EqualTo(PathfindingDemoConstants.CameraMinPitchDegrees).Within(0.01f),
                "Extreme positive vertical delta must clamp to CameraMinPitchDegrees."
            );
            rig.Orbit(new Vector2(0f, -5000f));
            Assert.That(
                rig.PitchDegrees,
                Is.EqualTo(PathfindingDemoConstants.CameraMaxPitchDegrees).Within(0.01f),
                "Extreme negative vertical delta must clamp to CameraMaxPitchDegrees."
            );

            // 4. Multi-touch pan / secondary pan / pinch / wheel cancel tap and clamp exact bounds
            rig.BeginPrimaryPointer(new Vector2(600f, 500f), 3.5f, startedOnGui: false);
            rig.NotifyMultiTouchPan(new Vector2(50000f, 50000f));
            Assert.That(
                rig.EndPrimaryPointer(new Vector2(600f, 500f), 3.55f, endedOnGui: false, out _, dpi: 96f),
                Is.False
            );
            Assert.That(
                rig.Target.x,
                Is.InRange(PathfindingDemoConstants.CameraTargetMinX, PathfindingDemoConstants.CameraTargetMaxX)
            );
            Assert.That(
                rig.Target.z,
                Is.InRange(PathfindingDemoConstants.CameraTargetMinZ, PathfindingDemoConstants.CameraTargetMaxZ)
            );

            rig.BeginPrimaryPointer(new Vector2(600f, 500f), 3.8f, startedOnGui: false);
            rig.NotifySecondaryPan(new Vector2(-120f, 60f));
            Assert.That(
                rig.EndPrimaryPointer(new Vector2(600f, 500f), 3.85f, endedOnGui: false, out _, dpi: 96f),
                Is.False
            );

            rig.BeginPrimaryPointer(new Vector2(600f, 500f), 4.0f, startedOnGui: false);
            rig.NotifyPinchZoom(50000f);
            Assert.That(
                rig.EndPrimaryPointer(new Vector2(600f, 500f), 4.05f, endedOnGui: false, out _, dpi: 96f),
                Is.False
            );
            Assert.That(
                rig.Distance,
                Is.EqualTo(PathfindingDemoConstants.CameraMinDistance).Within(0.01f),
                "Extreme pinch-in must clamp to CameraMinDistance."
            );

            rig.BeginPrimaryPointer(new Vector2(600f, 500f), 5.0f, startedOnGui: false);
            rig.NotifyWheelZoom(-50000f);
            Assert.That(
                rig.EndPrimaryPointer(new Vector2(600f, 500f), 5.05f, endedOnGui: false, out _, dpi: 96f),
                Is.False
            );
            Assert.That(
                rig.Distance,
                Is.EqualTo(PathfindingDemoConstants.CameraMaxDistance).Within(0.01f),
                "Extreme wheel-out must clamp to CameraMaxDistance."
            );

            // 5. Started-on-GUI pointer neither rotates nor emits tap
            var yawBeforeGui = rig.YawDegrees;
            rig.BeginPrimaryPointer(new Vector2(40f, Screen.height - 40f), 6.0f, startedOnGui: true);
            rig.MovePrimaryPointer(new Vector2(200f, Screen.height - 100f), dpi: 96f);
            Assert.That(
                rig.EndPrimaryPointer(new Vector2(200f, Screen.height - 100f), 6.1f, endedOnGui: false, out _),
                Is.False
            );
            Assert.That(rig.YawDegrees, Is.EqualTo(yawBeforeGui));

            var postRotateTarget = new Vector3(
                PathfindingDemoConstants.HighSkybridgeCenter.x,
                PathfindingDemoConstants.HighSkybridgeDeckTopY,
                PathfindingDemoConstants.HighSkybridgeCenter.z
            );
            controller.SetCameraPose(postRotateTarget, 125f, 40f, 45f);
            var rotatedScreen = camera.WorldToScreenPoint(postRotateTarget);
            Assert.That(rotatedScreen.z, Is.GreaterThan(0f));
            Assert.That(
                controller.TryTapScreenPoint((Vector2)rotatedScreen, camera),
                Is.True,
                "Tap after camera rotation must raycast and set goal on visible terrain."
            );
            Assert.That(
                Vector3.Distance(controller.CurrentGoal, PathfindingDemoConstants.CandidateSkybridgeViaHighBridge),
                Is.LessThan(1.5f),
                "Post-rotation tap must land on HighSkybridge deck."
            );

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_ThreeLocomotionModes_ShowStructuralRouteDivergenceAndReachGoal()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            Assert.That(controller, Is.Not.Null, "PathfindingDemoController must exist in demo scene.");
            Assert.That(controller.IsInitialized, Is.True, "Controller must initialize from baked volume.");
            Assert.That(controller.VolumeAsset, Is.Not.Null);
            Assert.That(controller.VolumeAsset.HasBakedData, Is.True);

            Assert.That(controller.GroundPath.Count, Is.GreaterThan(2), "Ground preview path must be valid.");
            Assert.That(controller.SurfacePath.Count, Is.GreaterThan(2), "Surface preview path must be valid.");
            Assert.That(controller.AirPath.Count, Is.GreaterThan(2), "Air preview path must be valid.");

            var groundLength = PathfindingDemoRouteComparison.ComputePathLength(controller.GroundPath);
            var surfaceLength = PathfindingDemoRouteComparison.ComputePathLength(controller.SurfacePath);
            var airLength = PathfindingDemoRouteComparison.ComputePathLength(controller.AirPath);

            TestContext.Out.WriteLine(
                $"[PathfindingDemoMetrics] ThreeModeLengths: Ground={groundLength:F2}m, Surface={surfaceLength:F2}m, Air={airLength:F2}m"
            );

            Assert.That(
                groundLength,
                Is.GreaterThan(airLength * 1.15f),
                $"Ground detour path ({groundLength:F2}m) must be clearly longer than Air path ({airLength:F2}m)."
            );
            Assert.That(
                groundLength,
                Is.GreaterThan(surfaceLength * 1.10f),
                $"Ground detour path ({groundLength:F2}m) must be clearly longer than Surface wall-climb path ({surfaceLength:F2}m)."
            );

            // Measure FlowField + A* + Candidate rebuild cost on goal update
            var sw = Stopwatch.StartNew();
            controller.SetGoalWorld(PathfindingDemoConstants.DefaultGoalPosition);
            sw.Stop();
            TestContext.Out.WriteLine(
                $"[PathfindingDemoMetrics] SetGoalWorldRebuildMs={sw.Elapsed.TotalMilliseconds:F2}ms"
            );

            var surfaceClimbedFrontWall = false;
            var airEnteredTower = false;
            var towerBounds = new Bounds(
                PathfindingDemoConstants.AirTowerCenter,
                PathfindingDemoConstants.AirTowerSize - new Vector3(0.6f, 0.6f, 0.6f)
            );

            var groundArrivalStep = -1;
            var airArrivalStep = -1;
            var requiredArrivals = PathfindingDemoConstants.AgentsPerMode / 2;
            var surfacePosScratch = new List<Vector3>(PathfindingDemoConstants.AgentsPerMode);
            var surfaceNormScratch = new List<Vector3>(PathfindingDemoConstants.AgentsPerMode);
            var airPosScratch = new List<Vector3>(PathfindingDemoConstants.AgentsPerMode);

            for (var step = 0; step < MaxSimulationSteps; step++)
            {
                controller.StepSimulation(FixedSimStep);

                if (!surfaceClimbedFrontWall)
                {
                    controller.CopyAgentPositions(LocomotionMode.Surface, surfacePosScratch);
                    controller.CopyAgentNormals(LocomotionMode.Surface, surfaceNormScratch);
                    var nCount = Mathf.Min(surfacePosScratch.Count, surfaceNormScratch.Count);
                    for (var i = 0; i < nCount; i++)
                    {
                        var pos = surfacePosScratch[i];
                        var normal = surfaceNormScratch[i];
                        if (
                            pos.y >= WallClimbMinY
                            && pos.y <= WallClimbMaxY
                            && math.abs(pos.z - PathfindingDemoConstants.UpperWallZ) <= WallClimbZBand
                            && math.abs(normal.y) < WallMaxHorizontalNormalY
                        )
                        {
                            surfaceClimbedFrontWall = true;
                            break;
                        }
                    }
                }

                if (!airEnteredTower)
                {
                    controller.CopyAgentPositions(LocomotionMode.Air, airPosScratch);
                    for (var i = 0; i < airPosScratch.Count; i++)
                    {
                        if (towerBounds.Contains(airPosScratch[i]))
                        {
                            airEnteredTower = true;
                            break;
                        }
                    }
                }

                if (groundArrivalStep < 0 && controller.CountArrived(LocomotionMode.Ground) > 0)
                {
                    groundArrivalStep = step;
                }

                if (airArrivalStep < 0 && controller.CountArrived(LocomotionMode.Air) > 0)
                {
                    airArrivalStep = step;
                }

                if (
                    controller.CountArrived(LocomotionMode.Ground) >= requiredArrivals
                    && controller.CountArrived(LocomotionMode.Surface) >= requiredArrivals
                    && controller.CountArrived(LocomotionMode.Air) >= requiredArrivals
                )
                {
                    break;
                }
            }

            Assert.That(
                surfaceClimbedFrontWall,
                Is.True,
                "Surface crowd must climb the vertical front wall of the upper terrace."
            );
            Assert.That(airEnteredTower, Is.False, "Air crowd must detour around the tall tower.");
            Assert.That(
                controller.CountArrived(LocomotionMode.Ground),
                Is.GreaterThanOrEqualTo(requiredArrivals),
                "At least half of Ground agents must reach the goal."
            );
            Assert.That(
                controller.CountArrived(LocomotionMode.Surface),
                Is.GreaterThanOrEqualTo(requiredArrivals),
                "At least half of Surface agents must reach the goal."
            );
            Assert.That(
                controller.CountArrived(LocomotionMode.Air),
                Is.GreaterThanOrEqualTo(requiredArrivals),
                "At least half of Air agents must reach the goal."
            );
            Assert.That(
                groundArrivalStep,
                Is.GreaterThan(airArrivalStep),
                $"Ground arrival step ({groundArrivalStep}) must be greater than Air arrival step ({airArrivalStep})."
            );

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_GoalChangeRestartAndFieldOverlay_WorkAndHandleUnreachableGoal()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            Assert.That(controller, Is.Not.Null);

            for (var i = 0; i < 40; i++)
            {
                controller.StepSimulation(FixedSimStep);
            }

            var airBeforeGroundRestart = controller.GetAgentPosition(LocomotionMode.Air, 0);
            controller.RestartMode(LocomotionMode.Ground);
            var groundAfterReset = controller.GetAgentPosition(LocomotionMode.Ground, 0);
            Assert.That(
                Vector3.Distance(groundAfterReset, PathfindingDemoConstants.GroundStartCenter),
                Is.LessThan(3.5f),
                "RestartMode(Ground) must reset Ground agents near start anchor."
            );
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Air, 0), airBeforeGroundRestart),
                Is.LessThan(0.01f),
                "RestartMode(Ground) must not reset Air agents."
            );

            controller.RestartAll();
            var airAfterReset = controller.GetAgentPosition(LocomotionMode.Air, 0);
            Assert.That(
                Vector3.Distance(airAfterReset, PathfindingDemoConstants.AirStartCenter),
                Is.LessThan(3.5f),
                "RestartAll must reset Air agents near start anchor."
            );

            var newGoal = new Vector3(10.0f, 4.875f, 19.5f);
            var allReachable = controller.SetGoalWorld(newGoal);
            Assert.That(allReachable, Is.True, "Valid upper terrace goal must be reachable by all modes.");
            Assert.That(Vector3.Distance(controller.CurrentGoal, newGoal), Is.LessThan(0.01f));

            // Mid-air goal: Air reaches directly, Ground resolves to nearest reachable cell
            var groundGoalBeforeMidAir = controller.GroundResolvedGoal;
            var midAirResult = controller.SetGoalWorld(_midAirGoal);
            Assert.That(midAirResult, Is.False, "Mid-air goal must report partial unreachability.");
            Assert.That(
                controller.IsGroundUsingNearestGoal,
                Is.True,
                "Ground must enter nearest reachable fallback for mid-air goal."
            );
            Assert.That(
                controller.GroundResolvedGoal,
                Is.Not.EqualTo(groundGoalBeforeMidAir),
                "Ground must update goal toward nearest reachable point below mid-air target."
            );
            Assert.That(controller.GroundNote, Does.Contain("nearest"));
            Assert.That(Vector3.Distance(controller.AirResolvedGoal, _midAirGoal), Is.LessThan(1.5f));
            Assert.That(controller.GroundPath.Count, Is.GreaterThan(1));
            Assert.That(
                Vector3.Distance(controller.GroundPath[controller.GroundPath.Count - 1], controller.GroundResolvedGoal),
                Is.LessThan(2.0f),
                "Ground preview path must end at resolved nearest goal."
            );

            // Out-of-bounds goal: resolved to nearest reachable cells inside volume
            var outsideGoal = new Vector3(200f, 200f, 200f);
            var outsideResult = controller.SetGoalWorld(outsideGoal);
            Assert.That(outsideResult, Is.False);
            Assert.That(Vector3.Distance(controller.CurrentGoal, outsideGoal), Is.LessThan(0.01f));
            Assert.That(controller.IsGroundUsingNearestGoal, Is.True);
            Assert.That(controller.GroundNote, Does.Contain("nearest"));
            Assert.That(
                PathfindingDemoConstants.VolumeBounds.Contains(controller.GroundResolvedGoal),
                Is.True,
                "Out-of-bounds goal must resolve Ground to a reachable point inside volume bounds."
            );

            controller.ResetGoal();
            Assert.That(
                Vector3.Distance(controller.CurrentGoal, PathfindingDemoConstants.DefaultGoalPosition),
                Is.LessThan(0.01f)
            );

            // Candidate visibility and GUI collapse toggles
            controller.SetCandidateRoutesVisible(false);
            Assert.That(controller.ShowCandidateRoutes, Is.False);
            controller.SetCandidateRoutesVisible(true);
            Assert.That(controller.ShowCandidateRoutes, Is.True);

            controller.SetGuiCollapsed(true);
            Assert.That(controller.IsGuiCollapsed, Is.True);
            controller.SetGuiCollapsed(false);
            Assert.That(controller.IsGuiCollapsed, Is.False);

            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Off));
            Assert.That(controller.FieldVisualizer.RenderedArrowCount, Is.EqualTo(0));
            controller.CycleFieldVisualization();
            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Ground));
            Assert.That(controller.FieldVisualizer.RenderedArrowCount, Is.GreaterThan(0));
            controller.CycleFieldVisualization();
            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Surface));
            Assert.That(controller.FieldVisualizer.RenderedArrowCount, Is.GreaterThan(0));
            controller.CycleFieldVisualization();
            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Air));
            Assert.That(controller.FieldVisualizer.RenderedArrowCount, Is.GreaterThan(0));
            controller.CycleFieldVisualization();
            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Off));
            Assert.That(controller.FieldVisualizer.RenderedArrowCount, Is.EqualTo(0));

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_GroundMultipleRoutesAndTaps_AllAgentsArriveWithoutStall()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            Assert.That(controller, Is.Not.Null);

            var routeGoals = new[]
            {
                PathfindingDemoConstants.DefaultGoalPosition,
                _eastInnerRampGoal,
                PathfindingDemoConstants.CandidateUnderpassViaWestArch,
                PathfindingDemoConstants.CandidateSkybridgeViaHighBridge,
                _midAirGoal,
                PathfindingDemoConstants.AirTowerCenter,
            };

            const int maxStepsPerRoute = 480;
            const int stallCheckWindowSteps = 40;
            const float minWindowProgressMeters = 0.35f;
            const int maxConsecutiveStallWindows = 3;

            for (var r = 0; r < routeGoals.Length; r++)
            {
                var requestedGoal = routeGoals[r];
                controller.SetGoalWorld(requestedGoal);
                var resolvedGoal = controller.GroundResolvedGoal;

                if (r >= 4)
                {
                    Assert.That(
                        controller.IsGroundUsingNearestGoal,
                        Is.True,
                        $"Route {r} must trigger nearest-reachable fallback for Ground."
                    );
                    Assert.That(
                        controller.GroundNote,
                        Does.Contain("nearest"),
                        $"Route {r} Ground status note must indicate nearest-reachable fallback."
                    );
                    Assert.That(
                        controller.GroundPath.Count,
                        Is.GreaterThan(1),
                        $"Route {r} Ground preview path must target resolved nearest goal."
                    );
                    Assert.That(
                        Vector3.Distance(controller.GroundPath[controller.GroundPath.Count - 1], resolvedGoal),
                        Is.LessThan(2.0f),
                        $"Route {r} Ground preview path endpoint must match resolved nearest goal."
                    );
                    for (var c = 0; c < controller.CandidatePaths.Count; c++)
                    {
                        var candPath = controller.CandidatePaths[c];
                        if (candPath.Count > 1)
                        {
                            Assert.That(
                                Vector3.Distance(candPath[candPath.Count - 1], resolvedGoal),
                                Is.LessThan(2.5f),
                                $"Route {r} candidate path {c} endpoint must match resolved nearest goal."
                            );
                        }
                    }
                }

                var prevMaxDist = ComputeMaxAgentDistance(controller, LocomotionMode.Ground, resolvedGoal);
                var consecutiveStalls = 0;

                for (var step = 1; step <= maxStepsPerRoute; step++)
                {
                    controller.StepSimulation(FixedSimStep);
                    if (controller.CountArrived(LocomotionMode.Ground) == PathfindingDemoConstants.AgentsPerMode)
                    {
                        break;
                    }

                    if (step % stallCheckWindowSteps == 0)
                    {
                        var currentMaxDist = ComputeMaxAgentDistance(controller, LocomotionMode.Ground, resolvedGoal);
                        if (
                            currentMaxDist > PathfindingDemoConstants.ArrivalDistance
                            && prevMaxDist - currentMaxDist < minWindowProgressMeters
                        )
                        {
                            consecutiveStalls++;
                            Assert.That(
                                consecutiveStalls,
                                Is.LessThan(maxConsecutiveStallWindows),
                                $"Ground progress stalled on route {r} (requested={requestedGoal}, resolved={resolvedGoal}, maxDist={currentMaxDist:F2}m)."
                            );
                        }
                        else
                        {
                            consecutiveStalls = 0;
                        }

                        prevMaxDist = currentMaxDist;
                    }
                }

                Assert.That(
                    controller.CountArrived(LocomotionMode.Ground),
                    Is.EqualTo(PathfindingDemoConstants.AgentsPerMode),
                    $"All Ground agents must arrive on route {r} (requested={requestedGoal}, resolved={resolvedGoal}, maxDist={ComputeMaxAgentDistance(controller, LocomotionMode.Ground, resolvedGoal):F2}m)."
                );
            }

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_FieldOverlay_CoversElevationLayersAndPreservesLayersUnderCap()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            Assert.That(controller, Is.Not.Null);

            var visualizer = controller.FieldVisualizer;
            Assert.That(visualizer, Is.Not.Null);

            var meshFilter = visualizer.GetComponent<MeshFilter>();
            var meshRenderer = visualizer.GetComponent<MeshRenderer>();
            Assert.That(meshFilter, Is.Not.Null);
            Assert.That(meshRenderer, Is.Not.Null);

            var voxelSize = controller.VolumeAsset.VoxelSize;
            var lift = PathfindingFieldVisualizer.SurfaceLiftOffset;
            var elevationBandTolerance = voxelSize * 0.6f;
            var expectedLowerGroundY = PathfindingDemoConstants.LowerFloorTopY + voxelSize * 0.5f + lift;
            var expectedUpperGroundY = PathfindingDemoConstants.UpperTerraceTopY + voxelSize * 0.5f + lift;
            var expectedHighBridgeY = PathfindingDemoConstants.HighSkybridgeDeckTopY + voxelSize * 0.5f + lift;
            var wallMidMinY = PathfindingDemoConstants.LowerFloorTopY + voxelSize;
            var wallMidMaxY = PathfindingDemoConstants.UpperTerraceTopY - voxelSize;
            var frontWallZTolerance = voxelSize * 2.0f;
            var airHighMinY = PathfindingDemoConstants.UpperTerraceTopY + voxelSize;
            const int minArrowsPerElevationBand = 20;
            const int minHighBridgeArrows = 10;
            const int minFrontWallArrows = 4;
            const int forcedCapArrows = 128;
            const int ultraTightCapArrows = 4;
            const int overMaxCapArrows = PathfindingFieldVisualizer.MaxArrowCount + 500;
            const float colorChannelTolerance = 0.01f;
            const float layerYTolerance = 0.01f;

            controller.SetFieldVisualization(FieldVisualizationMode.Ground);
            var groundMesh = meshFilter.sharedMesh;
            Assert.That(meshRenderer.enabled, Is.True);
            Assert.That(groundMesh, Is.Not.Null);
            Assert.That(groundMesh.GetTopology(0), Is.EqualTo(MeshTopology.Triangles));
            Assert.That(
                visualizer.RenderedArrowCount,
                Is.InRange(minArrowsPerElevationBand * 2, PathfindingFieldVisualizer.MaxArrowCount)
            );

            var groundVertices = groundMesh.vertices;
            var groundColors = groundMesh.colors;
            var groundLowerCount = CountArrowsInYBand(groundVertices, expectedLowerGroundY, elevationBandTolerance);
            var groundUpperCount = CountArrowsInYBand(groundVertices, expectedUpperGroundY, elevationBandTolerance);
            var groundHighCount = CountArrowsInYBand(groundVertices, expectedHighBridgeY, elevationBandTolerance);
            Assert.That(
                groundLowerCount,
                Is.GreaterThanOrEqualTo(minArrowsPerElevationBand),
                $"Ground FieldOverlay must include lower walkable layer arrows near Y={expectedLowerGroundY:F2}m."
            );
            Assert.That(
                groundUpperCount,
                Is.GreaterThanOrEqualTo(minArrowsPerElevationBand),
                $"Ground FieldOverlay must include upper walkable layer arrows near Y={expectedUpperGroundY:F2}m."
            );
            Assert.That(
                groundHighCount,
                Is.GreaterThanOrEqualTo(minHighBridgeArrows),
                $"Ground FieldOverlay must include high skybridge layer arrows near Y={expectedHighBridgeY:F2}m."
            );
            AssertVertexRgbMatches(groundColors, PathfindingDemoConstants.GroundColor, colorChannelTolerance);

            controller.SetFieldVisualization(FieldVisualizationMode.Surface);
            var surfaceMesh = meshFilter.sharedMesh;
            Assert.That(meshRenderer.enabled, Is.True);
            Assert.That(
                visualizer.RenderedArrowCount,
                Is.InRange(minArrowsPerElevationBand * 2, PathfindingFieldVisualizer.MaxArrowCount)
            );

            var surfaceVertices = surfaceMesh.vertices;
            var surfaceColors = surfaceMesh.colors;
            var surfaceLowerCount = CountArrowsInYBand(surfaceVertices, expectedLowerGroundY, elevationBandTolerance);
            var surfaceUpperCount = CountArrowsInYBand(surfaceVertices, expectedUpperGroundY, elevationBandTolerance);
            var surfaceFrontWallCount = CountArrowsNearWallPlane(
                surfaceVertices,
                PathfindingDemoConstants.UpperWallZ,
                frontWallZTolerance,
                wallMidMinY,
                wallMidMaxY
            );
            Assert.That(surfaceLowerCount, Is.GreaterThanOrEqualTo(minArrowsPerElevationBand));
            Assert.That(surfaceUpperCount, Is.GreaterThanOrEqualTo(minArrowsPerElevationBand));
            Assert.That(
                surfaceFrontWallCount,
                Is.GreaterThanOrEqualTo(minFrontWallArrows),
                "Surface FieldOverlay must include vertical wall arrows near UpperWallZ."
            );
            AssertVertexRgbMatches(surfaceColors, PathfindingDemoConstants.SurfaceColor, colorChannelTolerance);

            controller.SetFieldVisualization(FieldVisualizationMode.Air);
            var airMesh = meshFilter.sharedMesh;
            Assert.That(meshRenderer.enabled, Is.True);
            Assert.That(
                visualizer.RenderedArrowCount,
                Is.InRange(minArrowsPerElevationBand * 2, PathfindingFieldVisualizer.MaxArrowCount)
            );

            var airVertices = airMesh.vertices;
            var airColors = airMesh.colors;
            var airLowCount = CountArrowsInYRange(
                airVertices,
                PathfindingDemoConstants.LowerFloorTopY,
                PathfindingDemoConstants.UpperTerraceTopY
            );
            var airHighCount = CountArrowsInYRange(airVertices, airHighMinY, float.MaxValue);
            Assert.That(airLowCount, Is.GreaterThanOrEqualTo(minArrowsPerElevationBand));
            Assert.That(airHighCount, Is.GreaterThanOrEqualTo(minArrowsPerElevationBand));
            AssertVertexRgbMatches(airColors, PathfindingDemoConstants.AirColor, colorChannelTolerance);

            Assert.That(
                groundVertices.Length / PathfindingFieldVisualizer.VerticesPerArrow,
                Is.GreaterThanOrEqualTo(forcedCapArrows)
            );
            Assert.That(
                surfaceVertices.Length / PathfindingFieldVisualizer.VerticesPerArrow,
                Is.GreaterThanOrEqualTo(forcedCapArrows)
            );
            Assert.That(
                airVertices.Length / PathfindingFieldVisualizer.VerticesPerArrow,
                Is.GreaterThanOrEqualTo(forcedCapArrows)
            );

            visualizer.RebuildFromCrowdWorld(
                controller.CrowdWorld,
                LocomotionMode.Ground,
                controller.GroundResolvedGoal,
                PathfindingDemoConstants.GroundColor,
                forcedCapArrows
            );
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(forcedCapArrows));
            var cappedGroundVertices = meshFilter.sharedMesh.vertices;
            Assert.That(
                CountArrowsInYBand(cappedGroundVertices, expectedLowerGroundY, elevationBandTolerance),
                Is.GreaterThan(0),
                "Capped Ground overlay must retain lower elevation layer."
            );
            Assert.That(
                CountArrowsInYBand(cappedGroundVertices, expectedUpperGroundY, elevationBandTolerance),
                Is.GreaterThan(0),
                "Capped Ground overlay must retain upper elevation layer."
            );

            visualizer.RebuildFromCrowdWorld(
                controller.CrowdWorld,
                LocomotionMode.Surface,
                controller.SurfaceResolvedGoal,
                PathfindingDemoConstants.SurfaceColor,
                forcedCapArrows
            );
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(forcedCapArrows));
            var cappedSurfaceVertices = meshFilter.sharedMesh.vertices;
            Assert.That(
                CountArrowsInYBand(cappedSurfaceVertices, expectedLowerGroundY, elevationBandTolerance),
                Is.GreaterThan(0)
            );
            Assert.That(
                CountArrowsInYBand(cappedSurfaceVertices, expectedUpperGroundY, elevationBandTolerance),
                Is.GreaterThan(0)
            );
            Assert.That(
                CountArrowsNearWallPlane(
                    cappedSurfaceVertices,
                    PathfindingDemoConstants.UpperWallZ,
                    frontWallZTolerance,
                    wallMidMinY,
                    wallMidMaxY
                ),
                Is.GreaterThan(0)
            );

            visualizer.RebuildFromCrowdWorld(
                controller.CrowdWorld,
                LocomotionMode.Air,
                controller.AirResolvedGoal,
                PathfindingDemoConstants.AirColor,
                forcedCapArrows
            );
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(forcedCapArrows));
            var cappedAirVertices = meshFilter.sharedMesh.vertices;
            Assert.That(
                CountArrowsInYRange(
                    cappedAirVertices,
                    PathfindingDemoConstants.LowerFloorTopY,
                    PathfindingDemoConstants.UpperTerraceTopY
                ),
                Is.GreaterThan(0)
            );
            Assert.That(CountArrowsInYRange(cappedAirVertices, airHighMinY, float.MaxValue), Is.GreaterThan(0));

            visualizer.RebuildFromCrowdWorld(
                controller.CrowdWorld,
                LocomotionMode.Ground,
                controller.GroundResolvedGoal,
                PathfindingDemoConstants.GroundColor,
                ultraTightCapArrows
            );
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(ultraTightCapArrows));
            Assert.That(meshRenderer.enabled, Is.True);
            ComputeArrowCenterYRange(groundVertices, out var groundMinY, out var groundMaxY);
            ComputeArrowCenterYRange(meshFilter.sharedMesh.vertices, out var tightGroundMinY, out var tightGroundMaxY);
            Assert.That(
                tightGroundMinY,
                Is.EqualTo(groundMinY).Within(layerYTolerance),
                "Tight cap must retain the lowest Ground layer."
            );
            Assert.That(
                tightGroundMaxY,
                Is.EqualTo(groundMaxY).Within(layerYTolerance),
                "Tight cap must retain the highest Ground layer."
            );

            visualizer.RebuildFromCrowdWorld(
                controller.CrowdWorld,
                LocomotionMode.Air,
                controller.AirResolvedGoal,
                PathfindingDemoConstants.AirColor,
                ultraTightCapArrows
            );
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(ultraTightCapArrows));
            ComputeArrowCenterYRange(airVertices, out var airMinY, out var airMaxY);
            ComputeArrowCenterYRange(meshFilter.sharedMesh.vertices, out var tightAirMinY, out var tightAirMaxY);
            Assert.That(
                tightAirMinY,
                Is.EqualTo(airMinY).Within(layerYTolerance),
                "Tight cap must retain the lowest Air layer."
            );
            Assert.That(
                tightAirMaxY,
                Is.EqualTo(airMaxY).Within(layerYTolerance),
                "Tight cap must retain the highest Air layer."
            );

            visualizer.RebuildFromCrowdWorld(
                controller.CrowdWorld,
                LocomotionMode.Air,
                controller.AirResolvedGoal,
                PathfindingDemoConstants.AirColor,
                overMaxCapArrows
            );
            Assert.That(visualizer.RenderedArrowCount, Is.InRange(1, PathfindingFieldVisualizer.MaxArrowCount));

            visualizer.RebuildFromCrowdWorld(
                controller.CrowdWorld,
                LocomotionMode.Ground,
                controller.GroundResolvedGoal,
                PathfindingDemoConstants.GroundColor,
                0
            );
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(0));
            Assert.That(meshRenderer.enabled, Is.False);

            visualizer.RebuildFromCrowdWorld(
                controller.CrowdWorld,
                LocomotionMode.Ground,
                controller.GroundResolvedGoal,
                PathfindingDemoConstants.GroundColor,
                -1
            );
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(0));
            Assert.That(meshRenderer.enabled, Is.False);

            controller.SetFieldVisualization(FieldVisualizationMode.Off);
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(0));
            Assert.That(meshRenderer.enabled, Is.False);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void FieldOverlay_AdaptiveSampling_PreservesOddSingleCellCorridorAndNarrowConnector()
        {
            const float cellSize = 1.0f;
            const float cellCenterOffset = cellSize * 0.5f;
            const float axisMatchTolerance = 0.35f;
            const float branchOffsetFromCorridor = 0.5f;
            const int oddCorridorX = 3;
            const int oddConnectorZ = 5;
            const int gridZ = 9;
            const int minGroundTotalArrows = 4;
            const int minCorridorArrows = 3;
            const int minBranchArrows = 1;

            const int oddAxisXWallX = 3;
            const int oddAxisXWallStripZ = 1;
            const int oddAxisZWallZ = 5;
            const int oddAxisZWallStripX = 1;
            const int wallMinY = 1;
            const int wallMaxY = 5;
            const int wallFloorY = 0;
            const int wallGoalX = 2;
            const int wallGoalZ = 3;
            const int minVerticalWallArrows = 2;
            const float minVerticalWallCenterY = 1.0f;

            var host = new GameObject("FieldOverlayNarrowPassageTestHost");
            try
            {
                var visualizer = host.AddComponent<PathfindingFieldVisualizer>();
                var meshFilter = host.GetComponent<MeshFilter>();

                var groundSamples = new List<(Vector3 Position, Vector3 Direction, Vector3 Normal, float Cost)>();
                for (var z = 0; z < gridZ - 1; z++)
                {
                    groundSamples.Add(
                        (
                            new Vector3(oddCorridorX + cellCenterOffset, cellCenterOffset, z + cellCenterOffset),
                            Vector3.forward,
                            Vector3.up,
                            gridZ - z
                        )
                    );
                }

                for (var x = 1; x <= 5; x++)
                {
                    if (x == oddCorridorX)
                    {
                        continue;
                    }

                    var dir = x < oddCorridorX ? Vector3.right : Vector3.left;
                    groundSamples.Add(
                        (
                            new Vector3(x + cellCenterOffset, cellCenterOffset, oddConnectorZ + cellCenterOffset),
                            dir,
                            Vector3.up,
                            Mathf.Abs(oddCorridorX - x) + 2f
                        )
                    );
                }

                visualizer.RebuildFromSamples(
                    groundSamples,
                    LocomotionMode.Ground,
                    cellSize,
                    PathfindingDemoConstants.GroundColor
                );
                Assert.That(
                    visualizer.RenderedArrowCount,
                    Is.GreaterThanOrEqualTo(minGroundTotalArrows),
                    "1-cell-wide corridor on odd X and connector on odd Z must not disappear under adaptive sampling."
                );

                var vertices = meshFilter.sharedMesh.vertices;
                var oddXCount = 0;
                var oddZBranchCount = 0;
                var stride = PathfindingFieldVisualizer.VerticesPerArrow;
                for (var i = 0; i + stride <= vertices.Length; i += stride)
                {
                    var center = ComputeArrowCenter(vertices, i);
                    if (Mathf.Abs(center.x - (oddCorridorX + cellCenterOffset)) < axisMatchTolerance)
                    {
                        oddXCount++;
                    }

                    if (
                        Mathf.Abs(center.z - (oddConnectorZ + cellCenterOffset)) < axisMatchTolerance
                        && Mathf.Abs(center.x - (oddCorridorX + cellCenterOffset)) > branchOffsetFromCorridor
                    )
                    {
                        oddZBranchCount++;
                    }
                }

                Assert.That(
                    oddXCount,
                    Is.GreaterThanOrEqualTo(minCorridorArrows),
                    "Odd X 1-cell corridor must retain arrows."
                );
                Assert.That(
                    oddZBranchCount,
                    Is.GreaterThanOrEqualTo(minBranchArrows),
                    "Odd Z 1-cell branch must retain arrows."
                );

                var surfaceWallSamples = new List<(Vector3 Position, Vector3 Direction, Vector3 Normal, float Cost)>();
                var floorNormal = Vector3.up;
                var axisXWallNormal = Vector3.right;
                var axisZWallNormal = Vector3.forward;

                for (var x = oddAxisZWallStripX; x <= oddAxisXWallX; x++)
                {
                    for (var z = oddAxisXWallStripZ; z <= oddAxisZWallZ; z++)
                    {
                        if (x == wallGoalX && z == wallGoalZ)
                        {
                            continue;
                        }

                        var pos = new Vector3(
                            x + cellCenterOffset,
                            wallFloorY + cellCenterOffset,
                            z + cellCenterOffset
                        );
                        var dir = (
                            new Vector3(
                                wallGoalX + cellCenterOffset,
                                wallFloorY + cellCenterOffset,
                                wallGoalZ + cellCenterOffset
                            ) - pos
                        ).normalized;
                        surfaceWallSamples.Add((pos, dir, floorNormal, 1f));
                    }
                }

                for (var y = wallMinY; y <= wallMaxY; y++)
                {
                    surfaceWallSamples.Add(
                        (
                            new Vector3(
                                oddAxisXWallX + cellCenterOffset,
                                y + cellCenterOffset,
                                oddAxisXWallStripZ + cellCenterOffset
                            ),
                            Vector3.down,
                            axisXWallNormal,
                            y
                        )
                    );
                    surfaceWallSamples.Add(
                        (
                            new Vector3(
                                oddAxisZWallStripX + cellCenterOffset,
                                y + cellCenterOffset,
                                oddAxisZWallZ + cellCenterOffset
                            ),
                            Vector3.down,
                            axisZWallNormal,
                            y
                        )
                    );
                }

                visualizer.RebuildFromSamples(
                    surfaceWallSamples,
                    LocomotionMode.Surface,
                    cellSize,
                    PathfindingDemoConstants.SurfaceColor
                );

                var wallVertices = meshFilter.sharedMesh.vertices;
                var axisXWallArrowCount = 0;
                var axisZWallArrowCount = 0;
                var floorArrowCount = 0;
                var expectedAxisXWallX =
                    oddAxisXWallX + cellCenterOffset + PathfindingFieldVisualizer.SurfaceLiftOffset;
                var expectedAxisXWallZ = oddAxisXWallStripZ + cellCenterOffset;
                var expectedAxisZWallX = oddAxisZWallStripX + cellCenterOffset;
                var expectedAxisZWallZ =
                    oddAxisZWallZ + cellCenterOffset + PathfindingFieldVisualizer.SurfaceLiftOffset;
                var expectedFloorY = wallFloorY + cellCenterOffset + PathfindingFieldVisualizer.SurfaceLiftOffset;

                for (var i = 0; i + stride <= wallVertices.Length; i += stride)
                {
                    var center = ComputeArrowCenter(wallVertices, i);
                    if (
                        center.y >= minVerticalWallCenterY
                        && Mathf.Abs(center.x - expectedAxisXWallX) < axisMatchTolerance
                        && Mathf.Abs(center.z - expectedAxisXWallZ) < axisMatchTolerance
                    )
                    {
                        axisXWallArrowCount++;
                    }
                    else if (
                        center.y >= minVerticalWallCenterY
                        && Mathf.Abs(center.x - expectedAxisZWallX) < axisMatchTolerance
                        && Mathf.Abs(center.z - expectedAxisZWallZ) < axisMatchTolerance
                    )
                    {
                        axisZWallArrowCount++;
                    }
                    else if (Mathf.Abs(center.y - expectedFloorY) < axisMatchTolerance)
                    {
                        floorArrowCount++;
                    }
                }

                Assert.That(
                    axisXWallArrowCount,
                    Is.GreaterThanOrEqualTo(minVerticalWallArrows),
                    "Odd-coordinate 1-cell-thick AxisX vertical wall adjacent to floor must retain arrows."
                );
                Assert.That(
                    axisZWallArrowCount,
                    Is.GreaterThanOrEqualTo(minVerticalWallArrows),
                    "Odd-coordinate 1-cell-thick AxisZ vertical wall adjacent to floor must retain arrows."
                );
                Assert.That(
                    floorArrowCount,
                    Is.GreaterThanOrEqualTo(1),
                    "Floor adjacent to vertical walls must retain arrows."
                );
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        private static Vector3 ComputeArrowCenter(Vector3[] vertices, int baseIndex)
        {
            var tailCenter = (vertices[baseIndex] + vertices[baseIndex + 1]) * 0.5f;
            var tip = vertices[baseIndex + PathfindingFieldVisualizer.VerticesPerArrow - 1];
            return (tailCenter + tip) * 0.5f;
        }

        private static void ComputeArrowCenterYRange(Vector3[] vertices, out float minY, out float maxY)
        {
            minY = float.MaxValue;
            maxY = float.MinValue;
            var stride = PathfindingFieldVisualizer.VerticesPerArrow;
            for (var i = 0; i + stride <= vertices.Length; i += stride)
            {
                var centerY = ComputeArrowCenter(vertices, i).y;
                minY = Mathf.Min(minY, centerY);
                maxY = Mathf.Max(maxY, centerY);
            }
        }

        private static int CountArrowsInYBand(Vector3[] vertices, float targetY, float tolerance)
        {
            var count = 0;
            var stride = PathfindingFieldVisualizer.VerticesPerArrow;
            for (var i = 0; i + stride <= vertices.Length; i += stride)
            {
                var center = ComputeArrowCenter(vertices, i);
                if (Mathf.Abs(center.y - targetY) <= tolerance)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountArrowsInYRange(Vector3[] vertices, float minY, float maxY)
        {
            var count = 0;
            var stride = PathfindingFieldVisualizer.VerticesPerArrow;
            for (var i = 0; i + stride <= vertices.Length; i += stride)
            {
                var center = ComputeArrowCenter(vertices, i);
                if (center.y >= minY && center.y <= maxY)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountArrowsNearWallPlane(
            Vector3[] vertices,
            float wallZ,
            float zTolerance,
            float minY,
            float maxY
        )
        {
            var count = 0;
            var stride = PathfindingFieldVisualizer.VerticesPerArrow;
            for (var i = 0; i + stride <= vertices.Length; i += stride)
            {
                var center = ComputeArrowCenter(vertices, i);
                if (center.y >= minY && center.y <= maxY && Mathf.Abs(center.z - wallZ) <= zTolerance)
                {
                    count++;
                }
            }

            return count;
        }

        private static void AssertVertexRgbMatches(Color[] colors, Color expected, float tolerance)
        {
            Assert.That(colors.Length, Is.GreaterThan(0));
            for (var i = 0; i < colors.Length; i++)
            {
                Assert.That(colors[i].r, Is.EqualTo(expected.r).Within(tolerance));
                Assert.That(colors[i].g, Is.EqualTo(expected.g).Within(tolerance));
                Assert.That(colors[i].b, Is.EqualTo(expected.b).Within(tolerance));
            }
        }

        private static float ComputeMaxAgentDistance(
            PathfindingDemoController controller,
            LocomotionMode mode,
            Vector3 goal
        )
        {
            var positions = new List<Vector3>(controller.ActivePresetTotal);
            controller.CopyAgentPositions(mode, positions);
            var maxDist = 0f;
            for (var i = 0; i < positions.Count; i++)
            {
                var d = Vector3.Distance(positions[i], goal);
                if (d > maxDist)
                {
                    maxDist = d;
                }
            }

            return maxDist;
        }

        [UnityTest]
        public IEnumerator DemoScene_CrowdSeparation_SpreadsInOpenAreaAndSettlesAtGoal()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            Assert.That(controller, Is.Not.Null);
            controller.enabled = false;
            controller.RestartAll();

            const float visualDiameterMeters = PathfindingDemoConstants.CrowdAgentRadius * 2.0f;
            const float minOpenPairDistanceMeters = visualDiameterMeters;
            const float minOpenNearestNeighborMeters = 1.25f;
            const float minOpenSpreadMeters = 1.75f;
            const float minSettledPairDistanceMeters = visualDiameterMeters;
            const float maxSettledStepDisplacementMeters = 0.025f;
            const float maxSettledCumulativeDisplacementMeters = 0.25f;
            const float minOpenTravelProgressMeters = 5.0f;
            const int maxArrivalSteps = 480;
            const int settleWarmupSteps = 30;
            const int settleMeasureSteps = 30;

            var sampleSteps = new[] { 20, 35, 50, 65, 80 };
            var sampleCursor = 0;
            var groundFinalSampleProgress = 0f;
            var surfaceFinalSampleProgress = 0f;
            var airFinalSampleProgress = 0f;

            var groundWorstMinPair = float.MaxValue;
            var groundWorstMeanNearest = float.MaxValue;
            var groundWorstSpread = float.MaxValue;
            var surfaceWorstMinPair = float.MaxValue;
            var surfaceWorstMeanNearest = float.MaxValue;
            var surfaceWorstSpread = float.MaxValue;
            var airWorstMinPair = float.MaxValue;
            var airWorstMeanNearest = float.MaxValue;
            var airWorstSpread = float.MaxValue;

            var arrivalStep = -1;
            for (var step = 1; step <= maxArrivalSteps; step++)
            {
                controller.StepSimulation(FixedSimStep);

                if (sampleCursor < sampleSteps.Length && step == sampleSteps[sampleCursor])
                {
                    sampleCursor++;
                    ComputeCrowdSpreadMetrics(
                        controller,
                        LocomotionMode.Ground,
                        out var gMin,
                        out var gNearest,
                        out var gSpread
                    );
                    ComputeCrowdSpreadMetrics(
                        controller,
                        LocomotionMode.Surface,
                        out var sMin,
                        out var sNearest,
                        out var sSpread
                    );
                    ComputeCrowdSpreadMetrics(
                        controller,
                        LocomotionMode.Air,
                        out var aMin,
                        out var aNearest,
                        out var aSpread
                    );

                    groundWorstMinPair = Mathf.Min(groundWorstMinPair, gMin);
                    groundWorstMeanNearest = Mathf.Min(groundWorstMeanNearest, gNearest);
                    groundWorstSpread = Mathf.Min(groundWorstSpread, gSpread);
                    surfaceWorstMinPair = Mathf.Min(surfaceWorstMinPair, sMin);
                    surfaceWorstMeanNearest = Mathf.Min(surfaceWorstMeanNearest, sNearest);
                    surfaceWorstSpread = Mathf.Min(surfaceWorstSpread, sSpread);
                    airWorstMinPair = Mathf.Min(airWorstMinPair, aMin);
                    airWorstMeanNearest = Mathf.Min(airWorstMeanNearest, aNearest);
                    airWorstSpread = Mathf.Min(airWorstSpread, aSpread);

                    if (sampleCursor == sampleSteps.Length)
                    {
                        groundFinalSampleProgress = Vector3.Distance(
                            ComputeCrowdCentroid(controller, LocomotionMode.Ground),
                            PathfindingDemoConstants.GroundStartCenter
                        );
                        surfaceFinalSampleProgress = Vector3.Distance(
                            ComputeCrowdCentroid(controller, LocomotionMode.Surface),
                            PathfindingDemoConstants.SurfaceStartCenter
                        );
                        airFinalSampleProgress = Vector3.Distance(
                            ComputeCrowdCentroid(controller, LocomotionMode.Air),
                            PathfindingDemoConstants.AirStartCenter
                        );
                    }

                    TestContext.WriteLine(
                        $"[CrowdSeparation] step={step} Ground(min={gMin:F3},nn={gNearest:F3},spread={gSpread:F3}) "
                            + $"Surface(min={sMin:F3},nn={sNearest:F3},spread={sSpread:F3}) "
                            + $"Air(min={aMin:F3},nn={aNearest:F3},spread={aSpread:F3})"
                    );
                }

                if (
                    arrivalStep < 0
                    && controller.CountArrived(LocomotionMode.Ground) == PathfindingDemoConstants.AgentsPerMode
                    && controller.CountArrived(LocomotionMode.Surface) == PathfindingDemoConstants.AgentsPerMode
                    && controller.CountArrived(LocomotionMode.Air) == PathfindingDemoConstants.AgentsPerMode
                )
                {
                    arrivalStep = step;
                    break;
                }
            }

            Assert.That(
                arrivalStep,
                Is.GreaterThan(0),
                $"All modes must arrive within {maxArrivalSteps} steps. "
                    + $"Arrived G={controller.CountArrived(LocomotionMode.Ground)}, "
                    + $"S={controller.CountArrived(LocomotionMode.Surface)}, "
                    + $"A={controller.CountArrived(LocomotionMode.Air)}"
            );

            Assert.That(sampleCursor, Is.EqualTo(sampleSteps.Length), "All open-area travel samples must execute.");
            Assert.That(
                groundFinalSampleProgress,
                Is.GreaterThanOrEqualTo(minOpenTravelProgressMeters),
                "Ground must have traveled away from start during open-area sampling."
            );
            Assert.That(
                surfaceFinalSampleProgress,
                Is.GreaterThanOrEqualTo(minOpenTravelProgressMeters),
                "Surface must have traveled away from start during open-area sampling."
            );
            Assert.That(
                airFinalSampleProgress,
                Is.GreaterThanOrEqualTo(minOpenTravelProgressMeters),
                "Air must have traveled away from start during open-area sampling."
            );

            for (var s = 0; s < settleWarmupSteps; s++)
            {
                controller.StepSimulation(FixedSimStep);
            }

            var prevGround = SnapshotPositions(controller, LocomotionMode.Ground);
            var prevSurface = SnapshotPositions(controller, LocomotionMode.Surface);
            var prevAir = SnapshotPositions(controller, LocomotionMode.Air);
            var cumGround = new float[prevGround.Length];
            var cumSurface = new float[prevSurface.Length];
            var cumAir = new float[prevAir.Length];
            var maxStepDispGround = 0f;
            var maxStepDispSurface = 0f;
            var maxStepDispAir = 0f;

            for (var s = 0; s < settleMeasureSteps; s++)
            {
                controller.StepSimulation(FixedSimStep);
                maxStepDispGround = Mathf.Max(
                    maxStepDispGround,
                    ComputeMaxStepDisplacementAndUpdate(controller, LocomotionMode.Ground, prevGround, cumGround)
                );
                maxStepDispSurface = Mathf.Max(
                    maxStepDispSurface,
                    ComputeMaxStepDisplacementAndUpdate(controller, LocomotionMode.Surface, prevSurface, cumSurface)
                );
                maxStepDispAir = Mathf.Max(
                    maxStepDispAir,
                    ComputeMaxStepDisplacementAndUpdate(controller, LocomotionMode.Air, prevAir, cumAir)
                );
            }

            var maxCumDispGround = cumGround.Max();
            var maxCumDispSurface = cumSurface.Max();
            var maxCumDispAir = cumAir.Max();

            ComputeCrowdSpreadMetrics(controller, LocomotionMode.Ground, out var gSettledMin, out _, out _);
            ComputeCrowdSpreadMetrics(controller, LocomotionMode.Surface, out var sSettledMin, out _, out _);
            ComputeCrowdSpreadMetrics(controller, LocomotionMode.Air, out var aSettledMin, out _, out _);
            var crossModeMinSettled = ComputeMinCrossModePairDistance(controller);

            TestContext.WriteLine(
                $"[CrowdSeparation] arrivalStep={arrivalStep} "
                    + $"openWorst Ground(min={groundWorstMinPair:F3},nn={groundWorstMeanNearest:F3},spread={groundWorstSpread:F3}) "
                    + $"Surface(min={surfaceWorstMinPair:F3},nn={surfaceWorstMeanNearest:F3},spread={surfaceWorstSpread:F3}) "
                    + $"Air(min={airWorstMinPair:F3},nn={airWorstMeanNearest:F3},spread={airWorstSpread:F3}) "
                    + $"settledMinPair(G={gSettledMin:F3},S={sSettledMin:F3},A={aSettledMin:F3},cross={crossModeMinSettled:F3}) "
                    + $"settledMaxStepDisp(G={maxStepDispGround:F4},S={maxStepDispSurface:F4},A={maxStepDispAir:F4}) "
                    + $"settledMaxCumDisp(G={maxCumDispGround:F4},S={maxCumDispSurface:F4},A={maxCumDispAir:F4})"
            );

            Assert.That(groundWorstMinPair, Is.GreaterThanOrEqualTo(minOpenPairDistanceMeters), "Ground open min pair");
            Assert.That(
                surfaceWorstMinPair,
                Is.GreaterThanOrEqualTo(minOpenPairDistanceMeters),
                "Surface open min pair"
            );
            Assert.That(airWorstMinPair, Is.GreaterThanOrEqualTo(minOpenPairDistanceMeters), "Air open min pair");

            Assert.That(
                groundWorstMeanNearest,
                Is.GreaterThanOrEqualTo(minOpenNearestNeighborMeters),
                "Ground open mean nearest neighbor"
            );
            Assert.That(
                surfaceWorstMeanNearest,
                Is.GreaterThanOrEqualTo(minOpenNearestNeighborMeters),
                "Surface open mean nearest neighbor"
            );
            Assert.That(
                airWorstMeanNearest,
                Is.GreaterThanOrEqualTo(minOpenNearestNeighborMeters),
                "Air open mean nearest neighbor"
            );

            Assert.That(groundWorstSpread, Is.GreaterThanOrEqualTo(minOpenSpreadMeters), "Ground open spread");
            Assert.That(surfaceWorstSpread, Is.GreaterThanOrEqualTo(minOpenSpreadMeters), "Surface open spread");
            Assert.That(airWorstSpread, Is.GreaterThanOrEqualTo(minOpenSpreadMeters), "Air open spread");

            Assert.That(gSettledMin, Is.GreaterThanOrEqualTo(minSettledPairDistanceMeters), "Ground settled min pair");
            Assert.That(sSettledMin, Is.GreaterThanOrEqualTo(minSettledPairDistanceMeters), "Surface settled min pair");
            Assert.That(aSettledMin, Is.GreaterThanOrEqualTo(minSettledPairDistanceMeters), "Air settled min pair");

            Assert.That(
                maxStepDispGround,
                Is.LessThanOrEqualTo(maxSettledStepDisplacementMeters),
                "Ground settled oscillation"
            );
            Assert.That(
                maxStepDispSurface,
                Is.LessThanOrEqualTo(maxSettledStepDisplacementMeters),
                "Surface settled oscillation"
            );
            Assert.That(
                maxStepDispAir,
                Is.LessThanOrEqualTo(maxSettledStepDisplacementMeters),
                "Air settled oscillation"
            );

            Assert.That(
                maxCumDispGround,
                Is.LessThanOrEqualTo(maxSettledCumulativeDisplacementMeters),
                "Ground settled cumulative drift"
            );
            Assert.That(
                maxCumDispSurface,
                Is.LessThanOrEqualTo(maxSettledCumulativeDisplacementMeters),
                "Surface settled cumulative drift"
            );
            Assert.That(
                maxCumDispAir,
                Is.LessThanOrEqualTo(maxSettledCumulativeDisplacementMeters),
                "Air settled cumulative drift"
            );

            Assert.That(
                controller.CountArrived(LocomotionMode.Ground),
                Is.EqualTo(PathfindingDemoConstants.AgentsPerMode),
                "Ground agents must still be inside the arrival circle after settling."
            );
            Assert.That(
                controller.CountArrived(LocomotionMode.Surface),
                Is.EqualTo(PathfindingDemoConstants.AgentsPerMode),
                "Surface agents must still be inside the arrival circle after settling."
            );
            Assert.That(
                controller.CountArrived(LocomotionMode.Air),
                Is.EqualTo(PathfindingDemoConstants.AgentsPerMode),
                "Air agents must still be inside the arrival circle after settling."
            );

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_TerrainMaterials_UseKenneyPrototypeTextures()
        {
            yield return LoadDemoScene();

            var terrainRoot = GameObject.Find("TerrainRoot");
            Assert.That(terrainRoot, Is.Not.Null, "TerrainRoot must exist in demo scene.");

            var renderers = terrainRoot.GetComponentsInChildren<MeshRenderer>(includeInactive: false);
            Assert.That(renderers.Length, Is.GreaterThanOrEqualTo(15));

            var uniqueMaterials = new HashSet<Material>();
            foreach (var r in renderers)
            {
                Assert.That(r.sharedMaterial, Is.Not.Null, $"Terrain '{r.name}' must have a material.");
                uniqueMaterials.Add(r.sharedMaterial);
            }

            Assert.That(uniqueMaterials.Count, Is.GreaterThanOrEqualTo(6), "All 6 terrain materials must be used.");
            foreach (var mat in uniqueMaterials)
            {
                var baseMap = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : mat.mainTexture;
                Assert.That(
                    baseMap,
                    Is.Not.Null,
                    $"Terrain material '{mat.name}' must have a Prototype Textures _BaseMap assigned."
                );
                Assert.That(
                    baseMap.name,
                    Does.StartWith("texture_"),
                    $"Terrain material '{mat.name}' texture '{baseMap.name}' must come from Kenney Prototype Textures."
                );
            }

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_UiToolkitHud_WiresControlsAndBlocksPointerHits()
        {
            yield return LoadDemoScene();

            var controller = Object.FindAnyObjectByType<PathfindingDemoController>();
            Assert.That(controller, Is.Not.Null);

            var onGuiMethod = typeof(PathfindingDemoController).GetMethod(
                "OnGUI",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );
            Assert.That(onGuiMethod, Is.Null, "PathfindingDemoController must not retain legacy IMGUI OnGUI.");

            var uiDocument = Object.FindAnyObjectByType<UIDocument>();
            Assert.That(uiDocument, Is.Not.Null, "PathfindingDemoScene must contain a UI Toolkit UIDocument.");
            Assert.That(uiDocument.panelSettings, Is.Not.Null, "UIDocument must reference PanelSettings.");
            Assert.That(uiDocument.visualTreeAsset, Is.Not.Null, "UIDocument must reference UXML.");

            var root = uiDocument.rootVisualElement;
            Assert.That(root, Is.Not.Null);
            var panel = root.Q<VisualElement>("hud-panel");
            var collapsedSection = root.Q<VisualElement>("collapsed-section");
            var expandedSection = root.Q<VisualElement>("expanded-section");
            Assert.That(panel, Is.Not.Null, "UXML must define hud-panel.");
            Assert.That(collapsedSection, Is.Not.Null);
            Assert.That(expandedSection, Is.Not.Null);

            var expectedButtons = new[]
            {
                "toggle-collapsed-button",
                "expand-button",
                "collapsed-reset-view-button",
                "preset-36-button",
                "preset-300-button",
                "preset-1000-button",
                "multi-goal-toggle-button",
                "drop-decoy-button",
                "restart-all-button",
                "reset-goal-button",
                "reset-view-button",
                "restart-ground-button",
                "restart-surface-button",
                "restart-air-button",
                "field-overlay-button",
                "candidates-toggle-button",
                "back-to-menu-button",
            };
            foreach (var buttonName in expectedButtons)
            {
                Assert.That(panel.Q<Button>(buttonName), Is.Not.Null, $"UXML HUD must contain button '{buttonName}'.");
            }

            yield return null;

            var expandedBound = panel.worldBound;
            Assert.That(
                expandedBound.width > 0f && expandedBound.height > 0f,
                Is.True,
                $"HUD panel worldBound must have non-zero size (actual: {expandedBound})."
            );

            var panelBg = panel.resolvedStyle.backgroundImage;
            Assert.That(
                panelBg.texture != null || panelBg.sprite != null,
                Is.True,
                "hud-panel backgroundImage must resolve to a Texture2D or Sprite."
            );

            var styledButtonNames = new[]
            {
                "restart-all-button",
                "restart-ground-button",
                "restart-surface-button",
                "restart-air-button",
                "back-to-menu-button",
            };
            foreach (var buttonName in styledButtonNames)
            {
                var btn = panel.Q<Button>(buttonName);
                var btnBg = btn.resolvedStyle.backgroundImage;
                Assert.That(
                    btnBg.texture != null || btnBg.sprite != null,
                    Is.True,
                    $"Button '{buttonName}' backgroundImage must resolve to a Texture2D or Sprite."
                );
            }

            var titleLabel = panel.Q<Label>("hud-title");
            var goalLabel = panel.Q<Label>("goal-label");
            var telemetryLabel = panel.Q<Label>("telemetry-label");
            var groundStatusLabel = panel.Q<Label>("ground-status-label");
            var surfaceStatusLabel = panel.Q<Label>("surface-status-label");
            var airStatusLabel = panel.Q<Label>("air-status-label");
            Assert.That(titleLabel, Is.Not.Null);
            Assert.That(titleLabel.text, Is.EqualTo("Pathfinding Demo"));
            Assert.That(goalLabel, Is.Not.Null);
            Assert.That(goalLabel.text, Does.StartWith("Goal:"));
            Assert.That(telemetryLabel, Is.Not.Null);
            Assert.That(telemetryLabel.text, Does.Contain("Step:"));
            Assert.That(groundStatusLabel, Is.Not.Null);
            Assert.That(groundStatusLabel.text, Does.Contain($"/{PathfindingDemoConstants.AgentsPerMode}"));
            Assert.That(surfaceStatusLabel, Is.Not.Null);
            Assert.That(surfaceStatusLabel.text, Does.Contain($"/{PathfindingDemoConstants.AgentsPerMode}"));
            Assert.That(airStatusLabel, Is.Not.Null);
            Assert.That(airStatusLabel.text, Does.Contain($"/{PathfindingDemoConstants.AgentsPerMode}"));

            var topLeftInsideHud = new Vector2(40f, Screen.height - 40f);
            var bottomRightOutsideHud = new Vector2(Screen.width - 20f, 20f);
            var visualTreeBound = panel.panel.visualTree.worldBound;
            var scaleX = Screen.width / Mathf.Max(1f, visualTreeBound.width);
            var scaleY = Screen.height / Mathf.Max(1f, visualTreeBound.height);
            var lowerPanelScreenPos = new Vector2(
                (expandedBound.xMin + expandedBound.xMax) * 0.5f * scaleX,
                Screen.height - (expandedBound.yMax - 24f) * scaleY
            );

            Assert.That(
                controller.IsScreenPointInsideActiveGui(topLeftInsideHud),
                Is.True,
                "Point inside UI Toolkit HUD panel must be blocked from terrain/camera input."
            );
            Assert.That(
                controller.IsScreenPointInsideActiveGui(lowerPanelScreenPos),
                Is.True,
                "Lower region of expanded HUD panel must be blocked from terrain/camera input."
            );
            Assert.That(
                controller.IsScreenPointInsideActiveGui(bottomRightOutsideHud),
                Is.False,
                "Point outside UI Toolkit HUD panel must remain free for terrain/camera input."
            );
            Assert.That(
                controller.IsScreenPointInsideActiveGui(new Vector2(-10f, Screen.height - 40f)),
                Is.False,
                "Out-of-screen point must never be treated as inside HUD."
            );

            var initialCandidates = controller.ShowCandidateRoutes;
            var candidatesButton = panel.Q<Button>("candidates-toggle-button");
            Assert.That(candidatesButton.ClassListContains("uk-pf-btn-blue"), Is.EqualTo(initialCandidates));
            Assert.That(candidatesButton.ClassListContains("uk-pf-btn-grey"), Is.EqualTo(!initialCandidates));
            SubmitButton(candidatesButton);

            yield return null;
            Assert.That(
                controller.ShowCandidateRoutes,
                Is.EqualTo(!initialCandidates),
                "Candidates toggle button must toggle candidate route visibility."
            );
            Assert.That(candidatesButton.ClassListContains("uk-pf-btn-blue"), Is.EqualTo(!initialCandidates));
            Assert.That(candidatesButton.ClassListContains("uk-pf-btn-grey"), Is.EqualTo(initialCandidates));

            var initialFieldMode = controller.FieldMode;
            var fieldButton = panel.Q<Button>("field-overlay-button");
            Assert.That(fieldButton.ClassListContains("uk-pf-btn-grey"), Is.True);
            Assert.That(fieldButton.ClassListContains("uk-pf-btn-blue"), Is.False);
            SubmitButton(fieldButton);

            yield return null;
            Assert.That(
                controller.FieldMode,
                Is.Not.EqualTo(initialFieldMode),
                "Field overlay button must cycle FieldVisualizationMode."
            );
            Assert.That(fieldButton.ClassListContains("uk-pf-btn-blue"), Is.True);
            Assert.That(fieldButton.ClassListContains("uk-pf-btn-grey"), Is.False);

            // Reset Goal button wiring & goal label sync
            var customGoal = new Vector3(12f, PathfindingDemoConstants.UpperTerraceTopY + 0.375f, 21f);
            Assert.That(controller.SetGoalWorld(customGoal), Is.True);
            Assert.That(goalLabel.text, Does.Contain("12.0"));
            SubmitButton(panel.Q<Button>("reset-goal-button"));

            yield return null;
            Assert.That(
                Vector3.Distance(controller.CurrentGoal, PathfindingDemoConstants.DefaultGoalPosition),
                Is.LessThan(0.05f),
                "Reset Goal button must restore default goal position."
            );
            Assert.That(goalLabel.text, Does.Contain($"{PathfindingDemoConstants.DefaultGoalPosition.x:F1}"));

            // Reset View button wiring
            controller.SetCameraPose(new Vector3(10f, 2f, 5f), 90f, 35f, 40f);
            SubmitButton(panel.Q<Button>("reset-view-button"));

            yield return null;
            Assert.That(
                controller.CameraRig.YawDegrees,
                Is.EqualTo(PathfindingDemoConstants.CameraDefaultYawDegrees).Within(0.05f),
                "Reset View button must restore default camera yaw."
            );
            Assert.That(
                controller.CameraRig.Distance,
                Is.EqualTo(PathfindingDemoConstants.CameraDefaultDistance).Within(0.05f),
                "Reset View button must restore default camera distance."
            );

            // Restart All button wiring
            controller.RestartAll();
            var spawnGroundPos = controller.GetAgentPosition(LocomotionMode.Ground, 0);
            var spawnSurfacePos = controller.GetAgentPosition(LocomotionMode.Surface, 0);
            var spawnAirPos = controller.GetAgentPosition(LocomotionMode.Air, 0);
            for (var i = 0; i < 40; i++)
            {
                controller.StepSimulation(FixedSimStep);
            }

            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Ground, 0), spawnGroundPos),
                Is.GreaterThan(3f)
            );
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Surface, 0), spawnSurfacePos),
                Is.GreaterThan(3f)
            );
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Air, 0), spawnAirPos),
                Is.GreaterThan(3f)
            );

            SubmitButton(panel.Q<Button>("restart-all-button"));
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Ground, 0), spawnGroundPos),
                Is.LessThan(0.05f),
                "Restart All button must reset Ground agents."
            );
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Surface, 0), spawnSurfacePos),
                Is.LessThan(0.05f),
                "Restart All button must reset Surface agents."
            );
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Air, 0), spawnAirPos),
                Is.LessThan(0.05f),
                "Restart All button must reset Air agents."
            );

            // Per-mode restart buttons wiring
            for (var i = 0; i < 40; i++)
            {
                controller.StepSimulation(FixedSimStep);
            }

            SubmitButton(panel.Q<Button>("restart-ground-button"));
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Ground, 0), spawnGroundPos),
                Is.LessThan(0.05f),
                "Restart Ground button must reset Ground agents."
            );
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Surface, 0), spawnSurfacePos),
                Is.GreaterThan(3f),
                "Restart Ground button must not reset Surface agents."
            );

            SubmitButton(panel.Q<Button>("restart-surface-button"));
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Surface, 0), spawnSurfacePos),
                Is.LessThan(0.05f),
                "Restart Surface button must reset Surface agents."
            );
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Air, 0), spawnAirPos),
                Is.GreaterThan(3f),
                "Restart Surface button must not reset Air agents."
            );

            SubmitButton(panel.Q<Button>("restart-air-button"));
            Assert.That(
                Vector3.Distance(controller.GetAgentPosition(LocomotionMode.Air, 0), spawnAirPos),
                Is.LessThan(0.05f),
                "Restart Air button must reset Air agents."
            );

            // Collapse -> lower region unblocks -> collapsed Reset View -> Expand
            Assert.That(controller.IsGuiCollapsed, Is.False);
            var collapseButton = panel.Q<Button>("toggle-collapsed-button");
            Assert.That(collapseButton.text, Is.EqualTo("[-]"));
            SubmitButton(collapseButton);

            yield return null;
            Assert.That(controller.IsGuiCollapsed, Is.True, "Collapse button must collapse HUD.");
            Assert.That(collapseButton.text, Is.EqualTo("[+]"));
            Assert.That(expandedSection.ClassListContains("uk-pf-hidden"), Is.True);
            Assert.That(collapsedSection.ClassListContains("uk-pf-hidden"), Is.False);
            Assert.That(
                controller.IsScreenPointInsideActiveGui(lowerPanelScreenPos),
                Is.False,
                "Former lower expanded panel region must no longer block pointer hits after collapsing."
            );

            controller.SetCameraPose(new Vector3(-8f, 2f, -4f), -75f, 30f, 36f);
            SubmitButton(panel.Q<Button>("collapsed-reset-view-button"));

            yield return null;
            Assert.That(
                controller.CameraRig.YawDegrees,
                Is.EqualTo(PathfindingDemoConstants.CameraDefaultYawDegrees).Within(0.05f),
                "Collapsed Reset View button must restore default camera yaw."
            );

            SubmitButton(panel.Q<Button>("expand-button"));

            yield return null;
            Assert.That(controller.IsGuiCollapsed, Is.False, "Expand button must expand HUD.");
            Assert.That(collapseButton.text, Is.EqualTo("[-]"));
            Assert.That(expandedSection.ClassListContains("uk-pf-hidden"), Is.False);
            Assert.That(collapsedSection.ClassListContains("uk-pf-hidden"), Is.True);

            // Crowd preset buttons, multi-goal toggle, and decoy button wiring
            SubmitButton(panel.Q<Button>("preset-300-button"));
            yield return null;
            Assert.That(controller.ActivePresetTotal, Is.EqualTo(PathfindingDemoConstants.PresetMediumTotal));
            Assert.That(controller.GroundAgentCount, Is.EqualTo(PathfindingDemoConstants.PresetMediumGround));
            Assert.That(controller.SurfaceAgentCount, Is.EqualTo(PathfindingDemoConstants.PresetMediumSurface));
            Assert.That(controller.AirAgentCount, Is.EqualTo(PathfindingDemoConstants.PresetMediumAir));
            Assert.That(groundStatusLabel.text, Does.Contain($"/{PathfindingDemoConstants.PresetMediumGround}"));

            SubmitButton(panel.Q<Button>("preset-1000-button"));
            yield return null;
            Assert.That(controller.ActivePresetTotal, Is.EqualTo(PathfindingDemoConstants.PresetLargeTotal));
            Assert.That(controller.GroundAgentCount, Is.EqualTo(PathfindingDemoConstants.PresetLargeGround));
            Assert.That(controller.SurfaceAgentCount, Is.EqualTo(PathfindingDemoConstants.PresetLargeSurface));
            Assert.That(controller.AirAgentCount, Is.EqualTo(PathfindingDemoConstants.PresetLargeAir));
            controller.StepSimulation(FixedSimStep);
            Assert.That(controller.CrowdWorld.ActiveAgentCount, Is.EqualTo(PathfindingDemoConstants.PresetLargeTotal));

            SubmitButton(panel.Q<Button>("preset-36-button"));
            yield return null;
            Assert.That(controller.ActivePresetTotal, Is.EqualTo(PathfindingDemoConstants.PresetSmallTotal));
            Assert.That(controller.CrowdWorld.ActiveAgentCount, Is.EqualTo(PathfindingDemoConstants.PresetSmallTotal));

            SubmitButton(panel.Q<Button>("multi-goal-toggle-button"));
            yield return null;
            Assert.That(controller.MultiGoalEnabled, Is.True);
            Assert.That(controller.CrowdWorld.ActiveGoalCount, Is.EqualTo(3));

            SubmitButton(panel.Q<Button>("drop-decoy-button"));
            yield return null;
            Assert.That(controller.IsDecoyActive, Is.True);
            Assert.That(controller.CrowdWorld.ActiveGoalCount, Is.EqualTo(4));
            Assert.That(goalLabel.text, Does.Contain("Decoy"));

            for (var i = 0; i < 180; i++)
            {
                controller.StepSimulation(FixedSimStep);
            }

            Assert.That(controller.IsDecoyActive, Is.False, "Decoy must expire automatically after duration.");
            Assert.That(controller.CrowdWorld.ActiveGoalCount, Is.EqualTo(3));

            LogAssert.NoUnexpectedReceived();
        }

        private static void SubmitButton(Button button)
        {
            Assert.That(button, Is.Not.Null);
            using var submitEvent = NavigationSubmitEvent.GetPooled();
            submitEvent.target = button;
            button.SendEvent(submitEvent);
        }

        private static void ComputeCrowdSpreadMetrics(
            PathfindingDemoController controller,
            LocomotionMode mode,
            out float minPairDistance,
            out float meanNearestNeighborDistance,
            out float meanSpreadFromCentroid
        )
        {
            var positions = new List<Vector3>(controller.ActivePresetTotal);
            controller.CopyAgentPositions(mode, positions);
            var count = positions.Count;
            minPairDistance = float.MaxValue;
            var centroid = Vector3.zero;
            for (var i = 0; i < count; i++)
            {
                centroid += positions[i];
            }

            centroid /= Mathf.Max(1, count);

            var nearestSum = 0f;
            var spreadSum = 0f;
            for (var i = 0; i < count; i++)
            {
                var p = positions[i];
                spreadSum += Vector3.Distance(p, centroid);
                var nearest = float.MaxValue;
                for (var j = 0; j < count; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    var d = Vector3.Distance(p, positions[j]);
                    if (d < nearest)
                    {
                        nearest = d;
                    }

                    if (d < minPairDistance)
                    {
                        minPairDistance = d;
                    }
                }

                nearestSum += nearest;
            }

            meanNearestNeighborDistance = nearestSum / Mathf.Max(1, count);
            meanSpreadFromCentroid = spreadSum / Mathf.Max(1, count);
        }

        private static Vector3[] SnapshotPositions(PathfindingDemoController controller, LocomotionMode mode)
        {
            var positions = new List<Vector3>(controller.ActivePresetTotal);
            controller.CopyAgentPositions(mode, positions);
            return positions.ToArray();
        }

        private static Vector3 ComputeCrowdCentroid(PathfindingDemoController controller, LocomotionMode mode)
        {
            var positions = new List<Vector3>(controller.ActivePresetTotal);
            controller.CopyAgentPositions(mode, positions);
            var centroid = Vector3.zero;
            for (var i = 0; i < positions.Count; i++)
            {
                centroid += positions[i];
            }

            return centroid / Mathf.Max(1, positions.Count);
        }

        private static float ComputeMaxStepDisplacementAndUpdate(
            PathfindingDemoController controller,
            LocomotionMode mode,
            Vector3[] previous,
            float[] cumulative
        )
        {
            var positions = new List<Vector3>(previous.Length);
            controller.CopyAgentPositions(mode, positions);
            var maxDisp = 0f;
            var count = Mathf.Min(positions.Count, previous.Length);
            for (var i = 0; i < count; i++)
            {
                var d = Vector3.Distance(positions[i], previous[i]);
                if (d > maxDisp)
                {
                    maxDisp = d;
                }

                cumulative[i] += d;
                previous[i] = positions[i];
            }

            return maxDisp;
        }

        private static float ComputeMinCrossModePairDistance(PathfindingDemoController controller)
        {
            var posG = new List<Vector3>(controller.GroundAgentCount);
            var posS = new List<Vector3>(controller.SurfaceAgentCount);
            var posA = new List<Vector3>(controller.AirAgentCount);
            controller.CopyAgentPositions(LocomotionMode.Ground, posG);
            controller.CopyAgentPositions(LocomotionMode.Surface, posS);
            controller.CopyAgentPositions(LocomotionMode.Air, posA);

            var minDist = float.MaxValue;
            minDist = Mathf.Min(minDist, ComputeMinPairBetween(posG, posS));
            minDist = Mathf.Min(minDist, ComputeMinPairBetween(posS, posA));
            minDist = Mathf.Min(minDist, ComputeMinPairBetween(posG, posA));
            return minDist;
        }

        private static float ComputeMinPairBetween(List<Vector3> posA, List<Vector3> posB)
        {
            var minDist = float.MaxValue;
            for (var i = 0; i < posA.Count; i++)
            {
                for (var j = 0; j < posB.Count; j++)
                {
                    var d = Vector3.Distance(posA[i], posB[j]);
                    if (d < minDist)
                    {
                        minDist = d;
                    }
                }
            }

            return minDist;
        }

        private static IEnumerator LoadDemoScene()
        {
#if UNITY_EDITOR
            var loadOp = EditorSceneManager.LoadSceneAsyncInPlayMode(
                DemoScenePath,
                new LoadSceneParameters(LoadSceneMode.Single)
            );
            Assert.That(loadOp, Is.Not.Null, $"Failed to start loading '{DemoScenePath}'.");
            while (!loadOp.isDone)
            {
                yield return null;
            }
#else
            Assert.Ignore("PlayMode scene load test requires Unity Editor.");
            yield break;
#endif
            yield return null;
            yield return new WaitForFixedUpdate();
        }

        private static bool PathContainsSampleInBox(
            IReadOnlyList<Vector3> path,
            float minX,
            float maxX,
            float minY,
            float maxY,
            float minZ,
            float maxZ
        )
        {
            for (var i = 0; i < path.Count; i++)
            {
                if (IsInsideBox(path[i], minX, maxX, minY, maxY, minZ, maxZ))
                {
                    return true;
                }

                if (i + 1 >= path.Count)
                {
                    continue;
                }

                var a = path[i];
                var b = path[i + 1];
                var dist = Vector3.Distance(a, b);
                var steps = Mathf.Max(1, Mathf.CeilToInt(dist / PathSampleStepMeters));
                for (var s = 1; s < steps; s++)
                {
                    var sample = Vector3.Lerp(a, b, (float)s / steps);
                    if (IsInsideBox(sample, minX, maxX, minY, maxY, minZ, maxZ))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsInsideBox(
            Vector3 p,
            float minX,
            float maxX,
            float minY,
            float maxY,
            float minZ,
            float maxZ
        )
        {
            return p.x >= minX && p.x <= maxX && p.y >= minY && p.y <= maxY && p.z >= minZ && p.z <= maxZ;
        }
    }
}
