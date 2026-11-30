using NUnit.Framework;
using UnityEngine;

namespace EaseChain.Unity.Tests
{
    public class UnityAdapterTests
    {
        private GameObject _gameObject;

        [SetUp]
        public void SetUp()
        {
            TweenEngine.Clear();
            _gameObject = new GameObject("TweenTest");
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_gameObject);
            TweenEngine.Clear();
        }

        [Test]
        public void TweenPositionReachesTarget()
        {
            Transform transform = _gameObject.transform;
            TweenHandle handle = transform.TweenPosition(new Vector3(4f, 0f, 0f), 1f);

            TweenEngine.Update(0.5f);
            Assert.That(transform.position.x, Is.EqualTo(2f).Within(1e-4f));

            TweenEngine.Update(0.5f);
            Assert.That(transform.position, Is.EqualTo(new Vector3(4f, 0f, 0f)));
            Assert.That(handle.IsAlive, Is.False);
        }

        [Test]
        public void SamePropertyConflictCancelsPreviousTween()
        {
            Transform transform = _gameObject.transform;
            TweenHandle first = transform.TweenPosition(new Vector3(4f, 0f, 0f), 1f);
            TweenHandle second = transform.TweenPosition(new Vector3(8f, 0f, 0f), 1f);

            Assert.That(first.IsAlive, Is.False);
            Assert.That(first.Finish, Is.EqualTo(TweenFinish.Cancelled));
            Assert.That(second.IsAlive, Is.True);
        }

        [Test]
        public void DifferentPropertiesRunInParallel()
        {
            Transform transform = _gameObject.transform;
            TweenHandle position = transform.TweenPosition(new Vector3(4f, 0f, 0f), 1f);
            TweenHandle scale = transform.TweenScale(new Vector3(3f, 3f, 3f), 1f);

            Assert.That(position.IsAlive, Is.True);
            Assert.That(scale.IsAlive, Is.True);

            TweenEngine.Update(1f);
            Assert.That(transform.position, Is.EqualTo(new Vector3(4f, 0f, 0f)));
            Assert.That(transform.localScale, Is.EqualTo(new Vector3(3f, 3f, 3f)));
        }

        [Test]
        public void CurveEaseAppliesCurveShape()
        {
            Transform transform = _gameObject.transform;
            var curve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 0.5f));
            Tween
                .Create<Vector3, Vector3Interpolator>(Vector3.zero, new Vector3(4f, 0f, 0f), 1f)
                .SetCurve(curve)
                .Start(transform, static (value, target) => target.position = value);

            TweenEngine.Update(1f);

            Assert.That(transform.position.x, Is.EqualTo(2f).Within(1e-4f));
        }

        [Test]
        public void UnscaledTweenIgnoresScaledChannel()
        {
            Transform transform = _gameObject.transform;
            Tween
                .Create<Vector3, Vector3Interpolator>(Vector3.zero, new Vector3(4f, 0f, 0f), 1f)
                .SetUnscaledTime()
                .Start(transform, static (value, target) => target.position = value);

            TweenEngine.Update(1f);
            Assert.That(transform.position, Is.EqualTo(Vector3.zero));

            TweenEngine.UpdateUnscaled(1f);
            Assert.That(transform.position, Is.EqualTo(new Vector3(4f, 0f, 0f)));
        }

        [Test]
        public void TweenAnchoredPositionReachesTarget()
        {
            var rectTransform = _gameObject.AddComponent<RectTransform>();
            rectTransform.TweenAnchoredPosition(new Vector2(10f, 20f), 1f);

            TweenEngine.Update(1f);

            Assert.That(rectTransform.anchoredPosition, Is.EqualTo(new Vector2(10f, 20f)));
        }

        [Test]
        public void TweenAlphaReachesTarget()
        {
            var canvasGroup = _gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 0f;
            canvasGroup.TweenAlpha(1f, 1f);

            TweenEngine.Update(0.5f);
            Assert.That(canvasGroup.alpha, Is.EqualTo(0.5f).Within(1e-4f));

            TweenEngine.Update(0.5f);
            Assert.That(canvasGroup.alpha, Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void InterpolatorsMatchUnityAtHalfway()
        {
            var v3 = new Vector3Interpolator();
            Assert.That(
                v3.Lerp(Vector3.zero, new Vector3(2f, 4f, 6f), 0.5f),
                Is.EqualTo(Vector3.Lerp(Vector3.zero, new Vector3(2f, 4f, 6f), 0.5f))
            );

            var color = new ColorInterpolator();
            Assert.That(
                color.Lerp(Color.black, Color.white, 0.5f),
                Is.EqualTo(Color.Lerp(Color.black, Color.white, 0.5f))
            );

            var quaternion = new QuaternionInterpolator();
            Quaternion from = Quaternion.Euler(0f, 0f, 0f);
            Quaternion to = Quaternion.Euler(0f, 90f, 0f);
            Assert.That(
                Quaternion.Angle(quaternion.Lerp(from, to, 0.5f), Quaternion.Slerp(from, to, 0.5f)),
                Is.LessThan(0.01f)
            );
            Assert.That(quaternion.Zero, Is.EqualTo(Quaternion.identity));
        }
    }
}
