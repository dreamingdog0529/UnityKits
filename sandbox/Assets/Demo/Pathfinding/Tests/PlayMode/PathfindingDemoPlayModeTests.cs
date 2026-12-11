using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.Pathfinding;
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
        private const int MaxSimulationSteps = 500;
        private const float WestElevatedCorridorMaxX = -6.0f;
        private const float WestElevatedCorridorMinY = 1.5f;
        private const float WestElevatedCorridorMinZ = 0.0f;
        private const float WallClimbMinY = 1.0f;
        private const float WallClimbMaxY = 3.5f;
        private const float WallClimbZBand = 1.5f;
        private const float WallMaxHorizontalNormalY = 0.5f;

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

            var groundLength = ComputePathLength(controller.GroundPath);
            var surfaceLength = ComputePathLength(controller.SurfacePath);
            var airLength = ComputePathLength(controller.AirPath);

            Assert.That(
                groundLength,
                Is.GreaterThan(airLength * 1.25f),
                $"Ground detour path ({groundLength:F2}m) must be clearly longer than Air path ({airLength:F2}m)."
            );
            Assert.That(
                groundLength,
                Is.GreaterThan(surfaceLength * 1.15f),
                $"Ground detour path ({groundLength:F2}m) must be longer than Surface wall-climb path ({surfaceLength:F2}m)."
            );
            Assert.That(
                controller.GroundPath.Any(p =>
                    p.x < WestElevatedCorridorMaxX && p.y > WestElevatedCorridorMinY && p.z > WestElevatedCorridorMinZ
                ),
                Is.True,
                "Ground path must ascend via the west elevated corridor (stairs/ramp/overpass)."
            );

            var groundUsedWestElevatedCorridor = false;
            var surfaceClimbedFrontWall = false;
            var airEnteredTower = false;
            var towerBounds = new Bounds(
                PathfindingDemoConstants.AirTowerCenter,
                PathfindingDemoConstants.AirTowerSize - new Vector3(0.4f, 0.4f, 0.4f)
            );

            var groundArrivalStep = -1;
            var surfaceArrivalStep = -1;
            var airArrivalStep = -1;
            var requiredArrivals = PathfindingDemoConstants.AgentsPerMode / 2;

            for (var step = 0; step < MaxSimulationSteps; step++)
            {
                controller.StepSimulation(FixedSimStep);

                if (!groundUsedWestElevatedCorridor)
                {
                    var groundPositions = controller.GroundCrowd.Positions;
                    for (var i = 0; i < groundPositions.Length; i++)
                    {
                        var p = groundPositions[i];
                        if (
                            p.x < WestElevatedCorridorMaxX
                            && p.y > WestElevatedCorridorMinY
                            && p.z > WestElevatedCorridorMinZ
                        )
                        {
                            groundUsedWestElevatedCorridor = true;
                            break;
                        }
                    }
                }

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

                if (surfaceArrivalStep < 0 && controller.CountArrived(LocomotionMode.Surface) > 0)
                {
                    surfaceArrivalStep = step;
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
                groundUsedWestElevatedCorridor,
                Is.True,
                "Ground crowd must traverse the west elevated stairs/ramp/overpass corridor."
            );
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
                Vector3.Distance(
                    new Vector3(groundAfterReset.x, groundAfterReset.y, groundAfterReset.z),
                    PathfindingDemoConstants.GroundStartCenter
                ),
                Is.LessThan(3.0f),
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
                Vector3.Distance(
                    new Vector3(airAfterReset.x, airAfterReset.y, airAfterReset.z),
                    PathfindingDemoConstants.AirStartCenter
                ),
                Is.LessThan(3.0f),
                "RestartAll must reset Air agents near start anchor."
            );

            var newGoal = new Vector3(8.0f, 4.25f, 9.5f);
            var allReachable = controller.SetGoalWorld(newGoal);
            Assert.That(allReachable, Is.True, "Valid upper terrace goal must be reachable by all modes.");
            Assert.That(Vector3.Distance(controller.CurrentGoal, newGoal), Is.LessThan(0.01f));

            // Mid-air goal: Air can reach it, but Ground cannot; Ground must keep previous goal with a status note
            var groundGoalBeforeMidAir = controller.GroundResolvedGoal;
            var midAirGoal = new Vector3(0.0f, 7.5f, 0.0f);
            var midAirResult = controller.SetGoalWorld(midAirGoal);
            Assert.That(midAirResult, Is.False, "Mid-air goal must report partial/mode-specific unreachability.");
            Assert.That(
                controller.GroundResolvedGoal,
                Is.EqualTo(groundGoalBeforeMidAir),
                "Ground must keep its previous valid goal when target is in mid-air."
            );
            Assert.That(controller.GroundNote, Is.Not.Empty, "Ground must show a status note for mid-air target.");
            Assert.That(
                Vector3.Distance(controller.AirResolvedGoal, midAirGoal),
                Is.LessThan(1.0f),
                "Air must accept the mid-air target."
            );

            // Out-of-bounds goal: all modes fail, current goal marker remains unchanged
            var goalBeforeOutside = controller.CurrentGoal;
            var outsideResult = controller.SetGoalWorld(new Vector3(100f, 100f, 100f));
            Assert.That(outsideResult, Is.False, "Out-of-bounds goal must be reported as unreachable.");
            Assert.That(
                controller.CurrentGoal,
                Is.EqualTo(goalBeforeOutside),
                "When all modes reject a goal, CurrentGoal must stay at previous valid position."
            );

            controller.ResetGoal();
            Assert.That(
                Vector3.Distance(controller.CurrentGoal, PathfindingDemoConstants.DefaultGoalPosition),
                Is.LessThan(0.01f),
                "ResetGoal must restore DefaultGoalPosition."
            );

            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Off));
            Assert.That(controller.FieldVisualizer.RenderedSegmentCount, Is.EqualTo(0));
            controller.CycleFieldVisualization();
            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Ground));
            Assert.That(controller.FieldVisualizer.RenderedSegmentCount, Is.GreaterThan(0));
            controller.CycleFieldVisualization();
            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Surface));
            Assert.That(controller.FieldVisualizer.RenderedSegmentCount, Is.GreaterThan(0));
            controller.CycleFieldVisualization();
            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Air));
            Assert.That(controller.FieldVisualizer.RenderedSegmentCount, Is.GreaterThan(0));
            controller.CycleFieldVisualization();
            Assert.That(controller.FieldMode, Is.EqualTo(FieldVisualizationMode.Off));
            Assert.That(controller.FieldVisualizer.RenderedSegmentCount, Is.EqualTo(0));

            LogAssert.NoUnexpectedReceived();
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

        private static float ComputePathLength(IReadOnlyList<Vector3> points)
        {
            var total = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                total += Vector3.Distance(points[i - 1], points[i]);
            }

            return total;
        }
    }
}
