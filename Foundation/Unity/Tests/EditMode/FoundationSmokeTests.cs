using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using UnityKits.Foundation.Disposables;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;
#if UNITYKITS_FOUNDATION_R3
using R3;
#endif

namespace UnityKits.Foundation.Unity.SmokeTests
{
    [TestFixture]
    public sealed class FoundationSmokeTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void CompositeProgress_IsAccessibleAndReportsInUnity()
        {
            var last = 0f;
            var composite = new CompositeProgress();
            var child = composite.CreateChild();
            composite.ProgressChanged += v => last = v;

            child.Report(0.5f);

            Assert.That(last, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(composite.CurrentValue, Is.EqualTo(0.5f).Within(Tolerance));
        }

        [Test]
        public void ReusableCancellationTokenSource_IsAccessibleAndCyclesInUnity()
        {
            using var source = new ReusableCancellationTokenSource();
            var first = source.Token;

            var second = source.CancelAndReset();

            Assert.That(first.IsCancellationRequested, Is.True);
            Assert.That(second.IsCancellationRequested, Is.False);
            Assert.That(source.Generation, Is.EqualTo(1));
        }

        [Test]
        public void DisposableScope_IsAccessibleAndDisposesLifoInUnity()
        {
            var order = new List<int>();
            using (var scope = new DisposableScope())
            {
                DisposableScope.Create(() => order.Add(1)).AddTo(scope);
                scope.Add(() => order.Add(2));
            }

            Assert.That(order, Is.EqualTo(new[] { 2, 1 }));
        }

#if UNITYKITS_FOUNDATION_R3
        [Test]
        public void R3Adapter_ObservesProgressAndGenerationInUnity()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            var lastProgress = -1f;
            using var progressSub = progress.ObserveProgress().Subscribe(v => lastProgress = v);
            child.Report(0.75f);
            Assert.That(lastProgress, Is.EqualTo(0.75f).Within(Tolerance));

            using var cts = new ReusableCancellationTokenSource();
            CancellationToken observedToken = default;
            using var genSub = cts.ObserveGeneration().Subscribe(t => observedToken = t);
            var next = cts.CancelAndReset();
            Assert.That(observedToken, Is.EqualTo(next));
        }
#endif
    }
}
