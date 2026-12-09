using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Extensions;
using Unity.Transforms;
using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class MovementSurface
    {
        private readonly World _world;
        private readonly Entity _entity;
        private readonly GameObject _gameObject;
        private readonly CharacterMotor _motor;
        private readonly SlopeLimitOverride _slopeOverride;

        public MovementSurface(World world, Entity entity)
        {
            _world = world;
            _entity = entity;

            if (entity != Entity.Null)
            {
                if (CharacterMotor.TryGetMotor(entity, out _motor) && _motor != null)
                {
                    _gameObject = _motor.gameObject;
                }
                else if (world != null && world.IsCreated)
                {
                    var em = world.EntityManager;
                    if (em.Exists(entity) && em.HasComponent<MovementGameObjectRef>(entity))
                    {
                        _gameObject = em.GetComponentData<MovementGameObjectRef>(entity).Value;
                    }
                }

                if (_gameObject != null)
                {
                    if (_motor == null)
                    {
                        _gameObject.TryGetComponent(out _motor);
                    }

                    _gameObject.TryGetComponent(out _slopeOverride);
                }
            }
        }

        internal MovementSurface(GameObject gameObject)
        {
            _world = null;
            _entity = Entity.Null;
            _gameObject = gameObject;
            if (gameObject != null)
            {
                gameObject.TryGetComponent(out _motor);
                gameObject.TryGetComponent(out _slopeOverride);
            }
        }

        public Entity Entity => _entity;

        public GameObject GameObject => _gameObject;

        public CharacterMotor Motor => _motor;

        public bool IsAlive =>
            _world != null && _world.IsCreated && _entity != Entity.Null && _world.EntityManager.Exists(_entity);

        public float? SlopeLimitOverrideDegrees
        {
            get
            {
                if (IsAlive)
                {
                    var em = _world.EntityManager;
                    if (em.HasComponent<SlopeLimitOverrideData>(_entity))
                    {
                        return em.GetComponentData<SlopeLimitOverrideData>(_entity).SlopeLimitDegrees;
                    }
                }

                return _slopeOverride != null && _slopeOverride.isActiveAndEnabled
                    ? _slopeOverride.SlopeLimitDegrees
                    : null;
            }
        }

        public bool TryGetPlatformPose(out Vector3 position, out Quaternion rotation)
        {
            if (IsAlive)
            {
                var em = _world.EntityManager;
                if (em.HasComponent<PhysicsVelocity>(_entity) || em.HasComponent<PhysicsMass>(_entity))
                {
                    if (TryReadEntityPose(em, _entity, out var pos, out var rot))
                    {
                        position = pos;
                        rotation = rot;
                        return true;
                    }
                }
            }

            position = default;
            rotation = Quaternion.identity;
            return false;
        }

        public bool HasDynamicBody
        {
            get
            {
                if (!IsAlive)
                {
                    return false;
                }

                var em = _world.EntityManager;
                return em.HasComponent<PhysicsMass>(_entity)
                    && em.HasComponent<PhysicsVelocity>(_entity)
                    && em.GetComponentData<PhysicsMass>(_entity).InverseMass > 0f;
            }
        }

        public float BodyMass
        {
            get
            {
                if (!IsAlive)
                {
                    return 0f;
                }

                var em = _world.EntityManager;
                if (!em.HasComponent<PhysicsMass>(_entity))
                {
                    return 0f;
                }

                var invMass = em.GetComponentData<PhysicsMass>(_entity).InverseMass;
                return invMass > 0f ? 1f / invMass : 0f;
            }
        }

        public Vector3 GetPointVelocity(Vector3 worldPoint)
        {
            if (!HasDynamicBody)
            {
                return Vector3.zero;
            }

            var em = _world.EntityManager;
            var velocity = em.GetComponentData<PhysicsVelocity>(_entity);
            var mass = em.GetComponentData<PhysicsMass>(_entity);
            TryReadEntityPose(em, _entity, out var pos, out var rot);
            return velocity.GetLinearVelocity(mass, pos, rot, (float3)worldPoint);
        }

        public void ApplyImpulseAtPoint(Vector3 impulse, Vector3 worldPoint)
        {
            if (!HasDynamicBody)
            {
                return;
            }

            var em = _world.EntityManager;
            var velocity = em.GetComponentData<PhysicsVelocity>(_entity);
            var mass = em.GetComponentData<PhysicsMass>(_entity);
            TryReadEntityPose(em, _entity, out var pos, out var rot);
            velocity.ApplyImpulse(in mass, in pos, in rot, (float3)impulse, (float3)worldPoint);
            em.SetComponentData(_entity, velocity);
        }

        public void ApplyForce(Vector3 force)
        {
            if (!HasDynamicBody)
            {
                return;
            }

            var em = _world.EntityManager;
            var velocity = em.GetComponentData<PhysicsVelocity>(_entity);
            var mass = em.GetComponentData<PhysicsMass>(_entity);
            var dt = UnityEngine.Time.fixedDeltaTime;
            velocity.ApplyLinearImpulse(in mass, (float3)force * dt);
            em.SetComponentData(_entity, velocity);
        }

        private static bool TryReadEntityPose(
            EntityManager em,
            Entity entity,
            out float3 position,
            out quaternion rotation
        )
        {
            if (em.HasComponent<LocalTransform>(entity))
            {
                var lt = em.GetComponentData<LocalTransform>(entity);
                position = lt.Position;
                rotation = lt.Rotation;
                return true;
            }

            if (em.HasComponent<LocalToWorld>(entity))
            {
                var ltw = em.GetComponentData<LocalToWorld>(entity);
                position = ltw.Position;
                rotation = ltw.Rotation;
                return true;
            }

            position = float3.zero;
            rotation = quaternion.identity;
            return false;
        }
    }
}
