using NUnit.Framework;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class UnityAdvanceHostTests
    {
        [Test]
        public void LateUpdateBeforeFirstUpdateIsTolerated()
        {
            var host = new UnityAdvanceHost(new UnityMonotonicClock());
            host.Attach(new CountingAdvanceable());

            Assert.DoesNotThrow(() => host.DriveLateUpdatePhase());
            Assert.That(host.FrameOpen, Is.False);
        }

        [Test]
        public void LateUpdateAfterCompletedFrameIsTolerated()
        {
            var host = new UnityAdvanceHost(new UnityMonotonicClock());
            var advanceable = new CountingAdvanceable();
            host.Attach(advanceable);

            host.DriveFrame();
            Assert.DoesNotThrow(() => host.DriveLateUpdatePhase());
            Assert.That(advanceable.Calls, Is.EqualTo(2));
        }

        [Test]
        public void FrameDrivesUpdateThenLateUpdate()
        {
            var host = new UnityAdvanceHost(new UnityMonotonicClock());
            var advanceable = new CountingAdvanceable();
            host.Attach(advanceable);

            host.DriveFrame();

            Assert.That(advanceable.Calls, Is.EqualTo(2));
            Assert.That(host.FrameOpen, Is.False);
        }

        private sealed class CountingAdvanceable : IAdvanceable
        {
            public int Calls { get; private set; }

            public AdvanceReport Advance(AdvanceBudget budget)
            {
                Calls++;
                return new AdvanceReport(0, false, 0, 0, 0, false, null);
            }
        }
    }
}
