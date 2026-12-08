using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Extensions;
using Unity.Physics.Systems;
using Unity.Transforms;
using UnityEngine;
using DotsBoxCollider = Unity.Physics.BoxCollider;
using DotsCapsuleCollider = Unity.Physics.CapsuleCollider;
using DotsCollider = Unity.Physics.Collider;
using DotsMaterial = Unity.Physics.Material;
using DotsSphereCollider = Unity.Physics.SphereCollider;
using DotsTerrainCollider = Unity.Physics.TerrainCollider;

namespace UnityKits.Movement.Tests
{
    internal sealed class DotsDynamicBodyProxy : MonoBehaviour
    {
        private World _world;
        private Entity _entity;

        public Entity Entity => _entity;

        public void Bind(World world, Entity entity)
        {
            _world = world;
            _entity = entity;
        }

        public Vector3 Position
        {
            get
            {
                if (!IsAlive)
                {
                    return transform.position;
                }

                return _world.EntityManager.GetComponentData<LocalTransform>(_entity).Position;
            }
        }

        public Vector3 LinearVelocity
        {
            get
            {
                if (!IsAlive)
                {
                    return Vector3.zero;
                }

                return _world.EntityManager.GetComponentData<PhysicsVelocity>(_entity).Linear;
            }
            set
            {
                if (!IsAlive)
                {
                    return;
                }

                var em = _world.EntityManager;
                var vel = em.GetComponentData<PhysicsVelocity>(_entity);
                vel.Linear = value;
                em.SetComponentData(_entity, vel);
            }
        }

        public void AddForce(Vector3 force, UnityEngine.ForceMode mode = UnityEngine.ForceMode.Force)
        {
            if (!IsAlive)
            {
                return;
            }

            var em = _world.EntityManager;
            var vel = em.GetComponentData<PhysicsVelocity>(_entity);
            var mass = em.GetComponentData<PhysicsMass>(_entity);
            switch (mode)
            {
                case UnityEngine.ForceMode.Force:
                    vel.ApplyLinearImpulse(in mass, (float3)force * UnityEngine.Time.fixedDeltaTime);
                    break;
                case UnityEngine.ForceMode.Impulse:
                    vel.ApplyLinearImpulse(in mass, (float3)force);
                    break;
                case UnityEngine.ForceMode.Acceleration:
                    vel.Linear += (float3)force * UnityEngine.Time.fixedDeltaTime;
                    break;
                case UnityEngine.ForceMode.VelocityChange:
                    vel.Linear += (float3)force;
                    break;
            }

            em.SetComponentData(_entity, vel);
        }

        private bool IsAlive =>
            _world != null && _world.IsCreated && _entity != Entity.Null && _world.EntityManager.Exists(_entity);

        private void FixedUpdate()
        {
            SyncTransform();
        }

        private void LateUpdate()
        {
            SyncTransform();
        }

        public void SyncTransform()
        {
            if (!IsAlive)
            {
                return;
            }

            var lt = _world.EntityManager.GetComponentData<LocalTransform>(_entity);
            transform.SetPositionAndRotation(lt.Position, lt.Rotation);
        }
    }

    internal sealed class DotsKinematicBodyProxy : MonoBehaviour
    {
        private static readonly List<DotsKinematicBodyProxy> s_Active = new List<DotsKinematicBodyProxy>(8);

        public Vector3 LinearVelocity;
        public float YawRateDegrees;

        private World _world;
        private Entity _entity;

        public Entity Entity => _entity;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic()
        {
            s_Active.Clear();
        }

        public void Bind(World world, Entity entity)
        {
            _world = world;
            _entity = entity;
            if (!s_Active.Contains(this))
            {
                s_Active.Add(this);
            }
        }

        private void OnDestroy()
        {
            s_Active.Remove(this);
        }

        internal static void StepAll(float dt)
        {
            for (var i = 0; i < s_Active.Count; i++)
            {
                var proxy = s_Active[i];
                if (proxy != null && proxy.isActiveAndEnabled)
                {
                    proxy.Step(dt);
                }
            }
        }

        private bool IsAlive =>
            _world != null && _world.IsCreated && _entity != Entity.Null && _world.EntityManager.Exists(_entity);

        private void Step(float dt)
        {
            if (!IsAlive)
            {
                return;
            }

            var em = _world.EntityManager;
            var lt = em.GetComponentData<LocalTransform>(_entity);
            var changed = false;

            if (LinearVelocity != Vector3.zero)
            {
                lt.Position += (float3)(LinearVelocity * dt);
                changed = true;
            }

            if (YawRateDegrees != 0f)
            {
                lt.Rotation = math.mul(lt.Rotation, quaternion.RotateY(math.radians(YawRateDegrees * dt)));
                changed = true;
            }

            if (changed)
            {
                em.SetComponentData(_entity, lt);
                em.SetComponentData(
                    _entity,
                    new LocalToWorld { Value = float4x4.TRS(lt.Position, lt.Rotation, new float3(1f)) }
                );
                transform.SetPositionAndRotation(lt.Position, lt.Rotation);
            }
        }
    }

