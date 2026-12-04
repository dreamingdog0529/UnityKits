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
        public void NullTargetThrows()
        {
            Assert.Throws<ArgumentNullException>(() => new CompositeProgress(null!));
        }

        [Test]
        public void InitialCurrentValueIsZero()
        {
            var composite = new CompositeProgress(new Collector());

            Assert.That(composite.CurrentValue, Is.EqualTo(0f));
        }

        [Test]
        public void SingleChildPassesThroughAndUpdatesCurrentValue()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            var child = composite.CreateChild();

            child.Report(0.5f);
            Assert.That(collector.Last, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(0.5f).Within(Tolerance));

            child.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void WeightedAverageOfTwoChildren()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            var light = composite.CreateChild(1f);
            var heavy = composite.CreateChild(3f);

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
            var composite = new CompositeProgress(new Collector());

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
            var composite = new CompositeProgress(new Collector());
            var child = composite.CreateChild();

            Assert.Throws<ArgumentOutOfRangeException>(() => child.Report(float.NaN));
        }

        [Test]
        public void NestedCompositeProgressAggregatesHierarchically()
        {
            var collector = new Collector();
            var root = new CompositeProgress(collector);
            var firstHalf = new CompositeProgress(root.CreateChild(1f));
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

        private sealed class BlockingCollector : IProgress<float>
        {
            private readonly List<float> _values = new List<float>();
            private int _calls;
            private int _inside;

            public ManualResetEventSlim FirstReportEntered { get; } = new ManualResetEventSlim(false);

            public ManualResetEventSlim ReleaseFirstReport { get; } = new ManualResetEventSlim(false);

            public int MaxConcurrentCalls { get; private set; }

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
                if (inside > MaxConcurrentCalls)
                {
                    MaxConcurrentCalls = inside;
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
        }

        [Test]
        public void ConcurrentReportsNeverEmitAStaleValueLast()
        {
            var collector = new BlockingCollector();
            var composite = new CompositeProgress(collector);
            var first = composite.CreateChild();
            var second = composite.CreateChild();

            var threadA = new Thread(() => first.Report(1f));
            threadA.Start();
            Assert.That(collector.FirstReportEntered.Wait(TimeSpan.FromSeconds(10)), Is.True);

            var threadB = new Thread(() => second.Report(1f));
            threadB.Start();
            Thread.Sleep(200);
            collector.ReleaseFirstReport.Set();

            Assert.That(threadA.Join(TimeSpan.FromSeconds(10)), Is.True);
            Assert.That(threadB.Join(TimeSpan.FromSeconds(10)), Is.True);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(collector.MaxConcurrentCalls, Is.EqualTo(1));
        }

        [Test]
        public void ConcurrentReportsDoNotCorruptTheCombinedValue()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            var children = new IProgress<float>[4];
            for (var i = 0; i < children.Length; i++)
            {
                children[i] = composite.CreateChild();
            }

            Parallel.For(0, children.Length, i =>
            {
                for (var step = 1; step <= 10; step++)
                {
                    children[i].Report(step / 10f);
                }
            });

            Assert.That(collector.Last, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void ReportDoesNotAllocate()
        {
            var collector = new NullProgress();
            var composite = new CompositeProgress(collector);
            var children = new IProgress<float>[8];
            for (var i = 0; i < children.Length; i++)
            {
                children[i] = composite.CreateChild(i + 1f);
            }

            for (var i = 0; i < 100; i++)
            {
                children[i % children.Length].Report(0.5f);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                children[i % children.Length].Report(0.75f);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
        }

        private sealed class NullProgress : IProgress<float>
        {
            public void Report(float value) { }
        }
    }
}
