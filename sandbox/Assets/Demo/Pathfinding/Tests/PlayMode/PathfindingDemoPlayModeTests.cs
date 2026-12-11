using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.FlowField;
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
        private const float WallClimbMinY = 1.0f;
        private const float WallClimbMaxY = 4.0f;
        private const float WallClimbZBand = 2.0f;
        private const float WallMaxHorizontalNormalY = 0.5f;
        private const float BridgeDeckMinY = 4.2f;
        private const float BridgeDeckMaxY = 5.6f;
        private const float BridgeUnderpassMaxY = 3.0f;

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
                Assert.That(pb.gameObject.isStatic, Is.True, $"Terrain '{pb.name}' must be marked static.");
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
            var groundProfile = PathfindingDemoConstants.CreateGroundProfile();
            var bridgeMinX =
                PathfindingDemoConstants.OverpassBridgeCenter.x - PathfindingDemoConstants.OverpassBridgeSize.x * 0.5f;
            var bridgeMaxX =
                PathfindingDemoConstants.OverpassBridgeCenter.x + PathfindingDemoConstants.OverpassBridgeSize.x * 0.5f;
            var bridgeMinZ =
                PathfindingDemoConstants.OverpassBridgeCenter.z - PathfindingDemoConstants.OverpassBridgeSize.z * 0.5f;
            var bridgeMaxZ =
                PathfindingDemoConstants.OverpassBridgeCenter.z + PathfindingDemoConstants.OverpassBridgeSize.z * 0.5f;

            // 1. Overpass OVER route (WestUpperLanding -> UpperTerrace across OverpassBridge)
            var overPath = new List<Vector3>(64);
            var overStatus = controller.TryFindPathImmediate(
                new Vector3(-24.0f, 4.875f, 15.75f),
                new Vector3(-3.0f, 4.875f, 15.75f),
                in groundProfile,
                overPath
            );
            Assert.That(overStatus, Is.EqualTo(PathStatus.Complete), "Overpass OVER path must be complete.");
            Assert.That(
                PathContainsSampleInBox(
                    overPath,
                    bridgeMinX,
                    bridgeMaxX,
                    BridgeDeckMinY,
                    BridgeDeckMaxY,
                    bridgeMinZ,
                    bridgeMaxZ
                ),
                Is.True,
                "Overpass OVER path must cross OverpassBridge at deck top elevation."
            );

            // 2. Overpass UNDER route (South of bridge -> North of bridge under OverpassBridge)
            var underPath = new List<Vector3>(64);
            var underStatus = controller.TryFindPathImmediate(
                new Vector3(-15.0f, 0.375f, 4.0f),
                new Vector3(-15.0f, 0.375f, 22.0f),
                in groundProfile,
                underPath
            );
            Assert.That(underStatus, Is.EqualTo(PathStatus.Complete), "Overpass UNDER path must be complete.");
            Assert.That(
                PathContainsSampleInBox(
                    underPath,
                    bridgeMinX,
                    bridgeMaxX,
                    PathfindingDemoConstants.LowerFloorTopY,
                    BridgeUnderpassMaxY,
                    bridgeMinZ,
                    bridgeMaxZ
                ),
                Is.True,
                "Overpass UNDER path must pass beneath OverpassBridge within underpass clearance height."
            );

            // 3. Verify Ground crowd traverses underpass to reach north-west lower goal
            var underGoal = new Vector3(-15.0f, 0.375f, 22.0f);
            Assert.That(controller.SetGoalWorld(underGoal), Is.True, "Underpass goal must be reachable by all modes.");
            var groundPassedUnderBridge = false;
            var requiredArrivals = PathfindingDemoConstants.AgentsPerMode / 2;
            for (var step = 0; step < MaxSimulationSteps; step++)
            {
                controller.StepSimulation(FixedSimStep);
                if (!groundPassedUnderBridge)
                {
                    var positions = controller.GroundCrowd.Positions;
                    for (var i = 0; i < positions.Length; i++)
                    {
                        var p = positions[i];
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

            Assert.That(groundPassedUnderBridge, Is.True, "Ground crowd must actually pass underneath OverpassBridge.");
            Assert.That(
                controller.CountArrived(LocomotionMode.Ground),
                Is.GreaterThanOrEqualTo(requiredArrivals),
                "Ground crowd must reach the underpass destination."
            );

            // 4. Verify Ground crowd traverses OVER OverpassBridge deck and arrives
            controller.RestartMode(LocomotionMode.Ground);
            var overDeckGoal = new Vector3(-15.0f, 4.875f, 15.75f);
            Assert.That(controller.SetGoalWorld(overDeckGoal), Is.True, "Overpass deck goal must be reachable.");
            var groundCrossedOverBridge = false;
            for (var step = 0; step < MaxSimulationSteps; step++)
            {
                controller.StepSimulation(FixedSimStep);
                if (!groundCrossedOverBridge)
                {
                    var positions = controller.GroundCrowd.Positions;
                    for (var i = 0; i < positions.Length; i++)
                    {
                        var p = positions[i];
                        if (
                            p.x >= bridgeMinX
                            && p.x <= bridgeMaxX
                            && p.z >= bridgeMinZ
                            && p.z <= bridgeMaxZ
                            && p.y >= BridgeDeckMinY
                            && p.y <= BridgeDeckMaxY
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
                "Ground crowd must actually traverse OVER OverpassBridge deck."
            );
            Assert.That(
                controller.CountArrived(LocomotionMode.Ground),
                Is.GreaterThanOrEqualTo(requiredArrivals),
                "Ground crowd must reach the overpass deck destination."
            );

            LogAssert.NoUnexpectedReceived();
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

                TestContext.WriteLine(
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

            // Structural distinctness verification on candidate waypoint sequences
            var bridgeMinX =
                PathfindingDemoConstants.OverpassBridgeCenter.x - PathfindingDemoConstants.OverpassBridgeSize.x * 0.5f;
            var bridgeMaxX =
                PathfindingDemoConstants.OverpassBridgeCenter.x + PathfindingDemoConstants.OverpassBridgeSize.x * 0.5f;
            var bridgeMinZ =
                PathfindingDemoConstants.OverpassBridgeCenter.z - PathfindingDemoConstants.OverpassBridgeSize.z * 0.5f;
            var bridgeMaxZ =
                PathfindingDemoConstants.OverpassBridgeCenter.z + PathfindingDemoConstants.OverpassBridgeSize.z * 0.5f;

            Assert.That(
                controller
                    .CandidatePaths[0]
                    .Any(p =>
                        p.x >= bridgeMinX
                        && p.x <= bridgeMaxX
                        && p.z >= bridgeMinZ
                        && p.z <= bridgeMaxZ
                        && p.y >= BridgeDeckMinY
                    ),
                Is.True,
                "Candidate 0 must cross OVER OverpassBridge."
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
                "Candidate 1 must pass UNDER OverpassBridge."
            );
            Assert.That(
                controller.CandidatePaths[2].Any(p => p.x >= 20.0f),
                Is.True,
                "Candidate 2 must route via East corridor."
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

            TestContext.WriteLine(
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
                controller.IsScreenPointInsideActiveGui(new Vector2(tapScreenPos.x, tapScreenPos.y)),
                Is.False,
                "Target screen point must be outside GUI panel."
            );

            var groundLenBefore = controller.RouteDisplayModel.GroundLengthMeters;
            var surfaceLenBefore = controller.RouteDisplayModel.SurfaceLengthMeters;
            var airLenBefore = controller.RouteDisplayModel.AirLengthMeters;
            var tapResult = controller.TryTapScreenPoint(new Vector2(tapScreenPos.x, tapScreenPos.y), camera);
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
                ToVector3(controller.GroundCrowd.GetPosition(0)),
                controller.GroundResolvedGoal
            );
            var initialSurfaceDist = Vector3.Distance(
                ToVector3(controller.SurfaceCrowd.GetPosition(0)),
                controller.SurfaceResolvedGoal
            );
            var initialAirDist = Vector3.Distance(
                ToVector3(controller.AirCrowd.GetPosition(0)),
                controller.AirResolvedGoal
            );

            for (var i = 0; i < 60; i++)
            {
                controller.StepSimulation(FixedSimStep);
            }

            Assert.That(
                Vector3.Distance(ToVector3(controller.GroundCrowd.GetPosition(0)), controller.GroundResolvedGoal),
                Is.LessThan(initialGroundDist - 1.0f),
                "Ground crowd must move toward tapped goal without pressing restart."
            );
            Assert.That(
                Vector3.Distance(ToVector3(controller.SurfaceCrowd.GetPosition(0)), controller.SurfaceResolvedGoal),
                Is.LessThan(initialSurfaceDist - 1.0f),
                "Surface crowd must move toward tapped goal without pressing restart."
            );
            Assert.That(
                Vector3.Distance(ToVector3(controller.AirCrowd.GetPosition(0)), controller.AirResolvedGoal),
                Is.LessThan(initialAirDist - 1.0f),
                "Air crowd must move toward tapped goal without pressing restart."
            );

            // 3. Layer-preserving snapping across bridge top, underpass floor, ramp, and vertical wall
            Assert.That(controller.SetGoalWorld(new Vector3(-15.0f, 4.875f, 15.75f)), Is.True);
            Assert.That(
                controller.GroundResolvedGoal.y,
                Is.GreaterThanOrEqualTo(BridgeDeckMinY),
                "Bridge top goal must stay on upper deck and never snap to lower floor."
            );

            Assert.That(controller.SetGoalWorld(new Vector3(-15.0f, 0.375f, 15.75f)), Is.True);
            Assert.That(
                controller.GroundResolvedGoal.y,
                Is.LessThanOrEqualTo(1.5f),
                "Bridge underpass goal must stay on lower floor and never snap to bridge deck."
            );

            Assert.That(controller.SetGoalWorld(new Vector3(25.5f, 2.625f, 4.5f)), Is.True);
            Assert.That(
                controller.GroundResolvedGoal.y,
                Is.InRange(1.2f, 4.0f),
                "East ramp goal must stay on ramp elevation."
            );

            var groundGoalBeforeWall = controller.GroundResolvedGoal;
            var wallGoal = new Vector3(0.0f, 2.25f, PathfindingDemoConstants.UpperWallZ - 0.375f);
            controller.SetGoalWorld(wallGoal);
            Assert.That(
                controller.SurfaceResolvedGoal.y,
                Is.InRange(1.0f, 4.0f),
                "Vertical wall goal must stay on wall height for Surface mode."
            );
            Assert.That(
                Mathf.Abs(controller.SurfaceResolvedGoal.x),
                Is.LessThan(2.0f),
                "Surface goal must actually move to front wall X=0 (not stay at previous EastRamp X=25.5)."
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

            // 6. Raycast after rotation accurately hits terrain
            var postRotateTarget = new Vector3(-15.0f, PathfindingDemoConstants.OverpassBridgeDeckTopY, 15.75f);
            controller.SetCameraPose(postRotateTarget, 125f, 40f, 45f);
            var rotatedScreen = camera.WorldToScreenPoint(postRotateTarget);
            Assert.That(rotatedScreen.z, Is.GreaterThan(0f));
            Assert.That(
                controller.TryTapScreenPoint(new Vector2(rotatedScreen.x, rotatedScreen.y), camera),
                Is.True,
                "Tap after camera rotation must raycast and set goal on visible terrain."
            );
            Assert.That(
                Vector3.Distance(
                    controller.CurrentGoal,
                    new Vector3(
                        -15.0f,
                        PathfindingDemoConstants.OverpassBridgeDeckTopY + PathfindingDemoConstants.RaycastGoalOffset,
                        15.75f
                    )
                ),
                Is.LessThan(1.5f),
                "Post-rotation tap must land on OverpassBridge deck."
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
            TestContext.WriteLine(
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

            for (var step = 0; step < MaxSimulationSteps; step++)
            {
                controller.StepSimulation(FixedSimStep);

                if (!surfaceClimbedFrontWall)
                {
                    var positions = controller.SurfaceCrowd.Positions;
                    var normals = controller.SurfaceCrowd.SurfaceNormals;
                    for (var i = 0; i < positions.Length; i++)
                    {
                        var pos = positions[i];
                        var normal = normals[i];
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
                    var airPositions = controller.AirCrowd.Positions;
                    for (var i = 0; i < airPositions.Length; i++)
                    {
                        var p = airPositions[i];
                        if (towerBounds.Contains(new Vector3(p.x, p.y, p.z)))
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

            var airBeforeGroundRestart = controller.AirCrowd.GetPosition(0);
            controller.RestartMode(LocomotionMode.Ground);
            var groundAfterReset = controller.GroundCrowd.GetPosition(0);
            Assert.That(
                Vector3.Distance(ToVector3(groundAfterReset), PathfindingDemoConstants.GroundStartCenter),
                Is.LessThan(3.5f),
                "RestartMode(Ground) must reset Ground agents near start anchor."
            );
            Assert.That(
                math.distance(controller.AirCrowd.GetPosition(0), airBeforeGroundRestart),
                Is.LessThan(0.01f),
                "RestartMode(Ground) must not reset Air agents."
            );

            controller.RestartAll();
            var airAfterReset = controller.AirCrowd.GetPosition(0);
            Assert.That(
                Vector3.Distance(ToVector3(airAfterReset), PathfindingDemoConstants.AirStartCenter),
                Is.LessThan(3.5f),
                "RestartAll must reset Air agents near start anchor."
            );

            var newGoal = new Vector3(10.0f, 4.875f, 19.5f);
            var allReachable = controller.SetGoalWorld(newGoal);
            Assert.That(allReachable, Is.True, "Valid upper terrace goal must be reachable by all modes.");
            Assert.That(Vector3.Distance(controller.CurrentGoal, newGoal), Is.LessThan(0.01f));

            // Mid-air goal: Air reaches directly, Ground resolves to nearest reachable cell
            var groundGoalBeforeMidAir = controller.GroundResolvedGoal;
            var midAirGoal = new Vector3(0.0f, 9.5f, 0.0f);
            var midAirResult = controller.SetGoalWorld(midAirGoal);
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
            Assert.That(Vector3.Distance(controller.AirResolvedGoal, midAirGoal), Is.LessThan(1.5f));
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
                // 1. Default upper terrace goal (via west stairs / bridge or ramp)
                PathfindingDemoConstants.DefaultGoalPosition,
                // 2. East ramp mid-slope goal
                new Vector3(25.5f, 2.625f, 4.5f),
                // 3. Lower floor goal near west stairs descent
                new Vector3(-18.0f, 0.375f, -6.0f),
                // 4. Bridge deck goal (climbing west stairs again)
                new Vector3(-15.0f, 4.875f, 15.75f),
                // 5. Unreachable mid-air goal (nearest reachable fallback)
                new Vector3(0.0f, 9.5f, 0.0f),
                // 6. Unreachable thick structure interior goal (AirTower interior -> nearest reachable fallback)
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

                var prevMaxDist = ComputeMaxAgentDistance(controller.GroundCrowd, resolvedGoal);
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
                        var currentMaxDist = ComputeMaxAgentDistance(controller.GroundCrowd, resolvedGoal);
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
                    $"All Ground agents must arrive on route {r} (requested={requestedGoal}, resolved={resolvedGoal}, maxDist={ComputeMaxAgentDistance(controller.GroundCrowd, resolvedGoal):F2}m)."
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
            var wallMidMinY = PathfindingDemoConstants.LowerFloorTopY + voxelSize;
            var wallMidMaxY = PathfindingDemoConstants.UpperTerraceTopY - voxelSize;
            var frontWallZTolerance = voxelSize * 2.0f;
            var airHighMinY = PathfindingDemoConstants.UpperTerraceTopY + voxelSize;
            const int minArrowsPerElevationBand = 20;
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

            visualizer.RebuildFromField(controller.GroundField, PathfindingDemoConstants.GroundColor, forcedCapArrows);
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

            visualizer.RebuildFromField(
                controller.SurfaceField,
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

            visualizer.RebuildFromField(controller.AirField, PathfindingDemoConstants.AirColor, forcedCapArrows);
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

            visualizer.RebuildFromField(
                controller.GroundField,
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

            visualizer.RebuildFromField(controller.AirField, PathfindingDemoConstants.AirColor, ultraTightCapArrows);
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

            visualizer.RebuildFromField(controller.AirField, PathfindingDemoConstants.AirColor, overMaxCapArrows);
            Assert.That(visualizer.RenderedArrowCount, Is.InRange(1, PathfindingFieldVisualizer.MaxArrowCount));

            visualizer.RebuildFromField(controller.GroundField, PathfindingDemoConstants.GroundColor, 0);
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(0));
            Assert.That(meshRenderer.enabled, Is.False);

            visualizer.RebuildFromField(controller.GroundField, PathfindingDemoConstants.GroundColor, -1);
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(0));
            Assert.That(meshRenderer.enabled, Is.False);

            controller.SetFieldVisualization(FieldVisualizationMode.Off);
            Assert.That(visualizer.RenderedArrowCount, Is.EqualTo(0));
            Assert.That(meshRenderer.enabled, Is.False);

            LogAssert.NoUnexpectedReceived();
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

        private static float ComputeMaxAgentDistance(FlowFieldCrowdSimulation crowd, Vector3 goal)
        {
            var positions = crowd.Positions;
            var goalF3 = (float3)goal;
            var maxDist = 0f;
            for (var i = 0; i < positions.Length; i++)
            {
                var d = math.distance(positions[i], goalF3);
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
                    ComputeCrowdSpreadMetrics(controller.GroundCrowd, out var gMin, out var gNearest, out var gSpread);
                    ComputeCrowdSpreadMetrics(controller.SurfaceCrowd, out var sMin, out var sNearest, out var sSpread);
                    ComputeCrowdSpreadMetrics(controller.AirCrowd, out var aMin, out var aNearest, out var aSpread);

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
                        groundFinalSampleProgress = math.distance(
                            ComputeCrowdCentroid(controller.GroundCrowd),
                            (float3)PathfindingDemoConstants.GroundStartCenter
                        );
                        surfaceFinalSampleProgress = math.distance(
                            ComputeCrowdCentroid(controller.SurfaceCrowd),
                            (float3)PathfindingDemoConstants.SurfaceStartCenter
                        );
                        airFinalSampleProgress = math.distance(
                            ComputeCrowdCentroid(controller.AirCrowd),
                            (float3)PathfindingDemoConstants.AirStartCenter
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

            var prevGround = SnapshotPositions(controller.GroundCrowd);
            var prevSurface = SnapshotPositions(controller.SurfaceCrowd);
            var prevAir = SnapshotPositions(controller.AirCrowd);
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
                    ComputeMaxStepDisplacementAndUpdate(controller.GroundCrowd, prevGround, cumGround)
                );
                maxStepDispSurface = Mathf.Max(
                    maxStepDispSurface,
                    ComputeMaxStepDisplacementAndUpdate(controller.SurfaceCrowd, prevSurface, cumSurface)
                );
                maxStepDispAir = Mathf.Max(
                    maxStepDispAir,
                    ComputeMaxStepDisplacementAndUpdate(controller.AirCrowd, prevAir, cumAir)
                );
            }

            var maxCumDispGround = cumGround.Max();
            var maxCumDispSurface = cumSurface.Max();
            var maxCumDispAir = cumAir.Max();

            ComputeCrowdSpreadMetrics(controller.GroundCrowd, out var gSettledMin, out _, out _);
            ComputeCrowdSpreadMetrics(controller.SurfaceCrowd, out var sSettledMin, out _, out _);
            ComputeCrowdSpreadMetrics(controller.AirCrowd, out var aSettledMin, out _, out _);
            var crossModeMinSettled = ComputeMinCrossModePairDistance(
                controller.GroundCrowd,
                controller.SurfaceCrowd,
                controller.AirCrowd
            );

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

        private static void ComputeCrowdSpreadMetrics(
            FlowFieldCrowdSimulation crowd,
            out float minPairDistance,
            out float meanNearestNeighborDistance,
            out float meanSpreadFromCentroid
        )
        {
            var positions = crowd.Positions;
            var count = positions.Length;
            minPairDistance = float.MaxValue;
            var centroid = float3.zero;
            for (var i = 0; i < count; i++)
            {
                centroid += positions[i];
            }

            centroid /= math.max(1, count);

            var nearestSum = 0f;
            var spreadSum = 0f;
            for (var i = 0; i < count; i++)
            {
                var p = positions[i];
                spreadSum += math.distance(p, centroid);
                var nearest = float.MaxValue;
                for (var j = 0; j < count; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    var d = math.distance(p, positions[j]);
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

            meanNearestNeighborDistance = nearestSum / math.max(1, count);
            meanSpreadFromCentroid = spreadSum / math.max(1, count);
        }

        private static float3[] SnapshotPositions(FlowFieldCrowdSimulation crowd)
        {
            var positions = crowd.Positions;
            var result = new float3[positions.Length];
            for (var i = 0; i < positions.Length; i++)
            {
                result[i] = positions[i];
            }

            return result;
        }

        private static float3 ComputeCrowdCentroid(FlowFieldCrowdSimulation crowd)
        {
            var positions = crowd.Positions;
            var centroid = float3.zero;
            for (var i = 0; i < positions.Length; i++)
            {
                centroid += positions[i];
            }

            return centroid / math.max(1, positions.Length);
        }

        private static float ComputeMaxStepDisplacementAndUpdate(
            FlowFieldCrowdSimulation crowd,
            float3[] previous,
            float[] cumulative
        )
        {
            var positions = crowd.Positions;
            var maxDisp = 0f;
            for (var i = 0; i < positions.Length; i++)
            {
                var d = math.distance(positions[i], previous[i]);
                if (d > maxDisp)
                {
                    maxDisp = d;
                }

                cumulative[i] += d;
                previous[i] = positions[i];
            }

            return maxDisp;
        }

        private static float ComputeMinCrossModePairDistance(
            FlowFieldCrowdSimulation a,
            FlowFieldCrowdSimulation b,
            FlowFieldCrowdSimulation c
        )
        {
            var minDist = float.MaxValue;
            minDist = Mathf.Min(minDist, ComputeMinPairBetween(a, b));
            minDist = Mathf.Min(minDist, ComputeMinPairBetween(b, c));
            minDist = Mathf.Min(minDist, ComputeMinPairBetween(a, c));
            return minDist;
        }

        private static float ComputeMinPairBetween(FlowFieldCrowdSimulation first, FlowFieldCrowdSimulation second)
        {
            var posA = first.Positions;
            var posB = second.Positions;
            var minDist = float.MaxValue;
            for (var i = 0; i < posA.Length; i++)
            {
                for (var j = 0; j < posB.Length; j++)
                {
                    var d = math.distance(posA[i], posB[j]);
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

        private static Vector3 ToVector3(float3 v)
        {
            return new Vector3(v.x, v.y, v.z);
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
                var steps = Mathf.Max(1, Mathf.CeilToInt(dist / 0.5f));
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
