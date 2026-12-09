using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Foundation.Progress;

namespace UnityKits.Foundation.Tests
{
    [TestFixture]
    public sealed class CompositeProgressTests
    {
        private const float Tolerance = 1e-6f;

        private sealed class Collector : IProgress<float>
        {
            private readonly List<float> _values = new List<float>();

            public IReadOnlyList<float> Values => _values;

            public float Last => _values[_values.Count - 1];

            public void Report(float value)
            {
                lock (_values)
                {
                    _values.Add(value);
                }
            }
        }

        [Test]
        public void WorksWithoutTargetAndRaisesProgressChanged()
        {
            var received = new List<float>();
            var composite = new CompositeProgress();
            composite.ProgressChanged += v => received.Add(v);
            var child = composite.CreateChild();

            child.Report(0.25f);
            child.Report(1f);

            Assert.That(received.Count, Is.EqualTo(2));
            Assert.That(received[0], Is.EqualTo(0.25f).Within(Tolerance));
            Assert.That(received[1], Is.EqualTo(1f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void InitialCurrentValueAndChildCountAreZero()
        {
            var composite = new CompositeProgress();

            Assert.That(composite.CurrentValue, Is.EqualTo(0f));
            Assert.That(composite.ChildCount, Is.EqualTo(0));
        }

        [Test]
        public void CreateChildRegistersWeightedChildren()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            var light = composite.CreateChild(1f);
            var heavy = composite.CreateChild(3f);

            Assert.That(composite.ChildCount, Is.EqualTo(2));

            light.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(0.25f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(0.25f).Within(Tolerance));

            heavy.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void UnreportedChildCountsAsZero()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            var reported = composite.CreateChild();
            composite.CreateChild();

            reported.Report(0.8f);
            Assert.That(collector.Last, Is.EqualTo(0.4f).Within(Tolerance));
        }

        [Test]
        public void NonPositiveOrNonFiniteWeightThrows()
        {
            var composite = new CompositeProgress();

            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChild(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChild(-1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChild(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChild(float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChild(float.NegativeInfinity));
        }

        [Test]
        public void ReportOutsideRangeClampsToUnitInterval()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            var child = composite.CreateChild();

            child.Report(-0.5f);
            Assert.That(collector.Last, Is.EqualTo(0f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(0f).Within(Tolerance));

            child.Report(1.5f);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void NaNReportThrows()
        {
            var composite = new CompositeProgress();
            var child = composite.CreateChild();

            Assert.Throws<ArgumentOutOfRangeException>(() => child.Report(float.NaN));
        }

        [Test]
        public void CreateChildCompositeAggregatesHierarchically()
        {
            var collector = new Collector();
            var root = new CompositeProgress(collector);
            var firstHalf = root.CreateChildComposite(1f);
            var secondHalf = root.CreateChild(1f);

            var subA = firstHalf.CreateChild(1f);
            var subB = firstHalf.CreateChild(1f);

            subA.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(0.25f).Within(Tolerance));

            subB.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(0.5f).Within(Tolerance));

            secondHalf.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void ResetClearsProgressAndNotifiesOnlyWhenNonZero()
        {
            var received = new List<float>();
            var composite = new CompositeProgress();
            composite.ProgressChanged += v => received.Add(v);
            var child = composite.CreateChild();

            composite.Reset();
            Assert.That(received.Count, Is.EqualTo(0));

            child.Report(0.8f);
            composite.Reset();

            Assert.That(composite.CurrentValue, Is.EqualTo(0f));
            Assert.That(received.Count, Is.EqualTo(2));
            Assert.That(received[1], Is.EqualTo(0f));
        }

        [Test]
        public void LargeFiniteWeightsDoNotProduceNaN()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            var first = composite.CreateChild(float.MaxValue);
            var second = composite.CreateChild(float.MaxValue);

            first.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(0.5f).Within(Tolerance));

            second.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(Tolerance));
        }

        private sealed class BlockingCollector : IProgress<float>, IDisposable
        {
            private readonly List<float> _values = new List<float>();
            private int _calls;
            private int _inside;
            private int _maxConcurrentCalls;

            public ManualResetEventSlim FirstReportEntered { get; } = new ManualResetEventSlim(false);

            public ManualResetEventSlim ReleaseFirstReport { get; } = new ManualResetEventSlim(false);

            public int MaxConcurrentCalls => Volatile.Read(ref _maxConcurrentCalls);

            public float Last
            {
                get
                {
                    lock (_values)
                    {
                        return _values[_values.Count - 1];
                    }
                }
            }

            public void Report(float value)
            {
                var inside = Interlocked.Increment(ref _inside);
                int observed;
                while ((observed = Volatile.Read(ref _maxConcurrentCalls)) < inside)
                {
                    if (Interlocked.CompareExchange(ref _maxConcurrentCalls, inside, observed) == observed)
                    {
                        break;
                    }
                }

                try
                {
                    if (Interlocked.Increment(ref _calls) == 1)
                    {
                        FirstReportEntered.Set();
                        ReleaseFirstReport.Wait(TimeSpan.FromSeconds(10));
                    }

                    lock (_values)
                    {
                        _values.Add(value);
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref _inside);
                }
            }

            public void Dispose()
            {
                FirstReportEntered.Dispose();
                ReleaseFirstReport.Dispose();
            }
        }

        [Test]
        public void ConcurrentReportsSerializeTargetDeliveryWithoutRewind()
        {
            using var collector = new BlockingCollector();
            var composite = new CompositeProgress(collector);
            var child = composite.CreateChild();

            var first = Task.Run(() => child.Report(0.2f));
            Assert.That(collector.FirstReportEntered.Wait(TimeSpan.FromSeconds(5)), Is.True);

            var second = Task.Run(() => child.Report(0.9f));
            Assert.That(SpinWait.SpinUntil(() => composite.CurrentValue >= 0.89f, TimeSpan.FromSeconds(5)), Is.True);

            collector.ReleaseFirstReport.Set();
            Task.WaitAll(first, second);

            Assert.That(collector.MaxConcurrentCalls, Is.EqualTo(1));
            Assert.That(collector.Last, Is.EqualTo(0.9f).Within(Tolerance));
        }

        [Test]
        public void TargetCallbackCanInspectAndCreateChildWithoutDeadlock()
        {
            CompositeProgress? composite = null;
            var observedCurrent = -1f;
            var created = false;
            var callbackTarget = new CallbackProgress(value =>
            {
                if (!created)
                {
                    created = true;
                    observedCurrent = composite!.CurrentValue;
                    _ = composite.CreateChild();
                }
            });

            composite = new CompositeProgress(callbackTarget);
            var child = composite.CreateChild();

            child.Report(0.5f);

            Assert.That(observedCurrent, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(composite.ChildCount, Is.EqualTo(2));
            Assert.That(composite.CurrentValue, Is.EqualTo(0.25f).Within(Tolerance));
        }

        [Test]
        public void ReentrantReportFromTargetDoesNotRewindProgressChanged()
        {
            var eventValues = new List<float>();
            var targetValues = new List<float>();
            IProgress<float>? child = null;
            var reentered = false;

            var target = new CallbackProgress(value =>
            {
                targetValues.Add(value);
                if (!reentered)
                {
                    reentered = true;
                    child!.Report(0.9f);
                }
            });

            var composite = new CompositeProgress(target);
            composite.ProgressChanged += v => eventValues.Add(v);
            child = composite.CreateChild();

            child.Report(0.2f);

            Assert.That(composite.CurrentValue, Is.EqualTo(0.9f).Within(Tolerance));
            Assert.That(targetValues.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(targetValues[targetValues.Count - 1], Is.EqualTo(0.9f).Within(Tolerance));
            Assert.That(eventValues.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(eventValues[eventValues.Count - 1], Is.EqualTo(0.9f).Within(Tolerance));
            for (var i = 1; i < eventValues.Count; i++)
            {
                Assert.That(eventValues[i], Is.GreaterThanOrEqualTo(eventValues[i - 1] - Tolerance));
            }
        }

        [Test]
        public void ReentrantSameValueReportFromProgressChangedTerminatesSafely()
        {
            var composite = new CompositeProgress();
            var child = composite.CreateChild();
            var notifications = 0;

            composite.ProgressChanged += v =>
            {
                notifications++;
                if (notifications > 10)
                {
                    Assert.Fail("Detected unbounded reentrant notifications.");
                }

                child.Report(v);
            };

            Assert.DoesNotThrow(() => child.Report(0.5f));
            Assert.That(composite.CurrentValue, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(notifications, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void TargetExceptionStillNotifiesProgressChangedAndRemainsUsable()
        {
            var eventValues = new List<float>();
            var targetValues = new List<float>();
            var shouldThrow = true;

            var target = new CallbackProgress(value =>
            {
                if (shouldThrow)
                {
                    shouldThrow = false;
                    throw new InvalidOperationException("target failure");
                }

                targetValues.Add(value);
            });

            var composite = new CompositeProgress(target);
            composite.ProgressChanged += v => eventValues.Add(v);
            var child = composite.CreateChild();

            var ex = Assert.Throws<InvalidOperationException>(() => child.Report(0.4f));
            Assert.That(ex!.Message, Is.EqualTo("target failure"));
            Assert.That(eventValues.Count, Is.EqualTo(1));
            Assert.That(eventValues[0], Is.EqualTo(0.4f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(0.4f).Within(Tolerance));

            Assert.DoesNotThrow(() => child.Report(0.8f));
            Assert.That(targetValues.Count, Is.EqualTo(1));
            Assert.That(targetValues[0], Is.EqualTo(0.8f).Within(Tolerance));
            Assert.That(eventValues.Count, Is.EqualTo(2));
            Assert.That(eventValues[1], Is.EqualTo(0.8f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(0.8f).Within(Tolerance));
        }

        [Test]
        public void ParentResetResetsChildCompositeWithoutStaleSiblingRevival()
        {
            var root = new CompositeProgress();
            var childComposite = root.CreateChildComposite(1f);
            var subA = childComposite.CreateChild(1f);
            var subB = childComposite.CreateChild(1f);

            subA.Report(1f);
            subB.Report(1f);
            Assert.That(childComposite.CurrentValue, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(root.CurrentValue, Is.EqualTo(1f).Within(Tolerance));

            root.Reset();
            Assert.That(root.CurrentValue, Is.EqualTo(0f).Within(Tolerance));
            Assert.That(childComposite.CurrentValue, Is.EqualTo(0f).Within(Tolerance));

            subA.Report(0.5f);
            Assert.That(childComposite.CurrentValue, Is.EqualTo(0.25f).Within(Tolerance));
            Assert.That(root.CurrentValue, Is.EqualTo(0.25f).Within(Tolerance));
        }

        [Test]
        public void CreateChildAfterProgressReportedRecalculatesAndNotifies()
        {
            var collector = new Collector();
            var eventValues = new List<float>();
            var composite = new CompositeProgress(collector);
            composite.ProgressChanged += v => eventValues.Add(v);

            var first = composite.CreateChild(1f);
            first.Report(1f);

            Assert.That(composite.CurrentValue, Is.EqualTo(1f).Within(Tolerance));

            _ = composite.CreateChild(1f);

            Assert.That(composite.CurrentValue, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(collector.Last, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(eventValues[eventValues.Count - 1], Is.EqualTo(0.5f).Within(Tolerance));
        }

        [Test]
        public void HighConcurrencyStressTestDoesNotDeadlockAndConvergesToCurrentValue()
        {
            const int threadCount = 8;
            const int reportsPerThread = 100;

            var collector = new Collector();
            var eventValues = new List<float>();
            var eventLock = new object();
            var composite = new CompositeProgress(collector);
            composite.ProgressChanged += v =>
            {
                lock (eventLock)
                {
                    eventValues.Add(v);
                }
            };

            var children = new IProgress<float>[threadCount];
            for (var i = 0; i < threadCount; i++)
            {
                children[i] = composite.CreateChild(i + 1f);
            }

            using var startGate = new Barrier(threadCount);
            var tasks = new Task[threadCount];
            for (var t = 0; t < threadCount; t++)
            {
                var child = children[t];
                var seed = t + 1;
                tasks[t] = Task.Run(() =>
                {
                    startGate.SignalAndWait();
                    for (var i = 1; i <= reportsPerThread; i++)
                    {
                        var value = ((i * seed) % 101) / 100f;
                        child.Report(value);
                    }
                });
            }

            Assert.That(Task.WaitAll(tasks, TimeSpan.FromSeconds(15)), Is.True);

            var current = composite.CurrentValue;
            Assert.That(collector.Last, Is.EqualTo(current).Within(Tolerance));
            lock (eventLock)
            {
                Assert.That(eventValues.Count, Is.GreaterThan(0));
                Assert.That(eventValues[eventValues.Count - 1], Is.EqualTo(current).Within(Tolerance));
            }
        }

        [Test]
        public void CreateChildCompositeInvalidWeightThrows()
        {
            var composite = new CompositeProgress();

            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChildComposite(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChildComposite(-1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChildComposite(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChildComposite(float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateChildComposite(float.NegativeInfinity));
        }

        [Test]
        public void ReportInfinityClampsToUnitInterval()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            var child = composite.CreateChild();

            child.Report(float.PositiveInfinity);
            Assert.That(composite.CurrentValue, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(collector.Last, Is.EqualTo(1f).Within(Tolerance));

            child.Report(float.NegativeInfinity);
            Assert.That(composite.CurrentValue, Is.EqualTo(0f).Within(Tolerance));
            Assert.That(collector.Last, Is.EqualTo(0f).Within(Tolerance));
        }

        private sealed class CallbackProgress : IProgress<float>
        {
            private readonly Action<float> _action;

            public CallbackProgress(Action<float> action)
            {
                _action = action;
            }

            public void Report(float value) => _action(value);
        }
    }
}
