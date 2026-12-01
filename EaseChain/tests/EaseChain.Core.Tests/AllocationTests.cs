using System;
using NUnit.Framework;

namespace EaseChain.Tests
{
    [TestFixture]
    public class AllocationTests
    {
        private sealed class Sink
        {
            public float Last;
            public int Count;
        }

        [SetUp]
        public void SetUp()
        {
            TweenEngine.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            TweenEngine.Clear();
        }

        [Test]
        public void UpdatePathAllocatesNothing()
        {
            var sinks = new Sink[64];
            for (int i = 0; i < sinks.Length; i++)
            {
                sinks[i] = new Sink();
                Tween
                    .Create(0f, 10f, 1f)
                    .SetLoops(-1)
                    .Start(sinks[i], (v, s) =>
                    {
                        s.Last = v;
                        s.Count++;
                    });
            }

            // Warm up JIT and engine internals on the same shape of work.
            for (int i = 0; i < 10; i++)
            {
                TweenEngine.Update(0.016f);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                TweenEngine.Update(0.016f);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0), $"update path allocated {allocated} bytes");
            Assert.That(sinks[0].Count, Is.GreaterThan(1000));
        }

        private sealed class DoubleSink
        {
            public double Last;
            public int Count;
        }

        private sealed class VecSink
        {
            public Vec Last;
            public int Count;
        }

        [Test]
        public void UpdatePathAllocatesNothingForDoubleCustomAndYoyoPaths()
        {
            Func<float, float> customEase = t => t * t;
            var doubleSink = new DoubleSink();
            Tween
                .Create(0.0, 1.0, 1.0f)
                .SetLoops(-1, LoopType.Yoyo)
                .Start(doubleSink, (v, s) =>
                {
                    s.Last = v;
                    s.Count++;
                });
            var vecSink = new VecSink();
            Tween
                .Create<Vec, VecInterpolator>(new Vec(0f, 0f), new Vec(10f, 20f), 1f)
                .SetLoops(-1)
                .SetEase(customEase)
                .Start(vecSink, (v, s) =>
                {
                    s.Last = v;
                    s.Count++;
                });
            var floatSink = new Sink();
            Tween
                .Create(0f, 10f, 1f)
                .SetLoops(-1, LoopType.Yoyo)
                .SetEase(customEase)
                .Start(floatSink, (v, s) =>
                {
                    s.Last = v;
                    s.Count++;
                });

            for (int i = 0; i < 10; i++)
            {
                TweenEngine.Update(0.016f);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                TweenEngine.Update(0.016f);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0), $"update path allocated {allocated} bytes");
            Assert.That(doubleSink.Count, Is.GreaterThan(1000));
            Assert.That(vecSink.Count, Is.GreaterThan(1000));
        }
    }
}