    [UpdateInGroup(typeof(BeforePhysicsSystemGroup))]
    internal partial class DotsKinematicBodyStepSystem : SystemBase
    {
        protected override void OnUpdate()
        {
            var dt = SystemAPI.Time.DeltaTime;
            if (dt > 0f)
            {
                DotsKinematicBodyProxy.StepAll(dt);
            }
        }
    }

    internal sealed class DotsEntityLifecycleProxy : MonoBehaviour
    {
        private World _world;
        private Entity _entity;

        public void Bind(World world, Entity entity)
        {
            _world = world;
            _entity = entity;
        }

        private void OnDestroy()
        {
            if (_world != null && _world.IsCreated && _entity != Entity.Null)
            {
                var em = _world.EntityManager;
                if (em.Exists(_entity))
                {
                    em.DestroyEntity(_entity);
                }
            }

            _entity = Entity.Null;
        }
    }

    internal sealed partial class DotsPhysicsTestWorld : IDisposable
    {
        private static readonly List<BlobAssetReference<DotsCollider>> s_PendingDisposeBlobs =
            new List<BlobAssetReference<DotsCollider>>();
        private static bool s_QuittingHookRegistered;

        private readonly List<GameObject> _gameObjects = new List<GameObject>();
        private readonly List<Entity> _entities = new List<Entity>();
        private readonly List<BlobAssetReference<DotsCollider>> _blobs = new List<BlobAssetReference<DotsCollider>>();
        private World _world;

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

        private World EnsureWorld()
        {
            if (_world == null || !_world.IsCreated)
            {
                _world = World.DefaultGameObjectInjectionWorld;
                if (_world != null && _world.IsCreated)
                {
                    MovementFixedStepSync.SyncToUnityFixedDeltaTime(_world, UnityEngine.Time.fixedDeltaTime);
                }
            }

            return _world;
        }

        public void SyncCollisionWorld()
        {
            var world = EnsureWorld();
            if (world == null || !world.IsCreated)
            {
                return;
            }

            var buildHandle = world.GetExistingSystem<BuildPhysicsWorld>();
            if (buildHandle != SystemHandle.Null)
            {
                buildHandle.Update(world.Unmanaged);
                world.EntityManager.CompleteAllTrackedJobs();
            }
        }

        private static CollisionFilter CreateLayerFilter(int layer)
        {
            return new CollisionFilter
            {
                BelongsTo = 1u << (layer & 31),
                CollidesWith = ~0u,
                GroupIndex = 0,
            };
        }

        private static DotsMaterial CreateMaterial(bool isTrigger)
        {
            var mat = DotsMaterial.Default;
            if (isTrigger)
            {
                mat.CollisionResponse = CollisionResponsePolicy.RaiseTriggerEvents;
            }

            return mat;
        }

        public GameObject CreateBox(
            Vector3 position,
            Vector3 size,
            float zRotationDegrees = 0f,
            bool isTrigger = false,
            string name = "Box",
            int layer = 0,
            Vector3 center = default
        )
        {
            return CreateBox(
                position,
                size,
                Quaternion.Euler(0f, 0f, zRotationDegrees),
                isTrigger,
                name,
                layer,
                center
            );
        }

        public GameObject CreateBox(
            Vector3 position,
            Vector3 size,
            Quaternion rotation,
            bool isTrigger = false,
            string name = "Box",
            int layer = 0,
            Vector3 center = default
        )
        {
            var obj = new GameObject(name);
            obj.layer = layer;
            obj.transform.SetPositionAndRotation(position, rotation);
            _gameObjects.Add(obj);

            var world = EnsureWorld();
            var em = world.EntityManager;
            var blob = DotsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = center,
                    Orientation = quaternion.identity,
                    Size = math.max(new float3(0.001f), (float3)size),
                    BevelRadius = 0f,
                },
                CreateLayerFilter(layer),
                CreateMaterial(isTrigger)
            );
            _blobs.Add(blob);

            var entity = em.CreateEntity();
            var pos = (float3)position;
            var rot = (quaternion)rotation;
            em.AddComponentData(entity, LocalTransform.FromPositionRotation(pos, rot));
            em.AddComponentData(entity, new LocalToWorld { Value = float4x4.TRS(pos, rot, new float3(1f)) });
            em.AddComponentData(entity, new PhysicsCollider { Value = blob });
            em.AddSharedComponent(entity, new PhysicsWorldIndex());
            em.AddComponentData(entity, new MovementGameObjectRef { Value = obj });
            obj.AddComponent<DotsEntityLifecycleProxy>().Bind(world, entity);
            _entities.Add(entity);
            SyncCollisionWorld();

