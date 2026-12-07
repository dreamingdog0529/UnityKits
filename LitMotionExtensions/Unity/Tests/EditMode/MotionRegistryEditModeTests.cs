using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using LitMotion;
using LitMotion.Extensions;
using NUnit.Framework;
using UnityEngine;
#if UNITYKITS_LITMOTIONEXTENSIONS_R3
using R3;
#endif
#if UNITYKITS_LITMOTIONEXTENSIONS_VCONTAINER
using VContainer;
#endif
#if UNITYKITS_LITMOTIONEXTENSIONS_DEBUG
using System.Text.Json;
using UnityKits.Debug;
using UnityKits.LitMotionExtensions.Debug;
#endif

namespace UnityKits.LitMotionExtensions.Tests
{
    public class MotionRegistryEditModeTests
    {
        private static readonly MotionProperty CustomPropertyA = MotionProperty.Create(nameof(CustomPropertyA));
        private static readonly MotionProperty CustomPropertyB = MotionProperty.Create(nameof(CustomPropertyB));

        private GameObject _gameObject = null!;
        private Transform _transform = null!;

        [SetUp]
        public void SetUp()
        {
            MotionRegistry.Default.Clear();
            ManualMotionDispatcher.Default.Reset();
            _gameObject = new GameObject("MotionRegistryEditModeTest");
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
            MotionRegistry.Default.Clear();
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
            MotionHandle first = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnCancel(() => firstCanceled++)
                .Bind(_ => { })
                .ReplacePrevious(_transform, MotionProperty.Position);
            MotionHandle second = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnComplete(() => secondCompleted++)
                .Bind(_ => { })
                .ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(first.IsActive(), Is.False);
            Assert.That(firstCanceled, Is.EqualTo(1));
            Assert.That(second.IsActive(), Is.True);

            Update(1.0);
            Assert.That(secondCompleted, Is.EqualTo(1));
        }

        [Test]
        public void ReplacePreviousWithCompleteBehaviorCompletesFirstMotion()
        {
            int firstCompleted = 0;
            int firstCanceled = 0;
            LMotion
                .Create(Vector3.zero, new Vector3(10f, 0f, 0f), 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnComplete(() => firstCompleted++)
                .WithOnCancel(() => firstCanceled++)
                .BindToPosition(_transform)
                .ReplacePrevious(_transform, MotionProperty.Position);

            MotionHandle second = LMotion
                .Create(new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f), 1f)
                .WithScheduler(MotionScheduler.Manual)
                .BindToPosition(_transform)
                .ReplacePrevious(_transform, MotionProperty.Position, ReplaceBehavior.Complete);

            Assert.That(firstCompleted, Is.EqualTo(1));
            Assert.That(firstCanceled, Is.EqualTo(0));
            Assert.That(second.IsActive(), Is.True);

            Update(1.0);
            Assert.That(_transform.position, Is.EqualTo(new Vector3(20f, 0f, 0f)));
        }

        [Test]
        public void SameTargetDifferentPropertyAndDifferentTargetsRunInParallel()
        {
            var other = new GameObject("Other");
            try
            {
                MotionHandle position = LMotion
                    .Create(Vector3.zero, new Vector3(4f, 0f, 0f), 1f)
                    .WithScheduler(MotionScheduler.Manual)
                    .BindToPosition(_transform)
                    .ReplacePrevious(_transform, MotionProperty.Position);
                MotionHandle scale = LMotion
                    .Create(Vector3.one, new Vector3(3f, 3f, 3f), 1f)
                    .WithScheduler(MotionScheduler.Manual)
                    .BindToLocalScale(_transform)
                    .ReplacePrevious(_transform, MotionProperty.LocalScale);
                MotionHandle otherPosition = LMotion
                    .Create(Vector3.zero, new Vector3(2f, 0f, 0f), 1f)
                    .WithScheduler(MotionScheduler.Manual)
                    .BindToPosition(other.transform)
                    .ReplacePrevious(other.transform, MotionProperty.Position);

                Assert.That(position.IsActive(), Is.True);
                Assert.That(scale.IsActive(), Is.True);
                Assert.That(otherPosition.IsActive(), Is.True);

                Update(1.0);
                Assert.That(_transform.position, Is.EqualTo(new Vector3(4f, 0f, 0f)));
                Assert.That(_transform.localScale, Is.EqualTo(new Vector3(3f, 3f, 3f)));
                Assert.That(other.transform.position, Is.EqualTo(new Vector3(2f, 0f, 0f)));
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
            MotionHandle plain = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnCancel(() => plainCanceled++)
                .Bind(_ => { });
            MotionHandle replacing = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .Bind(_ => { })
                .ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(plain.IsActive(), Is.True);
            Assert.That(plainCanceled, Is.EqualTo(0));
            Assert.That(replacing.IsActive(), Is.True);
        }

        [Test]
        public void ForTargetFluentScopeControlsTargetMotions()
        {
            MotionHandle pos = LMotion
                .Create(Vector3.zero, new Vector3(5f, 0f, 0f), 1f)
                .WithScheduler(MotionScheduler.Manual)
                .BindToPosition(_transform)
                .ReplacePrevious(_transform, MotionProperty.Position);
            MotionHandle scale = LMotion
                .Create(Vector3.one, new Vector3(2f, 2f, 2f), 1f)
                .WithScheduler(MotionScheduler.Manual)
                .BindToLocalScale(_transform)
                .ReplacePrevious(_transform, MotionProperty.LocalScale);

            MotionTargetScope scope = MotionRegistry.Default.ForTarget(_transform);
            Assert.That(scope.IsActive(MotionProperty.Position), Is.True);
            Assert.That(scope.TryGet(MotionProperty.LocalScale, out MotionHandle foundScale), Is.True);
            Assert.That(foundScale, Is.EqualTo(scale));

            scope.Cancel(MotionProperty.Position).Complete(MotionProperty.LocalScale);

            Assert.That(pos.IsActive(), Is.False);
            Assert.That(scale.IsActive(), Is.False);
            Assert.That(_transform.localScale, Is.EqualTo(new Vector3(2f, 2f, 2f)));
            Assert.That(scope.IsActive(MotionProperty.Position), Is.False);
            Assert.That(scope.IsActive(MotionProperty.LocalScale), Is.False);
        }

        [Test]
        public void IsolatedRegistryDoesNotInterfereWithDefaultRegistry()
        {
            using MotionRegistry isolated = MotionRegistry
                .Create()
                .WithInitialSweepThreshold(8)
                .WithMaxReentrancyDepth(4)
                .Build();

            MotionHandle defaultHandle = LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);
            MotionHandle isolatedHandle = LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(isolated, _transform, MotionProperty.Position);

            Assert.That(defaultHandle.IsActive(), Is.True);
            Assert.That(isolatedHandle.IsActive(), Is.True);

            isolated.Dispose();

            Assert.That(isolatedHandle.IsActive(), Is.False);
            Assert.That(defaultHandle.IsActive(), Is.True);
        }

