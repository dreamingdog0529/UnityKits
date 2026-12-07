using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using R3;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;

namespace UnityKits.Foundation.R3.Tests
{
    [TestFixture]
    public sealed class FoundationR3ExtensionsTests
    {
        private const float Tolerance = 1e-6f;

        [Test]
        public void ObserveProgressReplaysCurrentAndEmitsUpdates()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            child.Report(0.25f);

            var received = new List<float>();
            using var sub = progress.ObserveProgress().Subscribe(v => received.Add(v));

            child.Report(0.75f);
            sub.Dispose();
            child.Report(1f);

            Assert.That(received.Count, Is.EqualTo(2));
            Assert.That(received[0], Is.EqualTo(0.25f).Within(Tolerance));
            Assert.That(received[1], Is.EqualTo(0.75f).Within(Tolerance));
        }

        [Test]
        public void ObserveProgressWithoutReplaySkipsInitialValue()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            child.Report(0.5f);

            var received = new List<float>();
            using var sub = progress.ObserveProgress(replayCurrent: false).Subscribe(v => received.Add(v));

            Assert.That(received.Count, Is.EqualTo(0));

            child.Report(1f);
            Assert.That(received.Count, Is.EqualTo(1));
            Assert.That(received[0], Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void ObserveProgressNullThrows()
        {
            Assert.Throws<ArgumentNullException>(() => ((CompositeProgress)null!).ObserveProgress());
        }

        [Test]
        public void ObserveGenerationReplaysCurrentAndEmitsNewGenerations()
        {
            using var source = new ReusableCancellationTokenSource();
            var initial = source.Token;
            var received = new List<CancellationToken>();

            using var sub = source.ObserveGeneration().Subscribe(t => received.Add(t));

            var second = source.CancelAndReset();
            source.Cancel();
            source.Reset();
            var third = source.Token;

            sub.Dispose();
            _ = source.CancelAndReset();

            Assert.That(received, Is.EqualTo(new[] { initial, second, third }));
        }

        [Test]
        public void ObserveGenerationWithoutReplaySkipsInitialToken()
        {
            using var source = new ReusableCancellationTokenSource();
            var received = new List<CancellationToken>();

            using var sub = source.ObserveGeneration(replayCurrent: false).Subscribe(t => received.Add(t));

            Assert.That(received.Count, Is.EqualTo(0));

            var next = source.CancelAndReset();
            Assert.That(received, Is.EqualTo(new[] { next }));
        }

        [Test]
        public void ObserveGenerationNullThrows()
        {
            Assert.Throws<ArgumentNullException>(() => ((ReusableCancellationTokenSource)null!).ObserveGeneration());
        }
    }
}
