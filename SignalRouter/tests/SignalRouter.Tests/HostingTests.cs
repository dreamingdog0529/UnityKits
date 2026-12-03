using NUnit.Framework;
using UnityKits.SignalRouter.Tck;

namespace UnityKits.SignalRouter.Tests;

[TestFixture]
public sealed class HostingTests
{
    [Test]
    public void HostRoundTripConformanceSuitePasses()
    {
        var report = HostRoundTripConformanceTests.Run();
        foreach (var item in report.Cases)
        {
            Assert.That(item.Passed, Is.True, item.Name + ": " + item.Detail);
        }

        Assert.That(report.AllPassed, Is.True);
        Assert.That(report.TotalCount, Is.GreaterThanOrEqualTo(4));
    }
}
