using System.Collections.Generic;
using LitMotion;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.LitMotion.Tests
{
    public class ReplacePreviousSpecTests
    {
        private GameObject _gameObject;
        private Transform _transform;

        [SetUp]
        public void SetUp()
        {
            ManualMotionDispatcher.Default.Reset();
            _gameObject = new GameObject("ReplacePreviousSpec");
            _transform = _gameObject.transform;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_gameObject);
            ManualMotionDispatcher.Default.Reset();
        }

        private static void Update(double deltaTime)
        {
            ManualMotionDispatcher.Default.Update(deltaTime);
        }

        [Test]
        public void SecondMotionOnSameTargetAndPropertyCancelsFirst()
        {
            int firstCancelled = 0;
            int secondCompleted = 0;
            MotionHandle first = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => firstCancelled++).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });
            MotionHandle second = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnComplete(() => secondCompleted++).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });

            Assert.That(first.IsActive(), Is.False);
            Assert.That(firstCancelled, Is.EqualTo(1));
            Assert.That(second.IsActive(), Is.True);

            Update(1.0);
            Assert.That(secondCompleted, Is.EqualTo(1));
        }

        [Test]
        public void SameTargetDifferentPropertyRunsInParallel()
        {
            MotionHandle position = LMotion.Create(Vector3.zero, new Vector3(4f, 0f, 0f), 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(_transform, MotionProperty.Position).BindToPosition(_transform);
            MotionHandle scale = LMotion.Create(Vector3.one, new Vector3(3f, 3f, 3f), 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(_transform, MotionProperty.Scale).BindToScale(_transform);

            Assert.That(position.IsActive(), Is.True);
            Assert.That(scale.IsActive(), Is.True);

            Update(1.0);
            Assert.That(_transform.position, Is.EqualTo(new Vector3(4f, 0f, 0f)));
            Assert.That(_transform.localScale, Is.EqualTo(new Vector3(3f, 3f, 3f)));
        }

        [Test]
        public void DifferentTargetsRunInParallel()
        {
            var other = new GameObject("Other");
            try
            {
                MotionHandle first = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });
                MotionHandle second = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(other.transform, MotionProperty.Position).Bind(_ => { });

                Assert.That(first.IsActive(), Is.True);
                Assert.That(second.IsActive(), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void PlainMotionIsNotReplacedAndDoesNotReplace()
        {
            int plainCancelled = 0;
            MotionHandle plain = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => plainCancelled++).Bind(_ => { });
            MotionHandle replacing = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });

            Assert.That(plain.IsActive(), Is.True);
            Assert.That(plainCancelled, Is.EqualTo(0));
            Assert.That(replacing.IsActive(), Is.True);

            MotionHandle plainSecond = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).Bind(_ => { });
            Assert.That(replacing.IsActive(), Is.True);
            Assert.That(plainSecond.IsActive(), Is.True);
        }

        [Test]
        public void NewMotionAfterCompletionStartsCleanly()
        {
            int firstCompleted = 0;
            LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnComplete(() => firstCompleted++).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });
            Update(1.0);
            Assert.That(firstCompleted, Is.EqualTo(1));

            int secondCancelled = 0;
            MotionHandle second = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => secondCancelled++).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });

            Assert.That(second.IsActive(), Is.True);
            Assert.That(secondCancelled, Is.EqualTo(0));
        }

        [Test]
        public void ReplacementChainCancelsOnlyTheCurrentHolder()
        {
            int aCancelled = 0;
            int bCancelled = 0;
            LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => aCancelled++).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });
            LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => bCancelled++).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });
            MotionHandle c = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });

            Assert.That(aCancelled, Is.EqualTo(1));
            Assert.That(bCancelled, Is.EqualTo(1));
            Assert.That(c.IsActive(), Is.True);
        }

        [Test]
        public void ReplacementAppliesAcrossValueTypes()
        {
            int floatCancelled = 0;
            MotionHandle floatHandle = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => floatCancelled++).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });
            MotionHandle vectorHandle = LMotion.Create(Vector3.zero, Vector3.one, 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });

            Assert.That(floatHandle.IsActive(), Is.False);
            Assert.That(floatCancelled, Is.EqualTo(1));
            Assert.That(vectorHandle.IsActive(), Is.True);
        }

        [Test]
        public void ReentrantStartFromOnCancelIsReplacedByTheNewMotion()
        {
            int aCancelled = 0;
            int cCancelled = 0;
            MotionHandle cHandle = default;
            LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnCancel(() =>
                {
                    aCancelled++;
                    cHandle = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => cCancelled++).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });
                })
                .ReplacePrevious(_transform, MotionProperty.Position)
                .Bind(_ => { });

            MotionHandle b = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(_transform, MotionProperty.Position).Bind(_ => { });

            Assert.That(aCancelled, Is.EqualTo(1));
            Assert.That(cCancelled, Is.EqualTo(1));
            Assert.That(cHandle.IsActive(), Is.False);
            Assert.That(b.IsActive(), Is.True);
        }

        [Test]
        public void BindToPositionReachesTarget()
        {
            LMotion.Create(Vector3.zero, new Vector3(4f, 0f, 0f), 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(_transform, MotionProperty.Position).BindToPosition(_transform);

            Update(0.5);
            Assert.That(_transform.position.x, Is.EqualTo(2f).Within(1e-4f));

            Update(0.5);
            Assert.That(_transform.position, Is.EqualTo(new Vector3(4f, 0f, 0f)));
        }

        [Test]
        public void BindToAlphaReplacesPrevious()
        {
            var canvasGroup = _gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 0f;
            MotionHandle first = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(canvasGroup, MotionProperty.Alpha).BindToAlpha(canvasGroup);
            MotionHandle second = LMotion.Create(0f, 0.5f, 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(canvasGroup, MotionProperty.Alpha).BindToAlpha(canvasGroup);

            Assert.That(first.IsActive(), Is.False);
            Assert.That(second.IsActive(), Is.True);

            Update(1.0);
            Assert.That(canvasGroup.alpha, Is.EqualTo(0.5f).Within(1e-4f));
        }

        [Test]
        public void BindToAnchoredPositionReachesTarget()
        {
            var rectTransform = _gameObject.AddComponent<RectTransform>();
            LMotion.Create(Vector2.zero, new Vector2(10f, 20f), 1f).WithScheduler(MotionScheduler.Manual).ReplacePrevious(rectTransform, MotionProperty.AnchoredPosition).BindToAnchoredPosition(rectTransform);

            Update(1.0);
            Assert.That(rectTransform.anchoredPosition, Is.EqualTo(new Vector2(10f, 20f)));
        }
    }
}
