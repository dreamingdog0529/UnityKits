using System;
using System.Reflection;
using LitMotion;
using LitMotion.Extensions;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.LitMotionExtensions.Tests
{
    public class ReplacePreviousSpecTests
    {
        private static readonly MotionProperty CustomPropertyA = MotionProperty.Create(nameof(CustomPropertyA));
        private static readonly MotionProperty CustomPropertyB = MotionProperty.Create(nameof(CustomPropertyB));

        private GameObject _gameObject = null!;
        private Transform _transform = null!;

        [SetUp]
        public void SetUp()
        {
            ReplacePreviousRegistry.Clear();
            ManualMotionDispatcher.Default.Reset();
            _gameObject = new GameObject("ReplacePreviousSpec");
            _transform = _gameObject.transform;
        }

        [TearDown]
        public void TearDown()
        {
            if (_gameObject != null)
            {
                UnityEngine.Object.DestroyImmediate(_gameObject);
            }

            ManualMotionDispatcher.Default.Reset();
            ReplacePreviousRegistry.Clear();
        }

        private static void Update(double deltaTime)
        {
            ManualMotionDispatcher.Default.Update(deltaTime);
        }

        [Test]
        public void SecondMotionOnSameTargetAndPropertyCancelsFirst()
        {
            int firstCanceled = 0;
            int secondCompleted = 0;
            MotionHandle first = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => firstCanceled++).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);
            MotionHandle second = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnComplete(() => secondCompleted++).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(first.IsActive(), Is.False);
            Assert.That(firstCanceled, Is.EqualTo(1));
            Assert.That(second.IsActive(), Is.True);

            Update(1.0);
            Assert.That(secondCompleted, Is.EqualTo(1));
        }

        [Test]
        public void SameTargetDifferentPropertyRunsInParallel()
        {
            MotionHandle position = LMotion.Create(Vector3.zero, new Vector3(4f, 0f, 0f), 1f).WithScheduler(MotionScheduler.Manual).BindToPosition(_transform).ReplacePrevious(_transform, MotionProperty.Position);
            MotionHandle scale = LMotion.Create(Vector3.one, new Vector3(3f, 3f, 3f), 1f).WithScheduler(MotionScheduler.Manual).BindToLocalScale(_transform).ReplacePrevious(_transform, MotionProperty.LocalScale);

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
                MotionHandle first = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);
                MotionHandle second = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).Bind(_ => { }).ReplacePrevious(other.transform, MotionProperty.Position);

                Assert.That(first.IsActive(), Is.True);
                Assert.That(second.IsActive(), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void PlainMotionIsNotReplacedAndDoesNotReplace()
        {
            int plainCanceled = 0;
            MotionHandle plain = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => plainCanceled++).Bind(_ => { });
            MotionHandle replacing = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(plain.IsActive(), Is.True);
            Assert.That(plainCanceled, Is.EqualTo(0));
            Assert.That(replacing.IsActive(), Is.True);

            MotionHandle plainSecond = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).Bind(_ => { });
            Assert.That(replacing.IsActive(), Is.True);
            Assert.That(plainSecond.IsActive(), Is.True);
        }

        [Test]
        public void NewMotionAfterCompletionStartsCleanly()
        {
            int firstCompleted = 0;
            LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnComplete(() => firstCompleted++).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);
            Update(1.0);
            Assert.That(firstCompleted, Is.EqualTo(1));

            int secondCanceled = 0;
            MotionHandle second = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => secondCanceled++).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(second.IsActive(), Is.True);
            Assert.That(secondCanceled, Is.EqualTo(0));
        }

        [Test]
        public void ReplacementChainCancelsOnlyTheCurrentHolder()
        {
            int aCanceled = 0;
            int bCanceled = 0;
            LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => aCanceled++).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);
            LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => bCanceled++).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);
            MotionHandle c = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(aCanceled, Is.EqualTo(1));
            Assert.That(bCanceled, Is.EqualTo(1));
            Assert.That(c.IsActive(), Is.True);
        }

        [Test]
        public void ReplacementAppliesAcrossValueTypes()
        {
            int floatCanceled = 0;
            MotionHandle floatHandle = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => floatCanceled++).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);
            MotionHandle vectorHandle = LMotion.Create(Vector3.zero, Vector3.one, 1f).WithScheduler(MotionScheduler.Manual).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(floatHandle.IsActive(), Is.False);
            Assert.That(floatCanceled, Is.EqualTo(1));
            Assert.That(vectorHandle.IsActive(), Is.True);
        }

        [Test]
        public void ReentrantStartFromOnCancelIsReplacedByTheNewMotion()
        {
            int aCanceled = 0;
            int cCanceled = 0;
            MotionHandle cHandle = default;
            LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnCancel(() =>
                {
                    aCanceled++;
                    cHandle = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => cCanceled++).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);
                })
                .Bind(_ => { })
                .ReplacePrevious(_transform, MotionProperty.Position);

            MotionHandle b = LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).Bind(_ => { }).ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(aCanceled, Is.EqualTo(1));
            Assert.That(cCanceled, Is.EqualTo(1));
            Assert.That(cHandle.IsActive(), Is.False);
            Assert.That(b.IsActive(), Is.True);
        }

        [Test]
        public void InfiniteReentrancyFromOnCancelThrowsInvalidOperationException()
        {
            void StartRecursive()
            {
                LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(StartRecursive).RunWithoutBinding().ReplacePrevious(_transform, MotionProperty.Position);
            }

            StartRecursive();

            Assert.That(() => LMotion.Create(0f, 10f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(_transform, MotionProperty.Position), Throws.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void BindToPositionReachesTarget()
        {
            LMotion.Create(Vector3.zero, new Vector3(4f, 0f, 0f), 1f).WithScheduler(MotionScheduler.Manual).BindToPosition(_transform).ReplacePrevious(_transform, MotionProperty.Position);

            Update(0.5);
            Assert.That(_transform.position.x, Is.EqualTo(2f).Within(1e-4f));

            Update(0.5);
            Assert.That(_transform.position, Is.EqualTo(new Vector3(4f, 0f, 0f)));
        }

        [Test]
        public void BindToLocalRotationReplacesPrevious()
        {
            Quaternion targetRotation = Quaternion.Euler(0f, 90f, 0f);
            MotionHandle first = LMotion.Create(Quaternion.identity, Quaternion.Euler(0f, 45f, 0f), 1f).WithScheduler(MotionScheduler.Manual).BindToLocalRotation(_transform).ReplacePrevious(_transform, MotionProperty.LocalRotation);
            MotionHandle second = LMotion.Create(Quaternion.identity, targetRotation, 1f).WithScheduler(MotionScheduler.Manual).BindToLocalRotation(_transform).ReplacePrevious(_transform, MotionProperty.LocalRotation);

            Assert.That(first.IsActive(), Is.False);
            Assert.That(second.IsActive(), Is.True);

            Update(1.0);
            Assert.That(Quaternion.Angle(_transform.localRotation, targetRotation), Is.LessThan(1e-2f));
        }

        [Test]
        public void BindToAlphaReplacesPrevious()
        {
            var canvasGroup = _gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 0f;
            MotionHandle first = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).BindToAlpha(canvasGroup).ReplacePrevious(canvasGroup, MotionProperty.Alpha);
            MotionHandle second = LMotion.Create(0f, 0.5f, 1f).WithScheduler(MotionScheduler.Manual).BindToAlpha(canvasGroup).ReplacePrevious(canvasGroup, MotionProperty.Alpha);

            Assert.That(first.IsActive(), Is.False);
            Assert.That(second.IsActive(), Is.True);

            Update(1.0);
            Assert.That(canvasGroup.alpha, Is.EqualTo(0.5f).Within(1e-4f));
        }

        [Test]
        public void BindToAnchoredPositionReachesTarget()
        {
            var rectTransform = _gameObject.AddComponent<RectTransform>();
            LMotion.Create(Vector2.zero, new Vector2(10f, 20f), 1f).WithScheduler(MotionScheduler.Manual).BindToAnchoredPosition(rectTransform).ReplacePrevious(rectTransform, MotionProperty.AnchoredPosition);

            Update(1.0);
            Assert.That(rectTransform.anchoredPosition, Is.EqualTo(new Vector2(10f, 20f)));
        }

        [Test]
        public void CustomMotionPropertyIsolatesAndReplacesIndependently()
        {
            MotionHandle firstA = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(_transform, CustomPropertyA);
            MotionHandle firstB = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(_transform, CustomPropertyB);
            MotionHandle secondA = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(_transform, CustomPropertyA);

            Assert.That(firstA.IsActive(), Is.False);
            Assert.That(firstB.IsActive(), Is.True);
            Assert.That(secondA.IsActive(), Is.True);
        }

        [Test]
        public void NullTargetThrowsArgumentNullException()
        {
            MotionHandle handle = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding();

            Assert.That(() => handle.ReplacePrevious(null!, MotionProperty.Position), Throws.TypeOf<ArgumentNullException>());
            Assert.That(handle.IsActive(), Is.True);
        }

        [Test]
        public void DefaultMotionPropertyThrowsArgumentException()
        {
            MotionHandle handle = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding();

            Assert.That(() => handle.ReplacePrevious(_transform, default), Throws.TypeOf<ArgumentException>());
            Assert.That(handle.IsActive(), Is.True);
        }

        [Test]
        public void RegisteringSameHandleTwiceIsIdempotent()
        {
            int canceled = 0;
            MotionHandle handle = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => canceled++).RunWithoutBinding().ReplacePrevious(_transform, MotionProperty.Position);

            MotionHandle returned = handle.ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(returned, Is.EqualTo(handle));
            Assert.That(handle.IsActive(), Is.True);
            Assert.That(canceled, Is.EqualTo(0));
            Assert.That(ReplacePreviousRegistry.EntryCount, Is.EqualTo(1));
        }

        [Test]
        public void InactiveHandleCancelsPreviousAndDoesNotRegister()
        {
            int firstCanceled = 0;
            MotionHandle first = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => firstCanceled++).RunWithoutBinding().ReplacePrevious(_transform, MotionProperty.Position);

            MotionHandle inactive = default;
            MotionHandle returned = inactive.ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(returned, Is.EqualTo(inactive));
            Assert.That(first.IsActive(), Is.False);
            Assert.That(firstCanceled, Is.EqualTo(1));
            Assert.That(ReplacePreviousRegistry.EntryCount, Is.EqualTo(0));
        }

        [Test]
        public void DestroyedTargetCancelsExistingEntryAndDoesNotRegister()
        {
            var temporary = new GameObject("Temporary");
            Transform temporaryTransform = temporary.transform;
            int firstCanceled = 0;
            MotionHandle first = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).WithOnCancel(() => firstCanceled++).RunWithoutBinding().ReplacePrevious(temporaryTransform, MotionProperty.Position);

            UnityEngine.Object.DestroyImmediate(temporary);

            MotionHandle second = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding();
            MotionHandle returned = second.ReplacePrevious(temporaryTransform, MotionProperty.Position);

            Assert.That(returned, Is.EqualTo(second));
            Assert.That(first.IsActive(), Is.False);
            Assert.That(firstCanceled, Is.EqualTo(1));
            Assert.That(ReplacePreviousRegistry.EntryCount, Is.EqualTo(0));
        }

        [Test]
        public void CompletedAndDestroyedEntriesAreSweptWhenThresholdIsReached()
        {
            int completedBeforeTrigger = ReplacePreviousRegistry.InitialSweepThreshold - 1;
            for (int i = 0; i < completedBeforeTrigger; i++)
            {
                var temp = new GameObject($"Dead_{i}");
                LMotion.Create(0f, 1f, 0.5f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(temp.transform, MotionProperty.Position);
                UnityEngine.Object.DestroyImmediate(temp);
            }

            Update(1.0);

            MotionHandle active = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(active.IsActive(), Is.True);
            Assert.That(ReplacePreviousRegistry.EntryCount, Is.EqualTo(1));
            Assert.That(ReplacePreviousRegistry.SweepThreshold, Is.EqualTo(ReplacePreviousRegistry.InitialSweepThreshold));
        }

        [Test]
        public void SweepThresholdScalesWithActiveEntriesAndShrinksAfterPruning()
        {
            int initialThreshold = ReplacePreviousRegistry.InitialSweepThreshold;
            for (int i = 0; i < initialThreshold; i++)
            {
                var temp = new GameObject($"Burst_{i}");
                LMotion.Create(0f, 1f, 0.5f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(temp.transform, MotionProperty.Position);
                UnityEngine.Object.DestroyImmediate(temp);
            }

            int scaledThreshold = ReplacePreviousRegistry.SweepThreshold;
            Assert.That(scaledThreshold, Is.GreaterThan(initialThreshold));

            Update(1.0);

            int remainingUntilSweep = scaledThreshold - ReplacePreviousRegistry.EntryCount - 1;
            for (int i = 0; i < remainingUntilSweep; i++)
            {
                var temp = new GameObject($"FollowUp_{i}");
                LMotion.Create(0f, 1f, 0.5f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(temp.transform, MotionProperty.Position);
                UnityEngine.Object.DestroyImmediate(temp);
            }

            Update(1.0);

            MotionHandle active = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(active.IsActive(), Is.True);
            Assert.That(ReplacePreviousRegistry.EntryCount, Is.EqualTo(1));
            Assert.That(ReplacePreviousRegistry.SweepThreshold, Is.EqualTo(initialThreshold));
        }

        [Test]
        public void SubsystemRegistrationMethodClearsRegistryAndResetsThreshold()
        {
            int activeCount = ReplacePreviousRegistry.InitialSweepThreshold;
            var objects = new GameObject[activeCount];
            try
            {
                for (int i = 0; i < activeCount; i++)
                {
                    objects[i] = new GameObject($"Active_{i}");
                    LMotion.Create(0f, 1f, 10f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(objects[i].transform, MotionProperty.Position);
                }

                Assert.That(ReplacePreviousRegistry.EntryCount, Is.EqualTo(activeCount));
                Assert.That(ReplacePreviousRegistry.SweepThreshold, Is.GreaterThan(ReplacePreviousRegistry.InitialSweepThreshold));

                MethodInfo? resetMethod = null;
                foreach (MethodInfo method in typeof(ReplacePreviousRegistry).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    RuntimeInitializeOnLoadMethodAttribute? attribute = method.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>();
                    if (attribute is not null && attribute.loadType == RuntimeInitializeLoadType.SubsystemRegistration)
                    {
                        resetMethod = method;
                        break;
                    }
                }

                Assert.That(resetMethod, Is.Not.Null);
                resetMethod!.Invoke(null, null);

                Assert.That(ReplacePreviousRegistry.EntryCount, Is.EqualTo(0));
                Assert.That(ReplacePreviousRegistry.SweepThreshold, Is.EqualTo(ReplacePreviousRegistry.InitialSweepThreshold));
            }
            finally
            {
                for (int i = 0; i < objects.Length; i++)
                {
                    if (objects[i] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(objects[i]);
                    }
                }
            }
        }

        [Test]
        public void ReplacePreviousAfterWarmupAllocatesNothing()
        {
            LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding().ReplacePrevious(_transform, MotionProperty.Position);
            MotionHandle next = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding();

            long before = GC.GetAllocatedBytesForCurrentThread();
            next.ReplacePrevious(_transform, MotionProperty.Position);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0));
        }
    }
}
