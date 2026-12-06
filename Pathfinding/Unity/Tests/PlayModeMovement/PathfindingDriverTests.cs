using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Movement;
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
            using (var baked = new VoxelVolumeData(0.5f, new float3(0f, -0.5f, 0f), new int3(0, 0, 0), new int3(0, 0, 0)))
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

            Assert.That(motor.Position.x, Is.GreaterThan(startX + 0.5f), "CharacterMotor should move toward destination driven by PathfindingDriver");

            driver.Stop();
            Assert.That(driver.IsNavigating, Is.False);
        }
    }
}
