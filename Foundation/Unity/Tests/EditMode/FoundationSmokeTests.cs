using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using UnityKits.Foundation.Disposables;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;

namespace UnityKits.Foundation.Unity.SmokeTests
{
    [TestFixture]
    public sealed class FoundationSmokeTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void DisposableScope_AddAddToAndCombine_DisposeInLifoOrder()
        {
            var order = new List<int>();
            using (var scope = new DisposableScope())
            {
                DisposableScope.Create(() => order.Add(1)).AddTo(scope);
                scope.Add(() => order.Add(2));
                DisposableScope
                    .Combine(DisposableScope.Create(() => order.Add(3)), DisposableScope.Create(() => order.Add(4)))
                    .AddTo(scope);
            }

            Assert.That(order, Is.EqualTo(new[] { 4, 3, 2, 1 }));
        }

        [Test]
        public void CompositeProgress_HierarchicalChildCompositeAndParentReset_PropagatesInUnity()
        {
            var observed = new List<float>();
            var root = new CompositeProgress();
            var directChild = root.CreateChild();
            var nestedComposite = root.CreateChildComposite();
            var nestedLeaf = nestedComposite.CreateChild();
            root.ProgressChanged += v => observed.Add(v);

            directChild.Report(0.5f);
            nestedLeaf.Report(1f);

            Assert.That(nestedComposite.CurrentValue, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(root.CurrentValue, Is.EqualTo(0.75f).Within(Tolerance));

            root.Reset();

            Assert.That(nestedComposite.CurrentValue, Is.EqualTo(0f).Within(Tolerance));
            Assert.That(root.CurrentValue, Is.EqualTo(0f).Within(Tolerance));
            Assert.That(observed[observed.Count - 1], Is.EqualTo(0f).Within(Tolerance));
        }

        [Test]
        public void ReusableCancellationTokenSource_CancelAndReset_CyclesGeneration()
        {
            using var source = new ReusableCancellationTokenSource();
            var first = source.Token;

            var second = source.CancelAndReset();

            Assert.That(first.IsCancellationRequested, Is.True);
            Assert.That(second.IsCancellationRequested, Is.False);
            Assert.That(source.Generation, Is.EqualTo(1));
        }

        [Test]
        public void ReusableCancellationTokenSource_CancelAfterZeroAndCreateLinkedSource_CancelAsExpected()
        {
            using var source = new ReusableCancellationTokenSource();
            using var external = new CancellationTokenSource();
            using var linkedToSource = source.CreateLinkedSource(external.Token);

            source.CancelAfter(0);

            Assert.That(source.IsCancellationRequested, Is.True);
            Assert.That(linkedToSource.IsCancellationRequested, Is.True);
            Assert.That(external.IsCancellationRequested, Is.False);

            source.CancelAndReset();
            using var linkedToExternal = source.CreateLinkedSource(external.Token);
            external.Cancel();

            Assert.That(linkedToExternal.IsCancellationRequested, Is.True);
            Assert.That(source.IsCancellationRequested, Is.False);
        }
    }
}
