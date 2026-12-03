using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Foundation.Progress;

namespace UnityKits.Foundation.Tests
{
    [TestFixture]
    public class CompositeProgressTests
    {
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
        public void NullCombinedProgressThrows()
        {
            Assert.Throws<ArgumentNullException>(() => new CompositeProgress(null!));
        }

        [Test]
        public void SingleSubProgressPassesThrough()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            IProgress<float> sub = composite.CreateSubProgress();

            sub.Report(0.5f);
            Assert.That(collector.Last, Is.EqualTo(0.5f).Within(1e-6f));

            sub.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void WeightedAverageOfTwoSubProgresses()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            IProgress<float> light = composite.CreateSubProgress(1f);
            IProgress<float> heavy = composite.CreateSubProgress(3f);

            light.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(0.25f).Within(1e-6f));

            heavy.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void UnreportedSubProgressCountsAsZero()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            IProgress<float> reported = composite.CreateSubProgress();
            composite.CreateSubProgress();

            reported.Report(0.8f);
            Assert.That(collector.Last, Is.EqualTo(0.4f).Within(1e-6f));
        }

        [Test]
        public void NonPositiveWeightThrows()
        {
            var composite = new CompositeProgress(new Collector());

            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateSubProgress(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateSubProgress(-1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateSubProgress(float.NaN));
        }

        [Test]
        public void ReportOutsideRangeThrows()
        {
            var composite = new CompositeProgress(new Collector());
            IProgress<float> sub = composite.CreateSubProgress();

            Assert.Throws<ArgumentOutOfRangeException>(() => sub.Report(-0.1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => sub.Report(1.1f));
        }

        [Test]
        public void NaNReportThrows()
        {
            var composite = new CompositeProgress(new Collector());
            IProgress<float> sub = composite.CreateSubProgress();

            Assert.Throws<ArgumentOutOfRangeException>(() => sub.Report(float.NaN));
        }

        [Test]
        public void InfiniteWeightThrows()
        {
            var composite = new CompositeProgress(new Collector());

            Assert.Throws<ArgumentOutOfRangeException>(() => composite.CreateSubProgress(float.PositiveInfinity));
        }

        [Test]
        public void LargeFiniteWeightsDoNotProduceNaN()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            IProgress<float> first = composite.CreateSubProgress(float.MaxValue);
            IProgress<float> second = composite.CreateSubProgress(float.MaxValue);

            first.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(0.5f).Within(1e-6f));

            second.Report(1f);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(1e-6f));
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
                int inside = Interlocked.Increment(ref _inside);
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
            IProgress<float> first = composite.CreateSubProgress();
            IProgress<float> second = composite.CreateSubProgress();

            var threadA = new Thread(() => first.Report(1f));
            threadA.Start();
            Assert.That(collector.FirstReportEntered.Wait(TimeSpan.FromSeconds(10)), Is.True, "first report did not reach the collector");

            var threadB = new Thread(() => second.Report(1f));
            threadB.Start();
            Thread.Sleep(200);
            collector.ReleaseFirstReport.Set();

            Assert.That(threadA.Join(TimeSpan.FromSeconds(10)), Is.True);
            Assert.That(threadB.Join(TimeSpan.FromSeconds(10)), Is.True);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(collector.MaxConcurrentCalls, Is.EqualTo(1));
        }

        [Test]
        public void ConcurrentReportsDoNotCorruptTheCombinedValue()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector);
            var subs = new IProgress<float>[4];
            for (int i = 0; i < subs.Length; i++)
            {
                subs[i] = composite.CreateSubProgress();
            }

            Parallel.For(0, subs.Length, i =>
            {
                for (int step = 1; step <= 10; step++)
                {
                    subs[i].Report(step / 10f);
                }
            });

            Assert.That(collector.Last, Is.EqualTo(1f).Within(1e-6f));
        }
    }
}
