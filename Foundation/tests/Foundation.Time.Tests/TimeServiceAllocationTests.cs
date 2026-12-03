using System;
using NUnit.Framework;

namespace UnityKits.Foundation.Time.Tests
{
    public sealed class TimeServiceAllocationTests
    {
        private sealed class StubChannel : ITimeChannel
        {
            public StubChannel(string name)
            {
                Name = name;
                Path = name;
            }

            public string Name { get; }

            public string Path { get; }

            public ITimeChannel Parent => null;
        }

        [Test]
        public void TickAndStepFrame_DoNotAllocate_AfterChannelsAreCreated()
        {
            using var service = new TimeService();
            for (var i = 0; i < 4; i++)
            {
                service.GetChannel(new StubChannel("Ch" + i));
            }

            for (var i = 0; i < 200; i++)
            {
                service.Tick(0.016f);
                service.StepFrame(0.016f);
            }

            var beforeTick = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                service.Tick(0.016f);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - beforeTick, Is.EqualTo(0));

            var beforeStep = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                service.StepFrame(0.016f);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - beforeStep, Is.EqualTo(0));
        }
    }
}
