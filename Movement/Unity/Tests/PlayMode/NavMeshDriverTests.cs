using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;
using DotsBoxCollider = Unity.Physics.BoxCollider;
using DotsCollider = Unity.Physics.Collider;
using DotsMaterial = Unity.Physics.Material;

namespace UnityKits.Movement.Tests
{
    public sealed partial class NavMeshDriverTests
    {
        private static readonly List<BlobAssetReference<DotsCollider>> s_PendingDisposeBlobs =
            new List<BlobAssetReference<DotsCollider>>();
        private static bool s_QuittingHookRegistered;

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Entity> _entities = new List<Entity>();
        private readonly List<BlobAssetReference<DotsCollider>> _blobs = new List<BlobAssetReference<DotsCollider>>();
        private readonly List<NavMeshBuildSource> _navSources = new List<NavMeshBuildSource>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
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

        [Unity.Scripting.LifecycleManagement.OnCodeUnloading]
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
            for (var i = 0; i < s_PendingDisposeBlobs.Count; i++)
            {
                if (s_PendingDisposeBlobs[i].IsCreated)
                {
                    s_PendingDisposeBlobs[i].Dispose();
                }
            }

            s_PendingDisposeBlobs.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.AI.NavMesh.RemoveAllNavMeshData();
            foreach (var obj in _created)
            {
                if (obj != null)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
            }

            _created.Clear();

            var world = World.DefaultGameObjectInjectionWorld;
            if (world != null && world.IsCreated)
            {
                var em = world.EntityManager;
                em.CompleteAllTrackedJobs();
                for (var i = 0; i < _entities.Count; i++)
                {
                    if (_entities[i] != Entity.Null && em.Exists(_entities[i]))
                    {
                        em.DestroyEntity(_entities[i]);
                    }
                }
            }

            _entities.Clear();
            for (var i = 0; i < _blobs.Count; i++)
            {
                if (_blobs[i].IsCreated)
                {
                    s_PendingDisposeBlobs.Add(_blobs[i]);
                }
            }

            _blobs.Clear();
            _navSources.Clear();
        }

        private GameObject CreateBox(Vector3 position, Vector3 size)
        {
            var obj = new GameObject("Box");
            _created.Add(obj);
            obj.transform.position = position;

            var world = World.DefaultGameObjectInjectionWorld;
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
            em.AddComponentData(entity, new MovementGameObjectRef { Value = obj });
            _entities.Add(entity);

            _navSources.Add(
                new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Box,
                    size = size,
                    transform = Matrix4x4.TRS(position, Quaternion.identity, Vector3.one),
                    area = 0,
                }
            );

