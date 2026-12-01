using System.Collections.Generic;
using Box3D;

namespace UnityKits.Movement.Box3D
{
    // プレゼンス形状の素性を引くための対応表。問い合わせで返った ShapeId が
    // どのモーターのものかを、バックエンドをまたいで解決する。
    internal static class Box3DPresenceRegistry
    {
        private static readonly Dictionary<ShapeId, CharacterMotor> _motors =
            new Dictionary<ShapeId, CharacterMotor>();

        public static void Register(ShapeId shapeId, CharacterMotor motor)
        {
            _motors[shapeId] = motor;
        }

        public static void Unregister(ShapeId shapeId)
        {
            _motors.Remove(shapeId);
        }

        public static bool TryGetMotor(ShapeId shapeId, out CharacterMotor motor)
        {
            return _motors.TryGetValue(shapeId, out motor);
        }
    }
}
