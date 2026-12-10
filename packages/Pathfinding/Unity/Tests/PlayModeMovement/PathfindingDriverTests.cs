using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Movement;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;
using UnityKits.Pathfinding.Movement;
using DotsBoxCollider = Unity.Physics.BoxCollider;
using DotsCollider = Unity.Physics.Collider;
using DotsMaterial = Unity.Physics.Material;

namespace UnityKits.Pathfinding.Tests
{
    public sealed partial class PathfindingDriverTests
    {
        private static readonly List<BlobAssetReference<DotsCollider>> s_PendingDisposeBlobs = new();
        private static bool s_QuittingHookRegistered;

        private readonly List<UnityEngine.Object> _created = new();
        private readonly List<Entity> _entities = new();
        private readonly List<BlobAssetReference<DotsCollider>> _blobs = new();

        [OnEnteringPlayMode]
        private static void RegisterCleanup()
        {
            DisposeAllPendingBlobs();
            if (!s_QuittingHookRegistered)
            {
                s_QuittingHookRegistered = true;
                Application.quitting += DisposeAllPendingBlobs;
            }
        }

        [OnExitingPlayMode]
        private static void CleanupOnExitingPlayMode()
        {
            DisposeAllPendingBlobs();
        }

        [OnCodeUnloading]
        private static void CleanupOnCodeUnloading()
        {
            DisposeAllPendingBlobs();
            if (s_QuittingHookRegistered)
            {
                Application.quitting -= DisposeAllPendingBlobs;
                s_QuittingHookRegistered = false;
            }
        }

        private static void DisposeAllPendingBlobs()
        {
            try
            {
                for (var i = 0; i < s_PendingDisposeBlobs.Count; i++)
                {
                    if (s_PendingDisposeBlobs[i].IsCreated)
                    {
                        s_PendingDisposeBlobs[i].Dispose();
                    }
                }
            }
            finally
            {
                s_PendingDisposeBlobs.Clear();
            }
        }

        private static IEnumerator WaitForPendingPaths(PathfindingHost host, int maxFrames = 10)
        {
            for (var i = 0; i < maxFrames && host != null && host.HasWorld && host.World.PendingRequestCount > 0; i++)
            {
                yield return null;
            }

            if (host != null && host.HasWorld)
            {
                Assert.That(
                    host.World.PendingRequestCount,
                    Is.EqualTo(0),
                    "Pending path requests should resolve within the initial frame budget"
                );
            }
        }

        private void CreateDotsFloor(string name, Vector3 position, Vector3 size)
        {
            var floor = new GameObject(name);
            _created.Add(floor);
            floor.transform.position = position;
            floor.AddComponent<UnityEngine.BoxCollider>().size = size;

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                return;
            }

