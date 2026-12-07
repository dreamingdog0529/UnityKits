using System;
using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class MotorForces
    {
        private Vector3 _forceAccumulator;
        private Vector3 _accelerationAccumulator;
        private Vector3 _impulseAccumulator;
        private Vector3 _velocityChangeAccumulator;

        public void AddForce(Vector3 force, ForceMode mode)
        {
            switch (mode)
            {
                case ForceMode.Force:
                    _forceAccumulator += force;
                    break;
                case ForceMode.Acceleration:
                    _accelerationAccumulator += force;
                    break;
                case ForceMode.Impulse:
                    _impulseAccumulator += force;
                    break;
                case ForceMode.VelocityChange:
                    _velocityChangeAccumulator += force;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown ForceMode.");
            }
        }

        public void AddExplosionForce(float force, Vector3 origin, float radius, Vector3 currentPosition, float mass)
        {
            _velocityChangeAccumulator += MotorMath.ExplosionDeltaVelocity(
                currentPosition,
                origin,
                force,
                radius,
                mass
            );
        }

        public void Clear()
        {
            _forceAccumulator = Vector3.zero;
            _accelerationAccumulator = Vector3.zero;
            _impulseAccumulator = Vector3.zero;
            _velocityChangeAccumulator = Vector3.zero;
        }

        public Vector3 ConsumeDelta(float deltaTime, float mass)
        {
            var deltaVelocity =
                (_forceAccumulator / mass + _accelerationAccumulator) * deltaTime
                + _impulseAccumulator / mass
                + _velocityChangeAccumulator;
            Clear();
            return deltaVelocity;
        }
    }
}
