using System.Collections;
using Box3D.Hybrid;
using UnityEngine;

namespace UnityKits.Movement.Box3D.Tests
{
    // Box3D バックエンドのテスト用シーン組み立て。
    // Unity コライダーと Box3D の鏡を同じ GameObject に載せた箱と、
    // Box3D バックエンドで動くモーターを作る。
    internal static class Box3DScene
    {
        // Unity の箱コライダーと Box3D の箱形状が同じ大きさになる鏡。
        // どちらの形状も「大きさ1の箱 × GameObject のスケール」で決まるため、
        // スケールに size を入れると両者の世界サイズが一致する。
        public static GameObject CreateMirroredBox(
            Vector3 position,
            Vector3 size,
            float zRotationDegrees = 0f,
            Box3DBodyType bodyType = Box3DBodyType.Static
        )
        {
            var obj = new GameObject("MirroredBox");
            obj.transform.position = position;
            obj.transform.rotation = Quaternion.Euler(0f, 0f, zRotationDegrees);
            obj.transform.localScale = size;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = Vector3.one;
            var body = obj.AddComponent<Box3DBody>();
            body.BodyType = bodyType;
            obj.AddComponent<Box3DBoxShape>();
            return obj;
        }

        // 非アクティブな鏡。部品は存在するが Awake はまだ走っていない状態で、
        // 保存されたシーンの読み込み直後を再現する。
        public static GameObject CreateMirroredBoxInactive(Vector3 position, Vector3 size)
        {
            var obj = new GameObject("MirroredBox");
            obj.SetActive(false);
            obj.transform.position = position;
            obj.transform.localScale = size;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = Vector3.one;
            var body = obj.AddComponent<Box3DBody>();
            body.BodyType = Box3DBodyType.Static;
            obj.AddComponent<Box3DBoxShape>();
            return obj;
        }

        // Box3D バックエンドのモーター。バックエンドは「シーンに Box3DWorld が
        // あるかどうか」で決まるため、先にワールドを用意してからモーターを作る。
        public static CharacterMotor CreateMotor(Vector3 position)
        {
            _ = Box3DWorld.Instance;
            var obj = new GameObject("Motor");
            obj.transform.position = position;
            return obj.AddComponent<CharacterMotor>();
        }

        // 動く台。キネマティックな鏡に駆動部品を付けたもの。
        public static GameObject CreateMirroredPlatform(Vector3 position, Vector3 size)
        {
            var obj = CreateMirroredBox(position, size, 0f, Box3DBodyType.Kinematic);
            obj.AddComponent<Box3DPlatformDriver>();
            return obj;
        }

        // 押せる箱。質量と重力倍率はネイティブ剛体へ直接設定する
        // （PhysX 側のテストが剛体に設定する質量とそろえるため）。
        public static GameObject CreateMirroredDynamicBox(
            Vector3 position,
            Vector3 size,
            float mass,
            float gravityScale = 1f
        )
        {
            var obj = CreateMirroredBox(position, size, 0f, Box3DBodyType.Dynamic);
            var body = obj.GetComponent<Box3DBody>().Body;
            var massData = body.GetMassData();
            massData.Mass = mass;
            body.SetMassData(massData);
            body.SetGravityScale(gravityScale);
            return obj;
        }

        // ワールドを片付ける。各テストクラスの最後に呼び、後続の PhysX 側テストが
        // ワールドを見つけて Box3D バックエンドに寄らないようにする。
        // 次に必要になったときは Box3DWorld.Instance が作り直す。
        public static void DestroyWorld()
        {
            var world = Object.FindAnyObjectByType<Box3DWorld>();
            if (world != null)
            {
                Object.DestroyImmediate(world.gameObject);
            }
        }

        public static IEnumerator WaitSteps(int steps)
        {
            for (var i = 0; i < steps; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }
    }

    // テスト用の台の駆動。FixedUpdate で Transform を等速移動・等速回転させる。
    // Box3DWorld がステップ前に Transform をキネマティック剛体へ写す。
    internal sealed class Box3DPlatformDriver : MonoBehaviour
    {
        public Vector3 Velocity;
        public float YawRateDegrees;

        private void FixedUpdate()
        {
            var dt = Time.fixedDeltaTime;
            if (Velocity != Vector3.zero)
            {
                transform.position += Velocity * dt;
            }

            if (YawRateDegrees != 0f)
            {
                transform.rotation *= Quaternion.Euler(0f, YawRateDegrees * dt, 0f);
            }
        }
    }
}
