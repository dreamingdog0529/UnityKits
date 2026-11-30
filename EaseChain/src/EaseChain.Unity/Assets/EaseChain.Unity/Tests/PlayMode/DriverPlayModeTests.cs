using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EaseChain.Unity.Tests
{
    public class DriverPlayModeTests
    {
        [UnityTest]
        public IEnumerator DriverMovesTransformWithoutManualUpdate()
        {
            var gameObject = new GameObject("DriverTest");
            try
            {
                Transform transform = gameObject.transform;
                TweenHandle handle = transform.TweenPosition(new Vector3(1f, 0f, 0f), 0.1f);

                int frames = 0;
                while (handle.IsAlive && frames < 1800)
                {
                    yield return null;
                    frames++;
                }

                Assert.That(
                    handle.IsAlive,
                    Is.False,
                    "driver did not finish the tween within 1800 frames"
                );
                Assert.That(transform.position, Is.EqualTo(new Vector3(1f, 0f, 0f)));
            }
            finally
            {
                Object.Destroy(gameObject);
                TweenEngine.Clear();
            }
        }
    }
}
