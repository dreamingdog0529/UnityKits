using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Movement.Camera;

namespace UnityKits.Movement.Tests
{
    public sealed class FollowCameraTrackingTests
    {
        [UnityTest]
        public IEnumerator FollowCamera_TracksTargetWithOffset()
        {
            var target = new GameObject("Target");
            target.transform.position = new Vector3(0f, 1f, 0f);
            var cameraObject = new GameObject("FollowCamera");
            var camera = cameraObject.AddComponent<FollowCamera>();
            camera.Target = target.transform;
            camera.Distance = 5f;
            camera.YawDegrees = 0f;
            camera.PitchDegrees = 20f;

            yield return null;
            yield return null;

            var expected = target.transform.position + new Vector3(0f, 1.71f, -4.70f);
            Assert.That(cameraObject.transform.position.x, Is.EqualTo(expected.x).Within(0.02f));
            Assert.That(cameraObject.transform.position.y, Is.EqualTo(expected.y).Within(0.02f));
            Assert.That(cameraObject.transform.position.z, Is.EqualTo(expected.z).Within(0.02f));

            // 注視点の方向を向いている。
            var toTarget = (target.transform.position - cameraObject.transform.position).normalized;
            Assert.That(
                Vector3.Dot(cameraObject.transform.forward, toTarget),
                Is.GreaterThan(0.999f)
            );

            // 対象が動けば追随する。
            target.transform.position = new Vector3(3f, 1f, 2f);
            yield return null;

            var expectedMoved = target.transform.position + new Vector3(0f, 1.71f, -4.70f);
            Assert.That(
                cameraObject.transform.position.x,
                Is.EqualTo(expectedMoved.x).Within(0.02f)
            );
            Assert.That(
                cameraObject.transform.position.z,
                Is.EqualTo(expectedMoved.z).Within(0.02f)
            );

            Object.Destroy(target);
            Object.Destroy(cameraObject);
        }
    }
}
