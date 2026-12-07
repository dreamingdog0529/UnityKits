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

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                if (obj != null)
                {
                    UnityEngine.Object.Destroy(obj);
                }
            }

            _created.Clear();
        }

        [UnityTest]
        public IEnumerator MovingPathfindingObstacle_DetoursAndRestoresPathInPlayMode()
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

            var obsObj = new GameObject("MovingDoor");
            _created.Add(obsObj);
            obsObj.transform.position = new Vector3(4.0f, 1.25f, 3.75f);
            obsObj.transform.localScale = new Vector3(1.0f, 2.0f, 3.5f);
            obsObj.SetActive(false);
            var obstacle = obsObj.AddComponent<PathfindingObstacle>();
            obstacle.Host = host;
            obsObj.SetActive(true);

            // Wait a frame so PathfindingHost.Update() processes dirty chunks
            yield return null;
            yield return null;

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var start = new float3(1.25f, 0.75f, 3.75f);
            var goal = new float3(6.75f, 0.75f, 3.75f);
            var path = new List<PathWaypoint>();

            Assert.That(host.World.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            var maxDetour = 0f;
            foreach (var wp in path)
            {
                maxDetour = math.max(maxDetour, math.abs(wp.Position.Z - 3.75f));
            }

            Assert.That(maxDetour, Is.GreaterThan(1.4f), "Path should detour around door");

            // Move the door out of the way
            obsObj.transform.position = new Vector3(4.0f, 1.25f, 7.25f);
            yield return null;
            yield return null;

            Assert.That(host.World.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            var maxAfterOpen = 0f;
            foreach (var wp in path)
            {
                maxAfterOpen = math.max(maxAfterOpen, math.abs(wp.Position.Z - 3.75f));
            }

            Assert.That(maxAfterOpen, Is.LessThan(0.6f), "Path should straighten after door moves");
        }
    }
}
