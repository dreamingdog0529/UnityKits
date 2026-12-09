using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class DynamicObstaclePlayModeTests
    {
        private readonly List<UnityEngine.Object> _created = new();

        [UnityTearDown]
        public IEnumerator UnityTearDown()
        {
            for (var i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    UnityEngine.Object.Destroy(_created[i]);
                }
            }

            _created.Clear();
            yield return null;
        }

        [UnityTest]
        public IEnumerator MovingPathfindingObstacle_DetoursAndRestoresPathInPlayMode()
        {
            var host = CreateFlatFloorHost();

            var obsObj = new GameObject("MovingDoor");
            _created.Add(obsObj);
            obsObj.transform.position = new Vector3(4.0f, 1.25f, 3.75f);
            obsObj.transform.localScale = new Vector3(1.0f, 2.0f, 3.5f);
            obsObj.SetActive(false);
            var obstacle = obsObj.AddComponent<PathfindingObstacle>();
            obstacle.Host = host;

            var versionBeforeEnable = host.World.WorldVersion;
            obsObj.SetActive(true);
            yield return WaitForWorldVersionChange(host, versionBeforeEnable);

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var start = new float3(1.25f, 0.75f, 3.75f);
            var goal = new float3(6.75f, 0.75f, 3.75f);
            var path = new List<PathWaypoint>();

            Assert.That(host.World.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            Assert.That(MaxLateralOffset(path, 3.75f), Is.GreaterThan(1.4f), "Path should detour around door");

            // Move the door out of the way
            var versionBeforeMove = host.World.WorldVersion;
            obsObj.transform.position = new Vector3(4.0f, 1.25f, 7.25f);
            yield return WaitForWorldVersionChange(host, versionBeforeMove);

            Assert.That(host.World.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            Assert.That(MaxLateralOffset(path, 3.75f), Is.LessThan(0.6f), "Path should straighten after door moves");
        }

        [UnityTest]
        public IEnumerator DynamicRuntimeAreaVolume_MoveAndDisable_UpdatesPathInPlayMode()
        {
            const byte hazardArea = 2;
            var host = CreateFlatFloorHost();

            var areaObj = new GameObject("DynamicHazardArea");
            _created.Add(areaObj);
            areaObj.transform.position = new Vector3(4.0f, 0.75f, 3.75f);
            areaObj.SetActive(false);
            var areaVol = areaObj.AddComponent<PathfindingAreaVolume>();
            areaVol.Host = host;
            areaVol.Mode = AreaVolumeMode.DynamicRuntime;
            areaVol.Shape = ObstacleShape.Box;
            areaVol.Size = new Vector3(2.0f, 2.0f, 3.0f);
            areaVol.AreaId = hazardArea;
            areaVol.Priority = 10;

            var versionBeforeEnable = host.World.WorldVersion;
            areaObj.SetActive(true);
            Assert.That(areaVol.Handle.IsValid, Is.True);
            yield return WaitForWorldVersionChange(host, versionBeforeEnable);

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f).WithAreaCost(hazardArea, 35f);
            var start = new float3(1.25f, 0.75f, 3.75f);
            var goal = new float3(6.75f, 0.75f, 3.75f);
            var path = new List<PathWaypoint>();

            Assert.That(host.World.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            Assert.That(
                MaxLateralOffset(path, 3.75f),
                Is.GreaterThan(1.0f),
                "Path should detour around DynamicRuntime high-cost area volume"
            );
            AssertNoHazardArea(path, hazardArea);

            // Move the area volume away from the corridor
            var versionBeforeMoveAway = host.World.WorldVersion;
            areaObj.transform.position = new Vector3(4.0f, 0.75f, 7.0f);
            yield return WaitForWorldVersionChange(host, versionBeforeMoveAway);

            Assert.That(host.World.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            Assert.That(
                MaxLateralOffset(path, 3.75f),
                Is.LessThan(0.6f),
                "Path should straighten after DynamicRuntime area volume moves away"
            );
            AssertNoHazardArea(path, hazardArea);

            // Move the area volume back onto the corridor, then disable it
            var versionBeforeMoveBack = host.World.WorldVersion;
            areaObj.transform.position = new Vector3(4.0f, 0.75f, 3.75f);
            yield return WaitForWorldVersionChange(host, versionBeforeMoveBack);

            Assert.That(host.World.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            Assert.That(
                MaxLateralOffset(path, 3.75f),
                Is.GreaterThan(1.0f),
                "Path should detour again after DynamicRuntime area volume returns"
            );

            var versionBeforeDisable = host.World.WorldVersion;
            areaObj.SetActive(false);
            Assert.That(areaVol.Handle.IsValid, Is.False);
            yield return WaitForWorldVersionChange(host, versionBeforeDisable);

            Assert.That(host.World.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            Assert.That(
                MaxLateralOffset(path, 3.75f),
                Is.LessThan(0.6f),
                "Path should straighten after DynamicRuntime area volume is disabled"
            );
            AssertNoHazardArea(path, hazardArea);
        }

        private PathfindingHost CreateFlatFloorHost()
        {
            var asset = ScriptableObject.CreateInstance<NavigationVolumeAsset>();
            _created.Add(asset);
            using (var baked = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0)))
            {
                baked.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
                baked.RebuildAllDerivedFields();
                asset.SaveFrom(baked);
            }

            var hostObj = new GameObject("PathfindingHost");
            _created.Add(hostObj);
            var host = hostObj.AddComponent<PathfindingHost>();
            host.InitializeFromAsset(asset);
            return host;
        }

        private static IEnumerator WaitForWorldVersionChange(
            PathfindingHost host,
            uint previousVersion,
            int maxFrames = 30
        )
        {
            for (var i = 0; i < maxFrames && host.World.WorldVersion == previousVersion; i++)
            {
                yield return null;
            }

            Assert.That(
                host.World.WorldVersion,
                Is.Not.EqualTo(previousVersion),
                $"WorldVersion did not advance from {previousVersion} within {maxFrames} frames"
            );
        }

        private static float MaxLateralOffset(List<PathWaypoint> path, float centerZ)
        {
            var maxDetour = 0f;
            for (var i = 0; i < path.Count; i++)
            {
                maxDetour = math.max(maxDetour, math.abs(path[i].Position.Z - centerZ));
            }

            return maxDetour;
        }

        private static void AssertNoHazardArea(List<PathWaypoint> path, byte hazardArea)
        {
            for (var i = 0; i < path.Count; i++)
            {
                Assert.That(
                    path[i].AreaId,
                    Is.Not.EqualTo(hazardArea),
                    "Detoured path should avoid waypoints inside the high-cost hazard area"
                );
            }
        }
    }
}
