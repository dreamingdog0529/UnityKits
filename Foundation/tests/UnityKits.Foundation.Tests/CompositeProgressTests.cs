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
        public void FluentAddChildRegistersWeightedChildren()
        {
            var collector = new Collector();
            var composite = new CompositeProgress(collector).AddChild(out var light, 1f).AddChild(out var heavy, 3f);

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

            var returned = composite.Reset();
            Assert.That(returned, Is.SameAs(composite));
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
        public void ConcurrentReportsSerializeTargetDeliveryWithoutRewind()
        {
            var collector = new BlockingCollector();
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
            var callbackTarget = new CallbackProgress(value =>
            {
                observedCurrent = composite!.CurrentValue;
                _ = composite.CreateChild();
            });

            composite = new CompositeProgress(callbackTarget);
            var child = composite.CreateChild();

            child.Report(0.5f);

            Assert.That(observedCurrent, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(composite.ChildCount, Is.EqualTo(2));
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
