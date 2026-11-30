using System;

namespace UnityKits.Movement
{
    // バックエンド生成の登録口。Box3D アセンブリが読み込み時に工場を登録すると
    // モーターはその生成結果を使い、登録が無い、または工場が null を返した
    // ときは PhysX が既定になる。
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
