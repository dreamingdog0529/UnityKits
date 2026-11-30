using Box3D.Hybrid;
using UnityEngine;
using Box3DWorld = Box3D.Hybrid.Box3DWorld;

namespace UnityKits.Movement.Box3D
{
    // 読み込み時に Box3D バックエンドの工場を本体へ登録する。
    // シーンに Box3DWorld があるモーターが対象で、無い場合は null を返して
    // PhysX に委ねる。鏡の部品は Box3DWorld を自動で用意するため、Box3D の
    // 形状があるシーンではモーターが動き出す前にワールドが存在している。
    // ただし読み込み直後は、鏡の部品が存在してもその Awake より先に
    // モーターが目覚めることがある。その場合は鏡の存在を根拠にワールドを
    // 用意してから判断する（部品は Awake の前から見つけられる）。
    internal static class Box3DBackendRegistration
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            MovementBackendFactory.Register(CreateBackend);
        }

        private static IMovementBackend CreateBackend(CharacterMotor motor)
        {
            var world = Object.FindAnyObjectByType<Box3DWorld>();
            if (world == null || !world.World.IsValid)
            {
                if (Object.FindAnyObjectByType<Box3DBody>(FindObjectsInactive.Include) == null)
                {
                    return null;
                }

                world = Box3DWorld.Instance;
                if (world == null || !world.World.IsValid)
                {
                    return null;
                }
            }

            return new Box3DMovementBackend(world.World, motor, motor.IgnoredColliders);
        }
    }
}