            MovementFixedStepSync.SyncToUnityFixedDeltaTime(world, UnityEngine.Time.fixedDeltaTime);
            var em = world.EntityManager;
            var blob = DotsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = float3.zero,
                    Orientation = quaternion.identity,
                    Size = math.max(new float3(0.001f), (float3)size),
                    BevelRadius = 0f,
                },
                new CollisionFilter
                {
                    BelongsTo = 1u,
                    CollidesWith = ~0u,
                    GroupIndex = 0,
                },
                DotsMaterial.Default
            );
            _blobs.Add(blob);

            var pos = (float3)position;
            var entity = em.CreateEntity();
            em.AddComponentData(entity, LocalTransform.FromPositionRotation(pos, quaternion.identity));
            em.AddComponentData(
                entity,
                new LocalToWorld { Value = float4x4.TRS(pos, quaternion.identity, new float3(1f)) }
            );
            em.AddComponentData(entity, new PhysicsCollider { Value = blob });
            em.AddSharedComponent(entity, new PhysicsWorldIndex());
            _entities.Add(entity);
        }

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

            var world = World.DefaultGameObjectInjectionWorld;
            if (world != null && world.IsCreated)
            {
                var em = world.EntityManager;
                em.CompleteAllTrackedJobs();
                for (var i = _entities.Count - 1; i >= 0; i--)
                {
                    if (em.Exists(_entities[i]))
                    {
                        em.DestroyEntity(_entities[i]);
                    }
                }
            }

            _entities.Clear();
            for (var i = _blobs.Count - 1; i >= 0; i--)
            {
                if (_blobs[i].IsCreated)
                {
                    s_PendingDisposeBlobs.Add(_blobs[i]);
                }
            }

            _blobs.Clear();
        }

        [UnityTest]
        public IEnumerator PathfindingDriver_DrivesCharacterMotorToDestination()
        {
            CreateDotsFloor("DriverFloor", new Vector3(4f, -0.25f, 4f), new Vector3(16f, 0.5f, 16f));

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
            agentObj.transform.position = new Vector3(1.5f, 1.0f, 4.0f);
            var motor = agentObj.AddComponent<CharacterMotor>();
            var driver = agentObj.AddComponent<PathfindingDriver>();
            driver.Host = host;
            driver.Motor = motor;

            var startX = motor.Position.x;
            driver.SetDestination(new Vector3(6.0f, 0.25f, 4.0f));
            Assert.That(driver.IsNavigating, Is.True);
            yield return WaitForPendingPaths(host);

            for (var i = 0; i < 60; i++)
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
            CreateDotsFloor("AvoidanceFloor", new Vector3(4f, -0.25f, 4f), new Vector3(16f, 0.5f, 16f));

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
            agentAObj.transform.position = new Vector3(1.5f, 1.0f, 4.05f);
            var motorA = agentAObj.AddComponent<CharacterMotor>();
            var driverA = agentAObj.AddComponent<PathfindingDriver>();
            driverA.Host = host;
            driverA.Motor = motorA;
            driverA.UseAvoidance = true;

            var agentBObj = new GameObject("AgentB");
            _created.Add(agentBObj);
            agentBObj.transform.position = new Vector3(6.5f, 1.0f, 3.95f);
            var motorB = agentBObj.AddComponent<CharacterMotor>();
            var driverB = agentBObj.AddComponent<PathfindingDriver>();
            driverB.Host = host;
            driverB.Motor = motorB;
            driverB.UseAvoidance = true;

            var destA = new Vector3(6.5f, 0.25f, 4.0f);
            var destB = new Vector3(1.5f, 0.25f, 4.0f);
            driverA.SetDestination(destA);
            driverB.SetDestination(destB);

            Assert.That(host.World.Avoidance.ActiveAgentCount, Is.EqualTo(2));
            yield return WaitForPendingPaths(host);

            var minSeparation = float.MaxValue;
            var minAllowedSeparation = Mathf.Max(0.35f, (motorA.Settings.Radius + motorB.Settings.Radius) * 0.6f);
            for (var i = 0; i < 500; i++)
            {
                yield return new WaitForFixedUpdate();
                var sep = Vector2.Distance(
                    new Vector2(motorA.Position.x, motorA.Position.z),
                    new Vector2(motorB.Position.x, motorB.Position.z)
                );
                minSeparation = Mathf.Min(minSeparation, sep);
                if (!driverA.IsNavigating && !driverB.IsNavigating)
                {
                    break;
                }
            }

            Assert.That(
                motorA.Position.x,
                Is.GreaterThan(motorB.Position.x),
                "Agent A and Agent B should actually cross past each other in the corridor"
            );
            var finalDistA = Vector2.Distance(
                new Vector2(motorA.Position.x, motorA.Position.z),
                new Vector2(destA.x, destA.z)
            );
            var finalDistB = Vector2.Distance(
                new Vector2(motorB.Position.x, motorB.Position.z),
                new Vector2(destB.x, destB.z)
            );
            Assert.That(
                finalDistA,
                Is.LessThan(1.0f),
                $"Agent A should reach destination (dist={finalDistA:F2}m, posA={motorA.Position}, posB={motorB.Position}, navA={driverA.IsNavigating}, navB={driverB.IsNavigating})"
            );
            Assert.That(finalDistB, Is.LessThan(1.0f), $"Agent B should reach destination (dist={finalDistB:F2}m)");
            Assert.That(
                minSeparation,
                Is.GreaterThan(minAllowedSeparation),
                $"Agents should maintain separation while passing (minSeparation={minSeparation:F2}m, threshold={minAllowedSeparation:F2}m)"
            );

            driverA.Stop();
            driverB.Stop();
        }

        [UnityTest]
        public IEnumerator DriverDetoursAroundHighCostAreaVolume()
        {
            const byte hazardArea = 2;
            CreateDotsFloor("AreaFloor", new Vector3(4f, -0.25f, 4f), new Vector3(16f, 0.5f, 16f));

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
            agentObj.transform.position = new Vector3(1.5f, 1.0f, 4.0f);
            var motor = agentObj.AddComponent<CharacterMotor>();
            var driver = agentObj.AddComponent<PathfindingDriver>();
            driver.Host = host;
            driver.Motor = motor;
            driver.SetProfile(AgentProfile.Ground().WithAreaCost(hazardArea, 35f));

            var dest = new Vector3(6.5f, 0.25f, 4.0f);
            driver.SetDestination(dest);
            yield return WaitForPendingPaths(host);

            var maxLateralOffset = 0f;
            var enteredHazardCore = false;
            for (var i = 0; i < 400; i++)
            {
                yield return new WaitForFixedUpdate();
                var dx = Mathf.Abs(motor.Position.x - 4.0f);
                var dz = Mathf.Abs(motor.Position.z - 4.0f);
                maxLateralOffset = Mathf.Max(maxLateralOffset, dz);
                if (dx < 0.7f && dz < 0.7f)
                {
                    enteredHazardCore = true;
                }

                if (!driver.IsNavigating)
                {
                    break;
                }
            }

            Assert.That(
                maxLateralOffset,
                Is.GreaterThan(1.1f),
                $"CharacterMotor driven by PathfindingDriver should detour outside the high-cost area volume (maxLateralOffset={maxLateralOffset:F2}m)"
            );
            Assert.That(enteredHazardCore, Is.False, "Agent should not cut through the core of the hazard area volume");
            var finalDist = Vector2.Distance(
                new Vector2(motor.Position.x, motor.Position.z),
                new Vector2(dest.x, dest.z)
            );
            Assert.That(
                finalDist,
                Is.LessThan(1.0f),
                $"Agent should reach destination after detouring around hazard (dist={finalDist:F2}m)"
            );
            driver.Stop();
        }

        [UnityTest]
        public IEnumerator DynamicUseAvoidanceToggleAndRepeatedStopOrArrival_DoNotLeakSlots()
        {
            CreateDotsFloor("SlotLeakFloor", new Vector3(4f, -0.25f, 4f), new Vector3(16f, 0.5f, 16f));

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

            var agentObj = new GameObject("ToggleAgent");
            _created.Add(agentObj);
            agentObj.transform.position = new Vector3(2.0f, 1.0f, 4.0f);
            var motor = agentObj.AddComponent<CharacterMotor>();
            var driver = agentObj.AddComponent<PathfindingDriver>();
            driver.Host = host;
            driver.Motor = motor;
            driver.UseAvoidance = true;

            Assert.That(host.World.Avoidance.ActiveAgentCount, Is.EqualTo(1));

            // Dynamically disabling avoidance should immediately unregister the avoidance agent
            driver.UseAvoidance = false;
            Assert.That(
                host.World.Avoidance.ActiveAgentCount,
                Is.EqualTo(0),
                "Setting UseAvoidance = false should reduce Avoidance.ActiveAgentCount"
            );

            // Re-enabling should register a single slot again
            driver.UseAvoidance = true;
            Assert.That(host.World.Avoidance.ActiveAgentCount, Is.EqualTo(1));

            // Repeated SetDestination + Stop beyond InitialRequestSlotCapacity (256) should not leak slots
            for (var i = 0; i < 300; i++)
            {
                driver.SetDestination(new Vector3(6.0f, 0.25f, 4.0f));
                driver.Stop();
            }

            host.World.Tick();
            Assert.That(driver.IsNavigating, Is.False);
            Assert.That(
                host.World.PendingRequestCount,
                Is.EqualTo(0),
                "PendingRequestCount should be 0 after repeated SetDestination/Stop cycles"
            );
            Assert.That(
                host.World.Avoidance.ActiveAgentCount,
                Is.EqualTo(1),
                "Avoidance agent count should not grow across repeated SetDestination/Stop cycles"
            );

            // Drive to a short destination until arrival and verify no slot leak on arrival
            var shortDest = new Vector3(3.0f, 0.25f, 4.0f);
            driver.SetDestination(shortDest);
            yield return WaitForPendingPaths(host);
            for (var i = 0; i < 120 && driver.IsNavigating; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(driver.IsNavigating, Is.False, "Driver should finish navigating upon arrival");
            var arrivalDist = Vector2.Distance(
                new Vector2(motor.Position.x, motor.Position.z),
                new Vector2(shortDest.x, shortDest.z)
            );
            Assert.That(
                arrivalDist,
                Is.LessThan(1.0f),
                $"Driver should arrive near destination rather than aborting (dist={arrivalDist:F2}m)"
            );
            host.World.Tick();
            Assert.That(host.World.PendingRequestCount, Is.EqualTo(0), "PendingRequestCount should be 0 after arrival");
            Assert.That(
                host.World.Avoidance.ActiveAgentCount,
                Is.EqualTo(1),
                "Avoidance agent count should remain 1 after arrival"
            );

            // Disabling the driver GameObject should clean up its avoidance registration
            agentObj.SetActive(false);
            Assert.That(
                host.World.Avoidance.ActiveAgentCount,
                Is.EqualTo(0),
                "Disabling PathfindingDriver should unregister its avoidance slot"
            );
        }

        [UnityTest]
        public IEnumerator PathfindingDriver_FineVoxelSize_ReachesDestination()
        {
            const float voxelSize = 0.1f;
            CreateDotsFloor("FineVoxelFloor", new Vector3(3.2f, -0.5f, 1.6f), new Vector3(8f, 1.0f, 5f));

            var asset = ScriptableObject.CreateInstance<NavigationVolumeAsset>();
            _created.Add(asset);
            using (
                var baked = new VoxelVolumeData(
                    voxelSize,
                    new float3(0f, -voxelSize, 0f),
                    new int3(0, 0, 0),
                    new int3(3, 1, 1)
                )
            )
            {
                baked.SetStaticBox(new int3(0, 0, 0), new int3(63, 0, 31), VoxelOccupancy.SolidStatic);
                baked.RebuildAllDerivedFields();
                asset.SaveFrom(baked);
            }

            var hostObj = new GameObject("Host");
            _created.Add(hostObj);
            var host = hostObj.AddComponent<PathfindingHost>();
            host.InitializeFromAsset(asset);
            Assert.That(host.World.VoxelSize, Is.EqualTo(voxelSize));

            var agentObj = new GameObject("FineVoxelAgent");
            _created.Add(agentObj);
            agentObj.transform.position = new Vector3(1.0f, 1.0f, 1.6f);
            var motor = agentObj.AddComponent<CharacterMotor>();
            var driver = agentObj.AddComponent<PathfindingDriver>();
            driver.Host = host;
            driver.Motor = motor;
            driver.UseAvoidance = true;

            Assert.That(motor.CurrentHeight, Is.EqualTo(motor.Settings.Height).Within(1e-4f));

            var dest = new Vector3(4.5f, voxelSize * 0.5f, 1.6f);
            driver.SetDestination(dest);
            Assert.That(driver.IsNavigating, Is.True);
            yield return WaitForPendingPaths(host);

            for (var i = 0; i < 400 && driver.IsNavigating; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(
                driver.IsNavigating,
                Is.False,
                "PathfindingDriver should finish navigating upon reaching the destination on a fine VoxelSize volume"
            );
            var finalDist = Vector2.Distance(
                new Vector2(motor.Position.x, motor.Position.z),
                new Vector2(dest.x, dest.z)
            );
            Assert.That(
                finalDist,
                Is.LessThan(0.8f),
                $"Agent should reach destination on VoxelSize={voxelSize} volume (dist={finalDist:F2}m, pos={motor.Position})"
            );

            driver.Stop();
        }
    }
}
