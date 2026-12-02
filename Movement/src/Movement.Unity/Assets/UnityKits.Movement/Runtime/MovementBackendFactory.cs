using System;

namespace UnityKits.Movement
{
    internal static class MovementBackendFactory
    {
        private static Func<CharacterMotor, IMovementBackend> _factory;

        internal static void Register(Func<CharacterMotor, IMovementBackend> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        internal static IMovementBackend Create(CharacterMotor motor)
        {
            if (_factory != null)
            {
                var backend = _factory(motor);
                if (backend != null)
                {
                    return backend;
                }
            }

            return new PhysXMovementBackend(motor.Capsule, motor.IgnoredColliders);
        }
    }
}