            return obj;
        }

        public GameObject CreateSphere(Vector3 position, float radius, string name = "Sphere", int layer = 0)
        {
            var obj = new GameObject(name);
            obj.layer = layer;
            obj.transform.position = position;
            _gameObjects.Add(obj);

            var world = EnsureWorld();
            var em = world.EntityManager;
            var blob = DotsSphereCollider.Create(
                new SphereGeometry { Center = float3.zero, Radius = math.max(0.001f, radius) },
                CreateLayerFilter(layer),
                DotsMaterial.Default
            );
            _blobs.Add(blob);

            var entity = em.CreateEntity();
            var pos = (float3)position;
            em.AddComponentData(entity, LocalTransform.FromPositionRotation(pos, quaternion.identity));
            em.AddComponentData(
                entity,
                new LocalToWorld { Value = float4x4.TRS(pos, quaternion.identity, new float3(1f)) }
            );
            em.AddComponentData(entity, new PhysicsCollider { Value = blob });
            em.AddSharedComponent(entity, new PhysicsWorldIndex());
            em.AddComponentData(entity, new MovementGameObjectRef { Value = obj });
            obj.AddComponent<DotsEntityLifecycleProxy>().Bind(world, entity);
            _entities.Add(entity);
            SyncCollisionWorld();

            return obj;
        }

        public DotsDynamicBodyProxy CreateDynamicBox(
            Vector3 position,
            Vector3 size,
            float mass,
            bool freezeRotation = false,
            bool useGravity = true,
            Vector3 center = default,
            string name = "DynamicBox",
            int layer = 0
        )
        {
            var obj = new GameObject(name);
            obj.layer = layer;
            obj.transform.position = position;
            _gameObjects.Add(obj);

            var world = EnsureWorld();
            var em = world.EntityManager;
            var blob = DotsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = center,
                    Orientation = quaternion.identity,
                    Size = math.max(new float3(0.001f), (float3)size),
                    BevelRadius = 0f,
                },
                CreateLayerFilter(layer),
                DotsMaterial.Default
            );
            _blobs.Add(blob);

            var physicsMass = PhysicsMass.CreateDynamic(blob.Value.MassProperties, math.max(0.001f, mass));
            if (freezeRotation)
            {
                physicsMass.InverseInertia = float3.zero;
            }

            var entity = em.CreateEntity();
            var pos = (float3)position;
            em.AddComponentData(entity, LocalTransform.FromPositionRotation(pos, quaternion.identity));
            em.AddComponentData(
                entity,
                new LocalToWorld { Value = float4x4.TRS(pos, quaternion.identity, new float3(1f)) }
            );
            em.AddComponentData(entity, new PhysicsCollider { Value = blob });
            em.AddComponentData(entity, new PhysicsVelocity { Linear = float3.zero, Angular = float3.zero });
            em.AddComponentData(entity, physicsMass);
            em.AddComponentData(entity, new PhysicsDamping { Linear = 0f, Angular = 0.05f });
            em.AddComponentData(entity, new PhysicsGravityFactor { Value = useGravity ? 1f : 0f });
            em.AddSharedComponent(entity, new PhysicsWorldIndex());
            em.AddComponentData(entity, new MovementGameObjectRef { Value = obj });
            obj.AddComponent<DotsEntityLifecycleProxy>().Bind(world, entity);
            _entities.Add(entity);
            SyncCollisionWorld();

            var proxy = obj.AddComponent<DotsDynamicBodyProxy>();
            proxy.Bind(world, entity);
            return proxy;
        }

        public DotsKinematicBodyProxy CreateKinematicBox(
            Vector3 position,
            Vector3 size,
            Vector3 center = default,
            string name = "KinematicBox",
            int layer = 0
        )
        {
            var obj = new GameObject(name);
            obj.layer = layer;
            obj.transform.position = position;
            _gameObjects.Add(obj);

            var world = EnsureWorld();
            var em = world.EntityManager;
            var blob = DotsBoxCollider.Create(
                new BoxGeometry
                {
                    Center = center,
                    Orientation = quaternion.identity,
                    Size = math.max(new float3(0.001f), (float3)size),
                    BevelRadius = 0f,
                },
                CreateLayerFilter(layer),
                DotsMaterial.Default
            );
            _blobs.Add(blob);

            var entity = em.CreateEntity();
            var pos = (float3)position;
            em.AddComponentData(entity, LocalTransform.FromPositionRotation(pos, quaternion.identity));
            em.AddComponentData(
                entity,
                new LocalToWorld { Value = float4x4.TRS(pos, quaternion.identity, new float3(1f)) }
            );
            em.AddComponentData(entity, new PhysicsCollider { Value = blob });
            em.AddComponentData(entity, new PhysicsVelocity { Linear = float3.zero, Angular = float3.zero });
            em.AddComponentData(entity, PhysicsMass.CreateKinematic(MassProperties.UnitSphere));
            em.AddSharedComponent(entity, new PhysicsWorldIndex());
            em.AddComponentData(entity, new MovementGameObjectRef { Value = obj });
            obj.AddComponent<DotsEntityLifecycleProxy>().Bind(world, entity);
            _entities.Add(entity);
            SyncCollisionWorld();

            var proxy = obj.AddComponent<DotsKinematicBodyProxy>();
            proxy.Bind(world, entity);
            return proxy;
        }

        public GameObject CreateTerrain(
            Vector3 position,
            TerrainData terrainData,
            string name = "Terrain",
            int layer = 0
        )
        {
            var obj = new GameObject(name);
            obj.layer = layer;
            obj.transform.position = position;
            obj.AddComponent<Terrain>().terrainData = terrainData;
            _gameObjects.Add(obj);

            var res = terrainData.heightmapResolution;
            var rawHeights = terrainData.GetHeights(0, 0, res, res);
            var heights = new NativeArray<float>(res * res, Allocator.Temp);
            BlobAssetReference<DotsCollider> blob;
            try
            {
                for (var z = 0; z < res; z++)
                {
                    for (var x = 0; x < res; x++)
                    {
                        heights[x + z * res] = rawHeights[z, x];
                    }
                }

                var terrainScale = new float3(
                    terrainData.size.x / math.max(1, res - 1),
                    terrainData.size.y,
                    terrainData.size.z / math.max(1, res - 1)
                );
                blob = DotsTerrainCollider.Create(
                    heights,
                    new int2(res, res),
                    terrainScale,
                    DotsTerrainCollider.CollisionMethod.Triangles,
                    CreateLayerFilter(layer)
                );
            }
            finally
            {
                heights.Dispose();
            }

            _blobs.Add(blob);
            var world = EnsureWorld();
            var em = world.EntityManager;
            var entity = em.CreateEntity();
            var pos = (float3)position;
            em.AddComponentData(entity, LocalTransform.FromPositionRotation(pos, quaternion.identity));
            em.AddComponentData(
                entity,
                new LocalToWorld { Value = float4x4.TRS(pos, quaternion.identity, new float3(1f)) }
            );
            em.AddComponentData(entity, new PhysicsCollider { Value = blob });
            em.AddSharedComponent(entity, new PhysicsWorldIndex());
            em.AddComponentData(entity, new MovementGameObjectRef { Value = obj });
            obj.AddComponent<DotsEntityLifecycleProxy>().Bind(world, entity);
            _entities.Add(entity);
            SyncCollisionWorld();

            return obj;
        }

        public CharacterMotor CreateMotor(Vector3 position, string name = "Motor")
        {
            var obj = new GameObject(name);
            _gameObjects.Add(obj);
            obj.transform.position = position;
            return obj.AddComponent<CharacterMotor>();
        }

        public void Track(GameObject obj)
        {
            if (obj != null)
            {
                _gameObjects.Add(obj);
            }
        }

        public static unsafe float GetPresenceCapsuleHeight(CharacterMotor motor)
        {
            if (motor == null || !motor.HasPresence)
            {
                return 0f;
            }

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                return 0f;
            }

            var col = world.EntityManager.GetComponentData<PhysicsCollider>(motor.PresenceEntity);
            if (!col.IsValid)
            {
                return 0f;
            }

            var capsule = (DotsCapsuleCollider*)col.ColliderPtr;
            var geom = capsule->Geometry;
            return math.distance(geom.Vertex0, geom.Vertex1) + geom.Radius * 2f;
        }

        public void Dispose()
        {
            for (var i = 0; i < _gameObjects.Count; i++)
            {
                if (_gameObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_gameObjects[i]);
                }
            }

            _gameObjects.Clear();

            if (_world != null && _world.IsCreated)
            {
                var em = _world.EntityManager;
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

            // CollisionWorld が次回の PhysicsSystemGroup 更新まで古い Blob 参照を保持する可能性があるため、
            // ここでは即時 Dispose せずアプリ終了時 / サブシステム再登録時にまとめて解放する
            for (var i = 0; i < _blobs.Count; i++)
            {
                if (_blobs[i].IsCreated)
                {
                    s_PendingDisposeBlobs.Add(_blobs[i]);
                }
            }

            _blobs.Clear();
        }
    }
}
