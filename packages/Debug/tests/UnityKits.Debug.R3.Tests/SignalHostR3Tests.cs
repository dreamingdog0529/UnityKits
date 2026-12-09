using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.R3.Tests
{
    [TestFixture]
    public sealed class SignalHostR3Tests
    {
        private static readonly long[] _expectedZero = { 0L };
        private static readonly long[] _expectedOne = { 1L };
        private static readonly long[] _expectedRevisionsWithReplay = { 0L, 1L, 2L, 3L };
        private static readonly long[] _expectedRevisionsWithoutReplay = { 1L, 2L, 3L };
        private static readonly bool[] _expectedRecordingTrueFalse = { true, false };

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

            Assert.That(revisionsWithReplay, Is.EqualTo(_expectedRevisionsWithReplay));
            Assert.That(revisionsWithoutReplay, Is.EqualTo(_expectedRevisionsWithoutReplay));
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

        [Test]
        public void ObserveIsRecordingWithoutReplay_Take1ImmediateUnsubscribe_MultipleSubscribers_AndDoubleDispose()
        {
            using var host = SignalHost.Create().WithImmediateExecution().Build();

            // ObserveIsRecording(replayCurrent: false) does not emit initial state
            var recWithoutReplay = new List<bool>();
            var subNoReplay = host.ObserveIsRecording(replayCurrent: false).Subscribe(recWithoutReplay.Add);
            Assert.That(recWithoutReplay, Is.Empty);

            // Multiple subscribers on ObserveRevision(replayCurrent: false)
            var revSub1 = new List<long>();
            var revSub2 = new List<long>();
            var d1 = host.ObserveRevision(replayCurrent: false).Subscribe(revSub1.Add);
            var d2 = host.ObserveRevision(replayCurrent: false).Subscribe(revSub2.Add);

            // Take(1) with replayCurrent: true unsubscribes immediately during OnNext
            var takeOneRevisions = new List<long>();
            var dTake = host.ObserveRevision(replayCurrent: true).Take(1).Subscribe(takeOneRevisions.Add);
            Assert.That(takeOneRevisions, Is.EqualTo(_expectedZero));

            host.StartRecording("rec-1");
            using var reg = host.RegisterButton("btn.a", () => { });
            host.StopRecording();

            Assert.That(recWithoutReplay, Is.EqualTo(_expectedRecordingTrueFalse));
            Assert.That(revSub1, Is.EqualTo(_expectedOne));
            Assert.That(revSub2, Is.EqualTo(_expectedOne));
            // Take(1) must not receive subsequent revisions
            Assert.That(takeOneRevisions, Is.EqualTo(_expectedZero));

            // Double Dispose must not throw
            d1.Dispose();
            d1.Dispose();
            d2.Dispose();
            d2.Dispose();
            dTake.Dispose();
            dTake.Dispose();
            subNoReplay.Dispose();
            subNoReplay.Dispose();
        }

        [Test]
        public void SignalHostDispose_CompletesActiveObservables()
        {
            var host = SignalHost.Create().WithImmediateExecution().Build();
            var revCompleted = false;
            var recCompleted = false;
            var regCompleted = false;
            var unregCompleted = false;
            var cmdCompleted = false;

            using var d1 = host.ObserveRevision(replayCurrent: false).Subscribe(_ => { }, _ => revCompleted = true);
            using var d2 = host.ObserveIsRecording(replayCurrent: false).Subscribe(_ => { }, _ => recCompleted = true);
            using var d3 = host.ObserveNodeRegistered().Subscribe(_ => { }, _ => regCompleted = true);
            using var d4 = host.ObserveNodeUnregistered().Subscribe(_ => { }, _ => unregCompleted = true);
            using var d5 = host.ObserveCommandCompleted().Subscribe(_ => { }, _ => cmdCompleted = true);

            host.Dispose();

            Assert.That(revCompleted, Is.True);
            Assert.That(recCompleted, Is.True);
            Assert.That(regCompleted, Is.True);
            Assert.That(unregCompleted, Is.True);
            Assert.That(cmdCompleted, Is.True);
        }

        [Test]
        public void SubscribeToAlreadyDisposedHost_CompletesImmediatelyWithoutLeaking()
        {
            var host = SignalHost.Create().WithImmediateExecution().Build();
            host.Dispose();

            var revValues = new List<long>();
            var revCompleted = false;
            var revReplayValues = new List<long>();
            var revReplayCompleted = false;
            var cmdValues = new List<SignalCommandResult>();
            var cmdCompleted = false;

            var d1 = host.ObserveRevision(replayCurrent: false).Subscribe(revValues.Add, _ => revCompleted = true);
            var d2 = host.ObserveRevision(replayCurrent: true)
                .Subscribe(revReplayValues.Add, _ => revReplayCompleted = true);
            var d3 = host.ObserveCommandCompleted().Subscribe(cmdValues.Add, _ => cmdCompleted = true);

            Assert.That(revValues, Is.Empty);
            Assert.That(revCompleted, Is.True);
            Assert.That(revReplayValues, Is.Empty);
            Assert.That(revReplayCompleted, Is.True);
            Assert.That(cmdValues, Is.Empty);
            Assert.That(cmdCompleted, Is.True);

            // Disposing returned subscriptions after immediate completion must not throw
            d1.Dispose();
            d2.Dispose();
            d3.Dispose();
        }
    }
}
