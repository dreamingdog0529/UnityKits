using System;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel.Tests
{
    public sealed class KernelLoggerTests
    {
        [Test]
        public void KernelOptions_DefaultLoggerIsTheNullLogger()
        {
            var options = CreateOptions();

            Assert.That(options.Logger, Is.SameAs(NullLogger.Instance));
        }

        [Test]
        public void KernelOptions_KeepsTheSuppliedLogger()
        {
            var logger = NullLogger.Instance;
            var options = CreateOptions(logger);

            Assert.That(options.Logger, Is.SameAs(logger));
        }

        private static KernelOptions CreateOptions(ILogger? logger = null)
        {
            var domain = new SecurityDomainId("record-domain");
            var bindings = ValueArray<PrincipalDomainBinding>.From(new[] { new PrincipalDomainBinding(Principal.WellKnownKinds.TestHarness, domain) });
            return new KernelOptions(new SystemClock(), new byte[] { 1 }, bindings, domain, logger: logger);
        }

        private sealed class SystemClock : IMonotonicClock
        {
            public long Now => 0;
        }
    }
}
