using System.Collections;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Tween.Unity.Tests.PlayMode
{
    [TestFixture]
    public sealed class TweenPlayerLoopPlayModeTests
    {
        [TearDown]
        public void TearDown()
        {
            Tween.CancelAll();
        }

        [UnityTest]
        public IEnumerator DefaultRunner_DrivesTransformViaPlayerLoop()
        {
            var go = new GameObject("PlayModeTweenTarget");
            try
            {
                go.transform.localScale = Vector3.one;
                var completed = false;
                var handle = go
                    .transform.TweenLocalScale(Vector3.one * 2f, 0.1f)
                    .SetEase(Ease.OutQuad)
                    .OnComplete(() => completed = true);

                var timeout = UnityEngine.Time.realtimeSinceStartup + 2f;
                while (handle.IsActive && UnityEngine.Time.realtimeSinceStartup < timeout)
                {
                    yield return null;
                }

                Assert.That(completed, Is.True);
                Assert.That(go.transform.localScale.x, Is.EqualTo(2f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.Destroy(go);
            }
        }

        [UnityTest]
        public IEnumerator DestroyedGameObject_AutoCancelsInPlayMode()
        {
            var go = new GameObject("PlayModeDestroyTarget");
            var handle = go.transform.TweenLocalPosition(new Vector3(5f, 0f, 0f), 1f);
            Assert.That(handle.IsActive, Is.True);

            UnityEngine.Object.Destroy(go);
            yield return null;
            yield return null;

            Assert.That(handle.IsActive, Is.False);
        }

        [Test]
        public async Task ToAwaitable_CompletesViaPlayerLoop()
        {
            var go = new GameObject("PlayModeAwaitableTarget");
            try
            {
                var handle = go.transform.TweenLocalScale(Vector3.one * 1.5f, 0.05f);
                await handle.ToAwaitable();

                Assert.That(handle.IsActive, Is.False);
                Assert.That(go.transform.localScale.x, Is.EqualTo(1.5f).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.Destroy(go);
            }
        }
    }
}
