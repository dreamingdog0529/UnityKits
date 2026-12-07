using System.Collections;
using LitMotion;
using LitMotion.Extensions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.LitMotionExtensions.Tests
{
    public class DriverPlayModeTests
    {
        private const int MaxFrames = 1800;

        [SetUp]
        public void SetUp()
        {
            MotionRegistry.Default.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            MotionRegistry.Default.Clear();
        }

        [UnityTest]
        public IEnumerator MotionMovesTransformWithoutManualUpdate()
        {
            var gameObject = new GameObject("DriverTest");
            try
            {
                Transform transform = gameObject.transform;
                MotionHandle handle = LMotion
                    .Create(Vector3.zero, new Vector3(1f, 0f, 0f), 0.1f)
                    .BindToPosition(transform)
                    .ReplacePrevious(transform, MotionProperty.Position);

                int frames = 0;
                while (handle.IsActive() && frames < MaxFrames)
                {
                    yield return null;
                    frames++;
                }

                Assert.That(handle.IsActive(), Is.False, "motion did not finish within frame limit");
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
                MotionHandle first = LMotion
                    .Create(Vector3.zero, new Vector3(1f, 0f, 0f), 10f)
                    .BindToPosition(transform)
                    .ReplacePrevious(transform, MotionProperty.Position);
                MotionHandle second = LMotion
                    .Create(Vector3.zero, new Vector3(2f, 0f, 0f), 0.1f)
                    .BindToPosition(transform)
                    .ReplacePrevious(transform, MotionProperty.Position);

                Assert.That(first.IsActive(), Is.False);
                Assert.That(second.IsActive(), Is.True);

                int frames = 0;
                while (second.IsActive() && frames < MaxFrames)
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

        [UnityTest]
        public IEnumerator WaitAllAsyncCompletesInPlayMode()
        {
            var gameObject = new GameObject("WaitAllPlayModeTest");
            try
            {
                Transform transform = gameObject.transform;
                LMotion
                    .Create(Vector3.zero, new Vector3(3f, 0f, 0f), 0.05f)
                    .BindToPosition(transform)
                    .ReplacePrevious(transform, MotionProperty.Position);
                LMotion
                    .Create(Vector3.one, new Vector3(2f, 2f, 2f), 0.1f)
                    .BindToLocalScale(transform)
                    .ReplacePrevious(transform, MotionProperty.LocalScale);

                var waitTask = MotionRegistry.Default.ForTarget(transform).WaitAllAsync().AsTask();
                int frames = 0;
                while (!waitTask.IsCompleted && frames < MaxFrames)
                {
                    yield return null;
                    frames++;
                }

                Assert.That(waitTask.IsCompletedSuccessfully, Is.True);
                Assert.That(transform.position, Is.EqualTo(new Vector3(3f, 0f, 0f)));
                Assert.That(transform.localScale, Is.EqualTo(new Vector3(2f, 2f, 2f)));
            }
            finally
            {
                Object.Destroy(gameObject);
            }
        }
    }
}
