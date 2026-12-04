using System;
using NUnit.Framework;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;
using UnityKits.Foundation.Time;

namespace UnityKits.Foundation.Unity.SmokeTests
{
    [TimeChannels]
    public partial class SmokeTimeChannels
    {
        public partial class GameplayChannel
        {
            public partial class HudChannel { }
        }
    }

    [TestFixture]
    public sealed class FoundationSmokeTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void SourceGenerator_GeneratesTimeChannelsAndTicksInUnity()
        {
            using var time = new Time<SmokeTimeChannels>();

            time.Channels.Gameplay.SetScale(0.5f);
            time.Tick(1f);

            Assert.That(time.Channels.Gameplay.Hud.Path, Is.EqualTo("Gameplay.Hud"));
            Assert.That(time.Channels.Gameplay.Hud.DeltaTime, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(time.Channels.Gameplay.Hud.ElapsedTime, Is.EqualTo(0.5d).Within(Tolerance));
        }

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
