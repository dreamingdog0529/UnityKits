using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using R3;
using UnityKits.Foundation.Disposables;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;

namespace UnityKits.Foundation.R3.Unity.SmokeTests
{
    [TestFixture]
    public sealed class FoundationR3SmokeTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void ObserveProgress_ReplaysInitialUpdatesAndStopsOnDispose()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            var received = new List<float>();

            using (var scope = new DisposableScope())
            {
                progress.ObserveProgress().Subscribe(v => received.Add(v)).AddTo(scope);

                Assert.That(received.Count, Is.EqualTo(1));
                Assert.That(received[0], Is.EqualTo(0f).Within(Tolerance));

                child.Report(0.75f);

                Assert.That(received.Count, Is.EqualTo(2));
                Assert.That(received[1], Is.EqualTo(0.75f).Within(Tolerance));
            }

            child.Report(1f);

            Assert.That(received.Count, Is.EqualTo(2));
        }

        [Test]
        public void ObserveProgress_TakeOne_CompletesSynchronouslyWithInitialReplay()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            var received = new List<float>();
            var completed = false;

            using var subscription = progress
                .ObserveProgress()
                .Take(1)
                .Subscribe(v => received.Add(v), result => completed = result.IsSuccess);

            Assert.That(completed, Is.True);
            Assert.That(received.Count, Is.EqualTo(1));
            Assert.That(received[0], Is.EqualTo(0f).Within(Tolerance));

            child.Report(0.75f);

            Assert.That(received.Count, Is.EqualTo(1));
        }

        [Test]
        public void ObserveGeneration_ReplaysInitialEmitsNextAndStopsOnDispose()
        {
            using var source = new ReusableCancellationTokenSource();
            var initial = source.Token;
            var received = new List<CancellationToken>();

            using (var scope = new DisposableScope())
            {
                source.ObserveGeneration().Subscribe(t => received.Add(t)).AddTo(scope);

                Assert.That(received.Count, Is.EqualTo(1));
                Assert.That(received[0], Is.EqualTo(initial));

                var next = source.CancelAndReset();

                Assert.That(received.Count, Is.EqualTo(2));
                Assert.That(received[1], Is.EqualTo(next));
            }

            _ = source.CancelAndReset();

            Assert.That(received.Count, Is.EqualTo(2));
        }
    }
}
