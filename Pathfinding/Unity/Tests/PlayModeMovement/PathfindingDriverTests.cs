using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Movement;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;
using UnityKits.Pathfinding.Movement;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class PathfindingDriverTests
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
        public IEnumerator PathfindingDriver_DrivesCharacterMotorToDestination()
        {
            var floor = new GameObject("DriverFloor");
            _created.Add(floor);
            floor.transform.position = new Vector3(4f, -0.25f, 4f);
            floor.AddComponent<BoxCollider>().size = new Vector3(16f, 0.5f, 16f);

            var asset = ScriptableObject.CreateInstance<NavigationVolumeAsset>();
            _created.Add(asset);
            using (
                var baked = new VoxelVolumeData(0.5f, new float3(0f, -0.5f, 0f), new int3(0, 0, 0), new int3(0, 0, 0))
            )
            {
                baked.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
                baked.RebuildAllDerivedFields();
                asset.SaveFrom(baked);
            }

            var hostObj = new GameObject("Host");
            _created.Add(hostObj);
            var host = hostObj.AddComponent<PathfindingHost>();
            host.InitializeFromAsset(asset);

            var agentObj = new GameObject("Agent");
            _created.Add(agentObj);
            agentObj.transform.position = new Vector3(1.5f, 0.5f, 4.0f);
            var motor = agentObj.AddComponent<CharacterMotor>();
            var driver = agentObj.AddComponent<PathfindingDriver>();
            driver.Host = host;
            driver.Motor = motor;

            var startX = motor.Position.x;
            driver.SetDestination(new Vector3(6.0f, 0.25f, 4.0f));
            Assert.That(driver.IsNavigating, Is.True);

            for (var i = 0; i < 30; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(
                motor.Position.x,
                Is.GreaterThan(startX + 0.5f),
                "CharacterMotor should move toward destination driven by PathfindingDriver"
            );

            driver.Stop();
            Assert.That(driver.IsNavigating, Is.False);
        }

        [UnityTest]
        public IEnumerator TwoDriversInCorridor_PassEachOtherWithAvoidanceAndReachDestinations()
        {
            var floor = new GameObject("AvoidanceFloor");
            _created.Add(floor);
            floor.transform.position = new Vector3(4f, -0.25f, 4f);
            floor.AddComponent<BoxCollider>().size = new Vector3(16f, 0.5f, 16f);

            var asset = ScriptableObject.CreateInstance<NavigationVolumeAsset>();
            _created.Add(asset);
            using (
                var baked = new VoxelVolumeData(0.5f, new float3(0f, -0.5f, 0f), new int3(0, 0, 0), new int3(0, 0, 0))
            )
            {
                baked.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
                baked.RebuildAllDerivedFields();
                asset.SaveFrom(baked);
            }

            var hostObj = new GameObject("Host");
            _created.Add(hostObj);
            var host = hostObj.AddComponent<PathfindingHost>();
            host.InitializeFromAsset(asset);

            var agentAObj = new GameObject("AgentA");
            _created.Add(agentAObj);
            agentAObj.transform.position = new Vector3(1.5f, 0.5f, 4.0f);
            var motorA = agentAObj.AddComponent<CharacterMotor>();
            var driverA = agentAObj.AddComponent<PathfindingDriver>();
            driverA.Host = host;
            driverA.Motor = motorA;
            driverA.UseAvoidance = true;

            var agentBObj = new GameObject("AgentB");
            _created.Add(agentBObj);
            agentBObj.transform.position = new Vector3(6.5f, 0.5f, 4.0f);
            var motorB = agentBObj.AddComponent<CharacterMotor>();
            var driverB = agentBObj.AddComponent<PathfindingDriver>();
            driverB.Host = host;
            driverB.Motor = motorB;
            driverB.UseAvoidance = true;

            driverA.SetDestination(new Vector3(6.5f, 0.25f, 4.0f));
            driverB.SetDestination(new Vector3(1.5f, 0.25f, 4.0f));

            Assert.That(host.World.Avoidance.ActiveAgentCount, Is.EqualTo(2));

            for (var i = 0; i < 60; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(
                motorA.Position.x,
                Is.GreaterThan(3.0f),
                "Agent A should advance past start while avoiding Agent B"
            );
            Assert.That(
                motorB.Position.x,
                Is.LessThan(5.0f),
                "Agent B should advance past start while avoiding Agent A"
            );

            driverA.Stop();
            driverB.Stop();
        }

        [UnityTest]
        public IEnumerator DriverDetoursAroundHighCostAreaVolume()
        {
            const byte hazardArea = 2;
            var floor = new GameObject("AreaFloor");
            _created.Add(floor);
            floor.transform.position = new Vector3(4f, -0.25f, 4f);
            floor.AddComponent<BoxCollider>().size = new Vector3(16f, 0.5f, 16f);

            var asset = ScriptableObject.CreateInstance<NavigationVolumeAsset>();
            _created.Add(asset);
            using (
                var baked = new VoxelVolumeData(0.5f, new float3(0f, -0.5f, 0f), new int3(0, 0, 0), new int3(0, 0, 0))
            )
            {
                baked.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
                baked.RebuildAllDerivedFields();
                asset.SaveFrom(baked);
            }

            var hostObj = new GameObject("Host");
            _created.Add(hostObj);
            var host = hostObj.AddComponent<PathfindingHost>();
            host.InitializeFromAsset(asset);

            host.World.AddAreaVolume(
                AreaVolumeDescriptor.Box(
                    new NavVec3(4.0f, 0.5f, 4.0f),
                    new NavVec3(1.2f, 1.0f, 1.2f),
                    hazardArea,
                    priority: 10
                )
            );
            host.World.Tick();

            var agentObj = new GameObject("HazardAvoidingAgent");
            _created.Add(agentObj);
            agentObj.transform.position = new Vector3(1.5f, 0.5f, 4.0f);
            var motor = agentObj.AddComponent<CharacterMotor>();
            var driver = agentObj.AddComponent<PathfindingDriver>();
            driver.Host = host;
            driver.Motor = motor;
            driver.SetProfile(AgentProfile.Ground().WithAreaCost(hazardArea, 35f));

            driver.SetDestination(new Vector3(6.5f, 0.25f, 4.0f));

            var maxLateralOffset = 0f;
            for (var i = 0; i < 45; i++)
            {
                yield return new WaitForFixedUpdate();
                maxLateralOffset = Mathf.Max(maxLateralOffset, Mathf.Abs(motor.Position.z - 4.0f));
            }

            Assert.That(
                maxLateralOffset,
                Is.GreaterThan(0.4f),
                "CharacterMotor driven by PathfindingDriver should detour laterally around high-cost area volume"
            );
            driver.Stop();
        }
    }
}
