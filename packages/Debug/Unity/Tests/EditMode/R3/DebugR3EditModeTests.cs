using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityKits.Debug.Signals;
using UnityKits.Debug.Unity;

namespace UnityKits.Debug.R3.Tests.EditMode
{
    [TestFixture]
    public sealed class DebugR3EditModeTests
    {
        [Test]
        public void ObserveRevision_ReplaysCurrent_NotifiesChanges_StopsOnDispose_AndCompletesOnHostDispose()
        {
            using var unityHost = UnityDebugHost.Create().Build().Start();
            var host = unityHost.Signals;

            var withReplay = new List<long>();
            var withoutReplay = new List<long>();
            var completedCount = 0;

            var sub1 = host.ObserveRevision(replayCurrent: true)
                .Subscribe(withReplay.Add, _ => { }, _ => completedCount++);
            var sub2 = host.ObserveRevision(replayCurrent: false).Subscribe(withoutReplay.Add);

            using var btn = host.RegisterButton("test.btn", () => { }, "Test");
            var cmd = host.InvokeAsync("test.btn");
            unityHost.ProcessFrame();
            Assert.That(cmd.IsCompleted, Is.True);
            Assert.That(cmd.Result.IsSuccess, Is.True);

            sub2.Dispose();
            using var btn2 = host.RegisterButton("test.btn2", () => { }, "Test 2");

            Assert.That(withReplay, Is.EqualTo(new[] { 0L, 1L, 2L, 3L }));
            Assert.That(withoutReplay, Is.EqualTo(new[] { 1L, 2L }));
            Assert.That(completedCount, Is.EqualTo(0));

            unityHost.Dispose();
            Assert.That(completedCount, Is.EqualTo(1));

            sub1.Dispose();
        }

        [Test]
        public void ObserveCommandCompleted_NotifiesOnProcessFrame_StopsOnDispose_AndCompletesOnHostDispose()
        {
            using var unityHost = UnityDebugHost.Create().Build().Start();
            var host = unityHost.Signals;
            using var btn = host.RegisterButton("cmd.btn", () => { }, "Cmd");

            var completedIds = new List<string>();
            var completedCount = 0;
            var sub = host.ObserveCommandCompleted()
                .Subscribe(r => completedIds.Add(r.CommandId), _ => { }, _ => completedCount++);

            var first = host.InvokeAsync("cmd.btn");
            unityHost.ProcessFrame();
            Assert.That(first.IsCompleted, Is.True);
            Assert.That(first.Result.IsSuccess, Is.True);
            Assert.That(completedIds, Is.EqualTo(new[] { first.Result.CommandId }));

            sub.Dispose();
            var second = host.InvokeAsync("cmd.btn");
            unityHost.ProcessFrame();
            Assert.That(second.IsCompleted, Is.True);
            Assert.That(second.Result.IsSuccess, Is.True);
            Assert.That(completedIds.Count, Is.EqualTo(1));

            var completionOnlySub = host.ObserveCommandCompleted().Subscribe(_ => { }, _ => { }, _ => completedCount++);
            unityHost.Dispose();
            Assert.That(completedCount, Is.EqualTo(1));

            completionOnlySub.Dispose();
        }

        [Test]
        public void ObserveIsRecording_ReplaysCurrent_NotifiesTransitions_StopsOnDispose_AndCompletesOnHostDispose()
        {
            using var unityHost = UnityDebugHost.Create().Build().Start();
            var host = unityHost.Signals;

            var withReplay = new List<bool>();
            var withoutReplay = new List<bool>();
            var completedCount = 0;

            var sub1 = host.ObserveIsRecording(replayCurrent: true)
                .Subscribe(withReplay.Add, _ => { }, _ => completedCount++);
            var sub2 = host.ObserveIsRecording(replayCurrent: false).Subscribe(withoutReplay.Add);

            host.StartRecording("rec-1");
            host.StopRecording();

            sub2.Dispose();
            host.StartRecording("rec-2");
            host.StopRecording();

            Assert.That(withReplay, Is.EqualTo(new[] { false, true, false, true, false }));
            Assert.That(withoutReplay, Is.EqualTo(new[] { true, false }));
            Assert.That(completedCount, Is.EqualTo(0));

            unityHost.Dispose();
            Assert.That(completedCount, Is.EqualTo(1));

            sub1.Dispose();
        }
    }
}
