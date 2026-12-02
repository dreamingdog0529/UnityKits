using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class MotorForces
    {
        private Vector3 _forceAccumulator;
        private Vector3 _impulseAccumulator;

        public void AddForce(Vector3 force)
        {
            _forceAccumulator += force;
        }

        public void AddImpulse(Vector3 impulse)
        {
            _impulseAccumulator += impulse;
        }

        public void AddExplosionForce(float force, Vector3 origin, float radius, Vector3 currentPosition, float mass)
        {
            _impulseAccumulator += MotorMath.ExplosionDeltaVelocity(currentPosition, origin, force, radius, mass) * mass;
        }

        public void Clear()
        {
            _forceAccumulator = Vector3.zero;
            _impulseAccumulator = Vector3.zero;
        }

        public Vector3 ConsumeDelta(float deltaTime, float mass)
        {
            var deltaVelocity = _forceAccumulator / mass * deltaTime + _impulseAccumulator / mass;
            Clear();
            return deltaVelocity;
        }
    }
}
