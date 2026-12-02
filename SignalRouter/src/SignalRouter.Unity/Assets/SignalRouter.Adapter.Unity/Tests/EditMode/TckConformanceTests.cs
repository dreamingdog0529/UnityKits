using System.Text;
using NUnit.Framework;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class TckConformanceTests
    {
        [Test]
        public void TckSuitePasses()
        {
            var report = TckSuite.Run(new UnityTckHarnessFactory());

            var message = new StringBuilder();
            message.Append("TCK aggregate: ").Append(report.Aggregate);
            foreach (var check in report.Checks)
            {
                message.Append('\n').Append(check);
            }

            Assert.That(report.Aggregate, Is.EqualTo(TckAggregate.Passed), message.ToString());
        }
    }
}
