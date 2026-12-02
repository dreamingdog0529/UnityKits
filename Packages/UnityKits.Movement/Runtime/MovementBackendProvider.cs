using System;

namespace UnityKits.Movement
{
    internal static class MovementBackendProvider
    {
        private static Func<CharacterMotor, IMovementBackend> _box3DFactory;

        internal static void RegisterBox3D(Func<CharacterMotor, IMovementBackend> factory)
        {
            _box3DFactory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        internal static IMovementBackend Create(CharacterMotor motor)
        {
            switch (motor.Settings.Backend)
            {
                case MovementBackendKind.PhysX:
                    return new PhysXMovementBackend(motor.Capsule, motor.IgnoredColliders);
                case MovementBackendKind.Box3D:
                    if (_box3DFactory == null)
                    {
                        throw new InvalidOperationException("MotorSettings.Backend is Box3D, but the Box3D assembly is not loaded");
                    }

                    return _box3DFactory(motor) ?? throw new InvalidOperationException("The Box3D backend factory returned null");
                default:
                    throw new ArgumentOutOfRangeException(nameof(motor), motor.Settings.Backend, "Unknown movement backend");
            }
        }
    }
}