        [Test]
        public void WaitAsyncAndWaitAllAsyncCompleteWhenMotionsFinish()
        {
            LMotion
                .Create(0f, 1f, 0.5f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, CustomPropertyA);
            LMotion
                .Create(0f, 1f, 1.0f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, CustomPropertyB);

            ValueTask waitSingle = MotionRegistry.Default.WaitAsync(_transform, CustomPropertyA);
            ValueTask waitAll = MotionRegistry.Default.ForTarget(_transform).WaitAllAsync();

            Assert.That(waitSingle.IsCompleted, Is.False);
            Assert.That(waitAll.IsCompleted, Is.False);

            Update(0.5);
            Assert.That(waitSingle.IsCompletedSuccessfully, Is.True);
            Assert.That(waitAll.IsCompleted, Is.False);

            Update(0.5);
            Assert.That(waitAll.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public void ReentrantStartFromOnCancelIsReplacedAndInfiniteReentrancyThrows()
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
                    cHandle = LMotion
                        .Create(0f, 10f, 1f)
                        .WithScheduler(MotionScheduler.Manual)
                        .WithOnCancel(() => cCanceled++)
                        .RunWithoutBinding()
                        .ReplacePrevious(_transform, MotionProperty.Position);
                })
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);

            MotionHandle b = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(aCanceled, Is.EqualTo(1));
            Assert.That(cCanceled, Is.EqualTo(1));
            Assert.That(cHandle.IsActive(), Is.False);
            Assert.That(b.IsActive(), Is.True);

            MotionRegistry.Default.Clear();
            void StartRecursive()
            {
                LMotion
                    .Create(0f, 10f, 1f)
                    .WithScheduler(MotionScheduler.Manual)
                    .WithOnCancel(StartRecursive)
                    .RunWithoutBinding()
                    .ReplacePrevious(_transform, MotionProperty.Position);
            }

