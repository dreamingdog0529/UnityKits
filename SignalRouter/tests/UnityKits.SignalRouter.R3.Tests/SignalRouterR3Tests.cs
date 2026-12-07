using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.SignalRouter.R3.Tests
{
    [TestFixture]
    public sealed class SignalRouterR3Tests
    {
        [Test]
        public void ObserveMethods_ReplayCurrentAndForwardEventsUntilDisposed()
        {
            using var host = SignalHost.Create().WithImmediateExecution().Build();

            var revisionsWithReplay = new List<long>();
            var revisionsWithoutReplay = new List<long>();
            var recordingStates = new List<bool>();
            var registeredIds = new List<string>();
            var unregisteredIds = new List<string>();
            var completedCommands = new List<string>();

            var d1 = host.ObserveRevision(replayCurrent: true).Subscribe(revisionsWithReplay.Add);
            var d2 = host.ObserveRevision(replayCurrent: false).Subscribe(revisionsWithoutReplay.Add);
            var d3 = host.ObserveIsRecording(replayCurrent: true).Subscribe(recordingStates.Add);
            var d4 = host.ObserveNodeRegistered().Subscribe(node => registeredIds.Add(node.Id));
            var d5 = host.ObserveNodeUnregistered().Subscribe(unregisteredIds.Add);
            var d6 = host.ObserveCommandCompleted().Subscribe(res => completedCommands.Add(res.CommandId));

            var reg = host.RegisterButton("menu.start", () => { });
            host.StartRecording("r3-rec");
            var cmdResult = host.InvokeAsync("menu.start").GetAwaiter().GetResult();
            host.StopRecording();
            reg.Dispose();

            d1.Dispose();
            d2.Dispose();
            d3.Dispose();
            d4.Dispose();
            d5.Dispose();
            d6.Dispose();

            // Dispose 後はイベントが流れないことを検証
            using var regAfter = host.RegisterButton("menu.after", () => { });
            host.InvokeAsync("menu.after").GetAwaiter().GetResult();

            Assert.That(revisionsWithReplay, Has.Count.EqualTo(4));
            Assert.That(revisionsWithReplay[0], Is.EqualTo(0L));
            Assert.That(revisionsWithReplay[3], Is.EqualTo(3L));
            Assert.That(revisionsWithoutReplay, Has.Count.EqualTo(3));
            Assert.That(revisionsWithoutReplay[0], Is.EqualTo(1L));
            Assert.That(revisionsWithoutReplay[2], Is.EqualTo(3L));
            Assert.That(recordingStates, Has.Count.EqualTo(3));
            Assert.That(recordingStates[0], Is.False);
            Assert.That(recordingStates[1], Is.True);
            Assert.That(recordingStates[2], Is.False);
            Assert.That(registeredIds, Has.Count.EqualTo(1));
            Assert.That(registeredIds[0], Is.EqualTo("menu.start"));
            Assert.That(unregisteredIds, Has.Count.EqualTo(1));
            Assert.That(unregisteredIds[0], Is.EqualTo("menu.start"));
            Assert.That(completedCommands, Has.Count.EqualTo(1));
            Assert.That(completedCommands[0], Is.EqualTo(cmdResult.CommandId));
        }
    }
}
