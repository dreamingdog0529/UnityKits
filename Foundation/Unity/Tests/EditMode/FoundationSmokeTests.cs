using System;
using NUnit.Framework;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;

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
            var composite = new CompositeProgress(new ActionProgress(v => last = v));
            var child = composite.CreateChild();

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
        }

        private sealed class ActionProgress : IProgress<float>
        {
            private readonly Action<float> _onReport;

            public ActionProgress(Action<float> onReport)
            {
                _onReport = onReport;
            }

            public void Report(float value) => _onReport(value);
        }
    }
}