            StartRecursive();
            Assert.That(
                () =>
                    LMotion
                        .Create(0f, 10f, 1f)
                        .WithScheduler(MotionScheduler.Manual)
                        .RunWithoutBinding()
                        .ReplacePrevious(_transform, MotionProperty.Position),
                Throws.TypeOf<InvalidOperationException>()
            );
        }

        [Test]
        public void NullTargetDefaultPropertyInactiveHandleAndDestroyedTargetAreHandledSafely()
        {
            MotionHandle handle = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding();
            Assert.That(
                () => handle.ReplacePrevious(null!, MotionProperty.Position),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(() => handle.ReplacePrevious(_transform, default), Throws.TypeOf<ArgumentException>());
            Assert.That(handle.IsActive(), Is.True);

            int firstCanceled = 0;
            MotionHandle first = LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnCancel(() => firstCanceled++)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);

            MotionHandle inactive = default;
            inactive.ReplacePrevious(_transform, MotionProperty.Position);
            Assert.That(first.IsActive(), Is.False);
            Assert.That(firstCanceled, Is.EqualTo(1));
            Assert.That(MotionRegistry.Default.EntryCount, Is.EqualTo(0));

            var temporary = new GameObject("Temporary");
            Transform tempTransform = temporary.transform;
            int tempCanceled = 0;
            LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnCancel(() => tempCanceled++)
                .RunWithoutBinding()
                .ReplacePrevious(tempTransform, MotionProperty.Position);

            UnityEngine.Object.DestroyImmediate(temporary);

            MotionHandle afterDestroy = LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(tempTransform, MotionProperty.Position);

            Assert.That(tempCanceled, Is.EqualTo(1));
            Assert.That(afterDestroy.IsActive(), Is.True);
            Assert.That(MotionRegistry.Default.EntryCount, Is.EqualTo(0));
        }

        [Test]
        public void SubsystemRegistrationMethodClearsDefaultRegistry()
        {
            LMotion
                .Create(0f, 1f, 10f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(MotionRegistry.Default.EntryCount, Is.EqualTo(1));

            MethodInfo? resetMethod = null;
            foreach (
                MethodInfo method in typeof(MotionRegistry).GetMethods(
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public
                )
            )
            {
                RuntimeInitializeOnLoadMethodAttribute? attr =
                    method.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>();
                if (attr is not null && attr.loadType == RuntimeInitializeLoadType.SubsystemRegistration)
                {
                    resetMethod = method;
                    break;
                }
            }

            Assert.That(resetMethod, Is.Not.Null);
            resetMethod!.Invoke(null, null);
            Assert.That(MotionRegistry.Default.EntryCount, Is.EqualTo(0));
            Assert.That(
                MotionRegistry.Default.SweepThreshold,
                Is.EqualTo(MotionRegistry.Default.InitialSweepThreshold)
            );
        }

        [Test]
        public void ReplacePreviousAfterWarmupAllocatesNothing()
        {
            LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);
            LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);
            MotionHandle next = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.Manual).RunWithoutBinding();

            long before = GC.GetAllocatedBytesForCurrentThread();
            next.ReplacePrevious(_transform, MotionProperty.Position);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0));
        }

#if UNITYKITS_LITMOTIONEXTENSIONS_R3
        [Test]
        public void R3AdapterObservesMotionRegistryEvents()
        {
            var counts = new List<int>();
            var replacedCount = 0;

            using IDisposable subCount = MotionRegistry.Default.ObserveEntryCount().Subscribe(counts.Add);
            using IDisposable subReplace = MotionRegistry
                .Default.ObserveMotionReplaced()
                .Subscribe(_ => replacedCount++);

            LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);
            LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);

            Assert.That(counts[0], Is.EqualTo(0));
            Assert.That(counts[counts.Count - 1], Is.EqualTo(1));
            Assert.That(replacedCount, Is.EqualTo(1));
        }
#endif

#if UNITYKITS_LITMOTIONEXTENSIONS_VCONTAINER
        [Test]
        public void VContainerAdapterRegistersConfiguredRegistryAndDisposesWithContainer()
        {
            bool configured = false;
            var builder = new ContainerBuilder();
            builder
                .RegisterMotionRegistry(Lifetime.Singleton)
                .WithInitialSweepThreshold(16)
                .WithMaxReentrancyDepth(8)
                .Configure(_ => configured = true);

            IObjectResolver resolver = builder.Build();
            MotionRegistry registry = resolver.Resolve<MotionRegistry>();
            IMotionSlotRegistryDiagnostics diagnostics = resolver.Resolve<IMotionSlotRegistryDiagnostics>();

            Assert.That(configured, Is.True);
            Assert.That(registry, Is.SameAs(diagnostics));
            Assert.That(registry.InitialSweepThreshold, Is.EqualTo(16));
            Assert.That(registry.MaxReentrancyDepth, Is.EqualTo(8));

            MotionHandle handle = LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(registry, _transform, MotionProperty.Position);

            Assert.That(handle.IsActive(), Is.True);

            resolver.Dispose();
            Assert.That(handle.IsActive(), Is.False);
        }
#endif

#if UNITYKITS_LITMOTIONEXTENSIONS_DEBUG
        [Test]
        public void DebugAdapterExposesSnapshotAndControls()
        {
            var hub = new DebugHub();
            using IDisposable binding = MotionRegistry.Default.BindDebug(hub);

            MotionHandle handle = LMotion
                .Create(0f, 1f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .RunWithoutBinding()
                .ReplacePrevious(_transform, MotionProperty.Position);

            DebugSectionSnapshot? section = hub.CaptureSection("litmotion");
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Data.HasValue, Is.True);
            JsonElement snapshot = section.Data!.Value;
            Assert.That(snapshot.GetProperty("entryCount").GetInt32(), Is.EqualTo(1));
            Assert.That(snapshot.GetProperty("activeEntryCount").GetInt32(), Is.EqualTo(1));
            Assert.That(snapshot.GetProperty("totalRegisteredCount").GetInt64(), Is.EqualTo(1));

            hub.Invoke("litmotion.cancelAll");
            Assert.That(handle.IsActive(), Is.False);
            Assert.That(MotionRegistry.Default.EntryCount, Is.EqualTo(0));
        }
#endif
    }
}
