using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests
{
    [TestFixture]
    public sealed class SignalHostTests
    {
        private static readonly string[] _modes = { "easy", "hard" };

        private sealed class ManualTimeProvider : TimeProvider
        {
            private DateTimeOffset _utcNow;

            internal ManualTimeProvider(DateTimeOffset initialUtc) => _utcNow = initialUtc;

            public override DateTimeOffset GetUtcNow() => _utcNow;

            internal void Advance(TimeSpan delta) => _utcNow += delta;
        }

        private sealed class ThrowingNode : SignalNodeBase
        {
            internal ThrowingNode(string id)
                : base(id) { }

            public override SignalNodeSnapshot CaptureSnapshot() => new SignalNodeSnapshot(Id, SignalNodeKind.Custom, true, new[] { SignalActions.Invoke });

            protected override SignalResult OnInvoke() => throw new InvalidOperationException("boom");
        }

        [Test]
        public async Task QueueAndProcessPending_ExecutesControlsAndUpdatesSnapshot()
        {
            using var host = new SignalHost();
            var clicks = 0;
            var toggle = false;
            var volume = 2.5;
            var mode = "easy";
            var closed = false;

            using var r1 = host.RegisterButton("ui.start", () => clicks++, "Start", () => !closed, () => closed = true);
            using var r2 = host.RegisterToggle("ui.mute", () => toggle, v => toggle = v, "Mute");
            using var r3 = host.RegisterSlider("ui.volume", new SignalRange(0, 10, 0.5), () => volume, v => volume = v, "Volume");
            using var r4 = host.RegisterSelect("ui.mode", new SignalOptions(_modes), () => mode, v => mode = v, "Mode");

            var invokeTask = host.InvokeAsync("ui.start");
            var toggleTask = host.SetValueAsync("ui.mute", SignalValue.From(true));
            var sliderTask = host.SetValueAsync("ui.volume", SignalValue.From(4.2));
            var selectTask = host.SetValueAsync("ui.mode", SignalValue.From("hard"));

            Assert.That(invokeTask.IsCompleted, Is.False);
            Assert.That(host.ProcessPending(), Is.EqualTo(4));

            var invokeResult = await invokeTask;
            Assert.That(invokeResult.IsSuccess, Is.True);
            Assert.That(clicks, Is.EqualTo(1));

            Assert.That((await toggleTask).IsSuccess, Is.True);
            Assert.That(toggle, Is.True);

            Assert.That((await sliderTask).IsSuccess, Is.True);
            Assert.That(volume, Is.EqualTo(4.0).Within(1e-9));

            Assert.That((await selectTask).IsSuccess, Is.True);
            Assert.That(mode, Is.EqualTo("hard"));

            var closeTask = host.CloseAsync("ui.start");
            host.ProcessPending();
            Assert.That((await closeTask).IsSuccess, Is.True);
            Assert.That(closed, Is.True);

            var secondInvoke = host.InvokeAsync("ui.start");
            host.ProcessPending();
            var secondResult = await secondInvoke;
            Assert.That(secondResult.Status, Is.EqualTo(SignalStatus.Rejected));
            Assert.That(secondResult.ErrorCode, Is.EqualTo("NotInteractable"));
        }

        [Test]
        public async Task ImmediateExecution_RunsCommandsWithoutManualProcessPending()
        {
            using var host = new SignalHost(new SignalHostOptions { ImmediateExecution = true });
            var clicks = 0;
            using var reg = host.RegisterButton("btn.ok", () => clicks++);

            var result = await host.InvokeAsync("btn.ok");
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(clicks, Is.EqualTo(1));
        }

        [Test]
        public async Task RegistrationDisposal_DuplicateId_AndCommandErrorsAreHandledCleanly()
        {
            using var host = new SignalHost(new SignalHostOptions { ImmediateExecution = true });
            var reg = host.RegisterButton("btn.a", () => { });

            Assert.That((Action)(() => host.RegisterButton("btn.a", () => { })), Throws.TypeOf<InvalidOperationException>());
            Assert.That(host.TryGetNode("btn.a", out var node), Is.True);
            Assert.That(node!.Id, Is.EqualTo("btn.a"));

            reg.Dispose();
            reg.Dispose();
            Assert.That(host.TryGetNode("btn.a", out _), Is.False);

            var missing = await host.InvokeAsync("btn.a");
            Assert.That(missing.Status, Is.EqualTo(SignalStatus.Rejected));
            Assert.That(missing.ErrorCode, Is.EqualTo("NodeNotFound"));

            using var throwing = host.RegisterNode(new ThrowingNode("btn.boom"));
            var failed = await host.InvokeAsync("btn.boom");
            Assert.That(failed.Status, Is.EqualTo(SignalStatus.Failed));
            Assert.That(failed.ErrorCode, Is.EqualTo("UnhandledException"));
        }

        [Test]
        public async Task Cancellation_QueueLimit_AndDisposeCancelPendingCommands()
        {
            using var host = new SignalHost(new SignalHostOptions { MaxQueueSize = 2 });
            using var reg = host.RegisterButton("btn.ok", () => { });

            var h1 = host.Enqueue(SignalCommand.Invoke("btn.ok"));
            var h2 = host.Enqueue(SignalCommand.Invoke("btn.ok"));
            var h3 = host.Enqueue(SignalCommand.Invoke("btn.ok"));

            var r3 = await h3.Completion;
            Assert.That(r3.Status, Is.EqualTo(SignalStatus.Rejected));
            Assert.That(r3.ErrorCode, Is.EqualTo("QueueFull"));

            Assert.That(host.CancelCommand(h1.CommandId), Is.True);
            Assert.That(host.TryGetCommand(h1.CommandId, out var pendingStatus), Is.True);
            Assert.That(pendingStatus!.Status, Is.EqualTo(SignalStatus.Pending));

            host.ProcessPending(1);
            var r1 = await h1.Completion;
            Assert.That(r1.Status, Is.EqualTo(SignalStatus.Cancelled));

            host.Dispose();
            var r2 = await h2.Completion;
            Assert.That(r2.Status, Is.EqualTo(SignalStatus.Cancelled));
            Assert.That(r2.ErrorCode, Is.EqualTo("HostDisposed"));
        }

        [Test]
        public async Task WaitForAsync_ResolvesOnConditionAndTimesOutUsingTimeProvider()
        {
            var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
            using var host = new SignalHost(new SignalHostOptions { TimeProvider = clock });
            var ready = false;
            using var state = host.RegisterStateProvider("game", () => new Dictionary<string, SignalValue> { ["ready"] = SignalValue.From(ready) });

            var waitSuccess = host.WaitForAsync(s => s.States["game"]["ready"].GetBoolean(), TimeSpan.FromSeconds(5));
            Assert.That(waitSuccess.IsCompleted, Is.False);

            ready = true;
            host.ProcessPending();
            Assert.That(await waitSuccess, Is.True);

            var waitTimeout = host.WaitForAsync(s => !s.States["game"]["ready"].GetBoolean(), TimeSpan.FromSeconds(2));
            clock.Advance(TimeSpan.FromSeconds(3));
            host.ProcessPending();
            Assert.That(await waitTimeout, Is.False);
        }

        [Test]
        public void CaptureSnapshot_IsDeterministicRegardlessOfRegistrationOrder()
        {
            var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
            using var hostA = new SignalHost(new SignalHostOptions { TimeProvider = clock });
            using var hostB = new SignalHost(new SignalHostOptions { TimeProvider = clock });

            hostA.RegisterButton("b.second", () => { }, "Second");
            hostA.RegisterButton("a.first", () => { }, "First");
            hostA.RegisterStateProvider("z", () => new Dictionary<string, SignalValue> { ["k2"] = SignalValue.From(2), ["k1"] = SignalValue.From(1) });

            hostB.RegisterButton("a.first", () => { }, "First");
            hostB.RegisterButton("b.second", () => { }, "Second");
            hostB.RegisterStateProvider("z", () => new Dictionary<string, SignalValue> { ["k1"] = SignalValue.From(1), ["k2"] = SignalValue.From(2) });

            var snapA = hostA.CaptureSnapshot();
            var snapB = hostB.CaptureSnapshot();

            Assert.That(snapA.CanonicalJson, Is.EqualTo(snapB.CanonicalJson));
            Assert.That(snapA.Digest, Is.EqualTo(snapB.Digest));
            Assert.That(snapA.Digest, Does.StartWith("sha256:"));
        }
    }
}
