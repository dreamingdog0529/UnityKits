using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Foundation.Progress;
using NUnit.Framework;

namespace Foundation.Tests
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
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                composite.CreateSubProgress(float.NaN)
            );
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

    [TestFixture]
    public class TypedCompositeProgressTests
    {
        private readonly struct DownloadProgress
        {
            public DownloadProgress(long downloaded, long total)
            {
                Downloaded = downloaded;
                Total = total;
            }

            public long Downloaded { get; }

            public long Total { get; }
        }

        private sealed class Collector : IProgress<float>
        {
            public float Last { get; private set; }

            public void Report(float value)
            {
                Last = value;
            }
        }

        private static CompositeProgress<DownloadProgress> CreateComposite(Collector collector)
        {
            var definition = new ProgressDefinition<DownloadProgress>(progress =>
                progress.Total == 0 ? 1f : (float)progress.Downloaded / progress.Total
            );
            return new CompositeProgress<DownloadProgress>(collector, definition);
        }

        [Test]
        public void NullDefinitionThrows()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new CompositeProgress<DownloadProgress>(new Collector(), null!)
            );
        }

        [Test]
        public void NullProjectorThrows()
        {
            Assert.Throws<ArgumentNullException>(() =>
                new ProgressDefinition<DownloadProgress>(null!)
            );
        }

        [Test]
        public void TypedReportsAreProjectedAndCombined()
        {
            var collector = new Collector();
            CompositeProgress<DownloadProgress> composite = CreateComposite(collector);
            IProgress<DownloadProgress> first = composite.CreateSubProgress();
            IProgress<DownloadProgress> second = composite.CreateSubProgress(3f);

            first.Report(new DownloadProgress(50, 100));
            Assert.That(collector.Last, Is.EqualTo(0.125f).Within(1e-6f));

            second.Report(new DownloadProgress(100, 100));
            Assert.That(collector.Last, Is.EqualTo(0.875f).Within(1e-6f));
        }

        [Test]
        public void ProjectionIsClampedToRange()
        {
            var collector = new Collector();
            var definition = new ProgressDefinition<int>(value => value);
            var composite = new CompositeProgress<int>(collector, definition);
            IProgress<int> sub = composite.CreateSubProgress();

            sub.Report(2);
            Assert.That(collector.Last, Is.EqualTo(1f).Within(1e-6f));

            sub.Report(-3);
            Assert.That(collector.Last, Is.EqualTo(0f).Within(1e-6f));
        }

        [Test]
        public void ProjectionNaNIsTreatedAsZero()
        {
            var collector = new Collector();
            var definition = new ProgressDefinition<int>(_ => float.NaN);
            var composite = new CompositeProgress<int>(collector, definition);
            IProgress<int> sub = composite.CreateSubProgress();

            sub.Report(1);
            Assert.That(collector.Last, Is.EqualTo(0f).Within(1e-6f));
        }
    }
}
