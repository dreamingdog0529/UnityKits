using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Movement.Camera;

namespace UnityKits.Movement.Tests
{
    public sealed class FollowCameraCollisionTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                Object.Destroy(obj);
            }

            _created.Clear();
        }

        private GameObject CreateBox(Vector3 position, Vector3 size)
        {
            var obj = new GameObject("Box");
            _created.Add(obj);
            obj.transform.position = position;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = size;
            return obj;
        }

        private FollowCamera CreateCamera(Transform target)
        {
            var obj = new GameObject("FollowCamera");
            _created.Add(obj);
            var camera = obj.AddComponent<FollowCamera>();
            camera.Target = target;
            camera.Distance = 5f;
            return camera;
        }

        private static IEnumerator WaitFrames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator Camera_StopsAtWall()
        {
            var target = new GameObject("Target");
            _created.Add(target);
            target.transform.position = Vector3.zero;
            // 壁面は対象の2m後ろ（z=-2）。カメラの既定方向は -Z 後方。
            CreateBox(new Vector3(0f, 1.5f, -2.5f), new Vector3(10f, 6f, 1f));
            var camera = CreateCamera(target.transform);

            yield return WaitFrames(3);

            var distance = Vector3.Distance(camera.transform.position, target.transform.position);
            Assert.That(camera.transform.position.z, Is.GreaterThan(-2f));
            Assert.That(distance, Is.LessThan(5f));
            Assert.That(distance, Is.GreaterThan(0f));
        }

        [UnityTest]
        public IEnumerator Camera_NoWallUsesFullDistance()
        {
            var target = new GameObject("Target");
            _created.Add(target);
            target.transform.position = Vector3.zero;
            var camera = CreateCamera(target.transform);

            yield return WaitFrames(3);

            var distance = Vector3.Distance(camera.transform.position, target.transform.position);
            Assert.That(distance, Is.EqualTo(5f).Within(0.01f));
        }
    }
}
