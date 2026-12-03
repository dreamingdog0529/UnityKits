using System.Text;
using NUnit.Framework;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class TckConformanceTests
    {
        [Test]
        public void ExecutorConformanceSuitePasses()
        {
            AssertReport(SideEffectExecutorConformanceTests.Run(() => SideEffectExecutor.Create(_ => SideEffectResult.Succeeded())));
        }

        [Test]
        public void ReplayConformanceSuitePasses()
        {
            AssertReport(ReplayConformanceTests.Run());
        }

        [Test]
        public void HostRoundTripConformanceSuitePasses()
        {
            AssertReport(HostRoundTripConformanceTests.Run());
        }

        private static void AssertReport(TckReport report)
        {
            var message = new StringBuilder();
            foreach (var item in report.Cases)
            {
                message.Append(item.Name).Append(": ").Append(item.Detail).Append('\n');
            }

            Assert.That(report.AllPassed, Is.True, message.ToString());
        }
    }
}