            return obj;
        }

        private void BuildNavMesh()
        {
            var bounds = new Bounds(Vector3.zero, new Vector3(80f, 10f, 80f));
            var settings = UnityEngine.AI.NavMesh.GetSettingsByID(0);
            var data = NavMeshBuilder.BuildNavMeshData(
                settings,
                _navSources,
                bounds,
                Vector3.zero,
                Quaternion.identity
            );
            UnityEngine.AI.NavMesh.AddNavMeshData(data);
        }

        private NavMeshDriver CreateDriver(Vector3 position, out CharacterMotor motor)
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = position;
            motor = obj.AddComponent<CharacterMotor>();
            var driver = obj.AddComponent<NavMeshDriver>();
            driver.Motor = motor;
            return driver;
        }

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator Driver_ReachesDestination_AndEmitsNavigatingChanged()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            BuildNavMesh();
            var driver = CreateDriver(new Vector3(-5f, 1f, 0f), out var motor);
            var refFrame = new GameObject("RotatedCamera");
            _created.Add(refFrame);
            refFrame.transform.rotation = Quaternion.Euler(0f, 110f, 0f);
            motor.ReferenceFrame = refFrame.transform;
            yield return WaitSteps(3);

            var events = new List<bool>();
            Action<bool> onNavigating = v => events.Add(v);
            driver.NavigatingChanged += onNavigating;

            Assert.That(driver.SetDestination(new Vector3(5f, 1f, 0f)), Is.True);
            Assert.That(driver.IsNavigating, Is.True);

            var steps = 0;
            while (driver.IsNavigating && steps < 600)
            {
                yield return new WaitForFixedUpdate();
                steps++;
            }

            driver.NavigatingChanged -= onNavigating;

            Assert.That(driver.IsNavigating, Is.False);
            Assert.That(events, Is.EqualTo(new[] { true, false }));
            var distance = Vector2.Distance(
                new Vector2(motor.transform.position.x, motor.transform.position.z),
                new Vector2(5f, 0f)
            );
            Assert.That(distance, Is.LessThan(0.5f));
        }

        [UnityTest]
        public IEnumerator Driver_UnreachableDestinationReturnsFalse()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            BuildNavMesh();
            var driver = CreateDriver(new Vector3(0f, 1f, 0f), out var motor);
            yield return WaitSteps(3);

            Assert.That(driver.SetDestination(new Vector3(100f, 0f, 100f)), Is.False);
            Assert.That(driver.IsNavigating, Is.False);

            yield return WaitSteps(20);
            var distance = Vector2.Distance(
                new Vector2(motor.transform.position.x, motor.transform.position.z),
                Vector2.zero
            );
            Assert.That(distance, Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator Driver_FailedRetargetStopsMovement()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            BuildNavMesh();
            var driver = CreateDriver(new Vector3(-5f, 1f, 0f), out var motor);
            yield return WaitSteps(3);

            Assert.That(driver.SetDestination(new Vector3(5f, 1f, 0f)), Is.True);
            yield return WaitSteps(30);
            var speedWhileNavigating = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(speedWhileNavigating, Is.GreaterThan(1f));

            Assert.That(driver.SetDestination(new Vector3(100f, 0f, 100f)), Is.False);
            Assert.That(driver.IsNavigating, Is.False);

            yield return WaitSteps(60);
            var speedAfter = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(speedAfter, Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator Driver_RoutesAroundGap()
        {
            CreateBox(new Vector3(-3.5f, -0.5f, 0f), new Vector3(7f, 1f, 20f));
            CreateBox(new Vector3(6.5f, -0.5f, 0f), new Vector3(7f, 1f, 20f));
            CreateBox(new Vector3(1.5f, -0.5f, 4f), new Vector3(3f, 1f, 2f));
            BuildNavMesh();
            var driver = CreateDriver(new Vector3(-4f, 1f, 0f), out var motor);
            yield return WaitSteps(3);

            Assert.That(driver.SetDestination(new Vector3(7f, 1f, 0f)), Is.True);

            var steps = 0;
            var minY = motor.transform.position.y;
            while (driver.IsNavigating && steps < 1500)
            {
                yield return new WaitForFixedUpdate();
                minY = Mathf.Min(minY, motor.transform.position.y);
                steps++;
            }

            Assert.That(driver.IsNavigating, Is.False);
            Assert.That(minY, Is.GreaterThan(0f));
            var distance = Vector2.Distance(
                new Vector2(motor.transform.position.x, motor.transform.position.z),
                new Vector2(7f, 0f)
            );
            Assert.That(distance, Is.LessThan(0.5f));
        }

        [UnityTest]
        public IEnumerator Driver_OffPathRepathsAndStopsOnFailure()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(25f, -0.5f, 0f), new Vector3(10f, 1f, 20f));
            BuildNavMesh();
            var driver = CreateDriver(new Vector3(-5f, 1f, 0f), out var motor);
            yield return WaitSteps(3);

            Assert.That(driver.SetDestination(new Vector3(5f, 1f, 0f)), Is.True);
            yield return WaitSteps(10);
            Assert.That(driver.IsNavigating, Is.True);

            motor.Teleport(new Vector3(0f, 1f, 7f));
            yield return WaitSteps(10);
            Assert.That(driver.IsNavigating, Is.True);

            var steps = 0;
            while (driver.IsNavigating && steps < 900)
            {
                yield return new WaitForFixedUpdate();
                steps++;
            }

            Assert.That(driver.IsNavigating, Is.False);
            var distance = Vector2.Distance(
                new Vector2(motor.transform.position.x, motor.transform.position.z),
                new Vector2(5f, 0f)
            );
            Assert.That(distance, Is.LessThan(0.5f));

            Assert.That(driver.SetDestination(new Vector3(-5f, 1f, 0f)), Is.True);
            yield return WaitSteps(10);
            Assert.That(driver.IsNavigating, Is.True);

            motor.Teleport(new Vector3(25f, 1f, 0f));
            var stopSteps = 0;
            while (driver.IsNavigating && stopSteps < 60)
            {
                yield return new WaitForFixedUpdate();
                stopSteps++;
            }

            Assert.That(driver.IsNavigating, Is.False);

            yield return WaitSteps(60);
            var speedAfter = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(speedAfter, Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator Driver_OffMeshEndpoint_RetriesOnceWithNearestPoint()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(21f, -0.5f, 0f), new Vector3(10f, 1f, 20f));
            BuildNavMesh();
            var driver = CreateDriver(new Vector3(-5f, 1f, 0f), out var motor);
            yield return WaitSteps(3);

            Assert.That(driver.SetDestination(new Vector3(11f, 1f, 0f)), Is.True);
            Assert.That(driver.IsNavigating, Is.True);

            var steps = 0;
            while (driver.IsNavigating && steps < 900)
            {
                yield return new WaitForFixedUpdate();
                steps++;
            }

            Assert.That(driver.IsNavigating, Is.False);
            Assert.That(motor.transform.position.x, Is.GreaterThan(8.5f));
            var distance = Vector2.Distance(
                new Vector2(motor.transform.position.x, motor.transform.position.z),
                new Vector2(10f, 0f)
            );
            Assert.That(distance, Is.LessThan(1.2f));

            Assert.That(driver.SetDestination(new Vector3(27f, 1f, 0f)), Is.False);
            Assert.That(driver.IsNavigating, Is.False);
        }
    }
}
