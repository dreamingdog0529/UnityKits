using System.Collections;
using Box3D.Hybrid;
using UnityEngine;

namespace UnityKits.Movement.Box3D.Tests
{
    internal static class Box3DScene
    {
        public static GameObject CreateMirroredBox(Vector3 position, Vector3 size, float zRotationDegrees = 0f, Box3DBodyType bodyType = Box3DBodyType.Static)
        {
            var obj = new GameObject("MirroredBox");
            obj.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, 0f, zRotationDegrees));
            obj.transform.localScale = size;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = Vector3.one;
            var body = obj.AddComponent<Box3DBody>();
            body.BodyType = bodyType;
            obj.AddComponent<Box3DBoxShape>();
            return obj;
        }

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

        public static CharacterMotor CreateMotor(Vector3 position)
        {
            var obj = new GameObject("Motor");
            obj.transform.position = position;
            return AddBox3DMotor(obj);
        }

        public static CharacterMotor AddBox3DMotor(GameObject obj)
        {
            _ = Box3DWorld.Instance;
            var wasActive = obj.activeSelf;
            obj.SetActive(false);
            var motor = obj.AddComponent<CharacterMotor>();
            motor.Settings.Backend = MovementBackendKind.Box3D;
            if (wasActive)
            {
                obj.SetActive(true);
            }

            return motor;
        }

        public static GameObject CreateMirroredPlatform(Vector3 position, Vector3 size)
        {
            var obj = CreateMirroredBox(position, size, 0f, Box3DBodyType.Kinematic);
            obj.AddComponent<Box3DPlatformDriver>();
            return obj;
        }

        public static GameObject CreateMirroredDynamicBox(Vector3 position, Vector3 size, float mass, float gravityScale = 1f)
        {
            var obj = CreateMirroredBox(position, size, 0f, Box3DBodyType.Dynamic);
            var body = obj.GetComponent<Box3DBody>().Body;
            var massData = body.GetMassData();
            massData.Mass = mass;
            body.SetMassData(massData);
            body.SetGravityScale(gravityScale);
            return obj;
        }

        // ワールドは各テストクラスの最後に片付ける。テスト間でシーンの状態を持ち越さないため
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
