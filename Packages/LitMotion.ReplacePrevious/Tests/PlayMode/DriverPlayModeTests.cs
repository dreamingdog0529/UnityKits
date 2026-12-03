using System.Collections;
using LitMotion;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.LitMotion.Tests
{
    public class DriverPlayModeTests
    {
        [UnityTest]
        public IEnumerator MotionMovesTransformWithoutManualUpdate()
        {
            var gameObject = new GameObject("DriverTest");
            try
            {
                Transform transform = gameObject.transform;
                MotionHandle handle = LMotion.Create(Vector3.zero, new Vector3(1f, 0f, 0f), 0.1f).ReplacePrevious(transform, MotionProperty.Position).BindToPosition(transform);

                int frames = 0;
                while (handle.IsActive() && frames < 1800)
                {
                    yield return null;
                    frames++;
                }

                Assert.That(handle.IsActive(), Is.False, "motion did not finish within 1800 frames");
                Assert.That(transform.position, Is.EqualTo(new Vector3(1f, 0f, 0f)));
            }
            finally
            {
                Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator SecondMotionReplacesFirstInPlayMode()
        {
            var gameObject = new GameObject("ReplaceDriverTest");
            try
            {
                Transform transform = gameObject.transform;
                MotionHandle first = LMotion.Create(Vector3.zero, new Vector3(1f, 0f, 0f), 10f).ReplacePrevious(transform, MotionProperty.Position).BindToPosition(transform);
                MotionHandle second = LMotion.Create(Vector3.zero, new Vector3(2f, 0f, 0f), 0.1f).ReplacePrevious(transform, MotionProperty.Position).BindToPosition(transform);

                Assert.That(first.IsActive(), Is.False);
                Assert.That(second.IsActive(), Is.True);

                int frames = 0;
                while (second.IsActive() && frames < 1800)
                {
                    yield return null;
                    frames++;
                }

                Assert.That(transform.position, Is.EqualTo(new Vector3(2f, 0f, 0f)));
            }
            finally
            {
                Object.Destroy(gameObject);
            }
        }
    }
}
