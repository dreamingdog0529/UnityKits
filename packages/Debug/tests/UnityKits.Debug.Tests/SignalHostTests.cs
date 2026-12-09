using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Tests
{
    [TestFixture]
    public sealed class SignalHostTests
    {
        private static readonly string[] _modes = { "easy", "hard" };
        private static readonly bool[] _expectedRecordingEvents = { true, false };
        private static readonly string[] _expectedSafeButtonId = { "btn.safe" };
        private static readonly long[] _expectedSafeRevisions = { 1L, 2L, 3L, 4L };

        private sealed class ManualTimeProvider : TimeProvider
        {
            private readonly object _lock = new object();
            private readonly List<ManualTimer> _timers = new List<ManualTimer>();
            private DateTimeOffset _utcNow;

            internal ManualTimeProvider(DateTimeOffset initialUtc) => _utcNow = initialUtc;

            public override DateTimeOffset GetUtcNow()
            {
                lock (_lock)
                {
                    return _utcNow;
                }
            }

            public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            {
                var timer = new ManualTimer(this, callback, state, GetUtcNow() + dueTime);
                lock (_lock)
                {
                    _timers.Add(timer);
                }

                return timer;
            }

            internal void Advance(TimeSpan delta)
            {
                List<ManualTimer>? due = null;
                lock (_lock)
                {
                    _utcNow += delta;
                    for (var i = _timers.Count - 1; i >= 0; i--)
                    {
                        var t = _timers[i];
                        if (!t.Disposed && t.DueAt <= _utcNow)
                        {
                            due ??= new List<ManualTimer>();
                            due.Add(t);
                            _timers.RemoveAt(i);
                        }
                    }
                }

                if (due is not null)
                {
                    foreach (var t in due)
                    {
                        t.Fire();
                    }
                }
            }

            private void RemoveTimer(ManualTimer timer)
            {
                lock (_lock)
                {
                    _timers.Remove(timer);
                }
            }

            private sealed class ManualTimer : ITimer
            {
                private readonly ManualTimeProvider _provider;
                private readonly TimerCallback _callback;
                private readonly object? _state;

                internal ManualTimer(
                    ManualTimeProvider provider,
                    TimerCallback callback,
                    object? state,
                    DateTimeOffset dueAt
                )
                {
                    _provider = provider;
                    _callback = callback;
                    _state = state;
                    DueAt = dueAt;
                }

                internal DateTimeOffset DueAt { get; private set; }
                internal bool Disposed { get; private set; }

                internal void Fire() => _callback(_state);

                public bool Change(TimeSpan dueTime, TimeSpan period)
                {
                    DueAt = _provider.GetUtcNow() + dueTime;
                    return true;
                }

                public void Dispose()
                {
                    Disposed = true;
                    _provider.RemoveTimer(this);
                }

                public ValueTask DisposeAsync()
                {
                    Dispose();
                    return ValueTask.CompletedTask;
                }
            }
        }

        private sealed class ThrowingNode : SignalNodeBase
        {
            internal ThrowingNode(string id)
                : base(id) { }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(Id, SignalNodeKind.Custom, true, new[] { SignalActions.Invoke });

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
            using var r3 = host.RegisterSlider(
                "ui.volume",
                new SignalRange(0, 10, 0.5),
                () => volume,
                v => volume = v,
                "Volume"
            );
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
            using var host = SignalHost.Create().WithImmediateExecution().Build();
            var clicks = 0;
            using var reg = host.RegisterButton("btn.ok", () => clicks++);

            var result = await host.InvokeAsync("btn.ok");
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(clicks, Is.EqualTo(1));
        }

        [Test]
        public async Task RegistrationDisposal_DuplicateId_AndCommandErrorsAreHandledCleanly()
        {
            using var host = SignalHost.Create().WithImmediateExecution().Build();
            var reg = host.RegisterButton("btn.a", () => { });

            Assert.That(
                (Action)(() => host.RegisterButton("btn.a", () => { })),
                Throws.TypeOf<InvalidOperationException>()
            );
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
            using var host = SignalHost.Create().WithMaxQueueSize(2).Build();
            var executed = 0;
            using var reg = host.RegisterButton("btn.ok", () => executed++);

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
            Assert.That(r1.ErrorCode, Is.EqualTo("Cancelled"));
            Assert.That(executed, Is.EqualTo(0));

            host.Dispose();
            var r2 = await h2.Completion;
            Assert.That(r2.Status, Is.EqualTo(SignalStatus.Cancelled));
            Assert.That(r2.ErrorCode, Is.EqualTo("HostDisposed"));
            Assert.That(executed, Is.EqualTo(0));
        }

        [Test]
        public async Task WaitForAsync_ResolvesOnConditionAndTimesOutUsingTimeProvider()
        {
            var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
            using var host = SignalHost.Create().WithTimeProvider(clock).Build();
            var ready = false;
            using var state = host.RegisterStateProvider("game", () =>
                new Dictionary<string, SignalValue> { ["ready"] = SignalValue.From(ready) }
            );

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
            using var hostA = SignalHost.Create().WithTimeProvider(clock).Build();
            using var hostB = SignalHost.Create().WithTimeProvider(clock).Build();

            hostA.RegisterButton("b.second", () => { }, "Second");
            hostA.RegisterButton("a.first", () => { }, "First");
            hostA.RegisterStateProvider("z", () =>
                new Dictionary<string, SignalValue> { ["k2"] = SignalValue.From(2), ["k1"] = SignalValue.From(1) }
            );

            hostB.RegisterButton("a.first", () => { }, "First");
            hostB.RegisterButton("b.second", () => { }, "Second");
            hostB.RegisterStateProvider("z", () =>
                new Dictionary<string, SignalValue> { ["k1"] = SignalValue.From(1), ["k2"] = SignalValue.From(2) }
            );

            var snapA = hostA.CaptureSnapshot();
            var snapB = hostB.CaptureSnapshot();

            Assert.That(snapA.CanonicalJson, Is.EqualTo(snapB.CanonicalJson));
            Assert.That(snapA.Digest, Is.EqualTo(snapB.Digest));
            Assert.That(snapA.Digest, Does.StartWith("sha256:"));
        }

        [Test]
        public void Events_FireOnNodeRegisterUnregisterCommandRevisionAndRecording()
        {
            using var host = SignalHost.Create().WithImmediateExecution().Build();
            var registered = new List<string>();
            var unregistered = new List<string>();
            var completed = new List<string>();
            var revisions = new List<long>();
            var recordingStates = new List<bool>();

            host.NodeRegistered += node => registered.Add(node.Id);
            host.NodeUnregistered += id => unregistered.Add(id);
            host.CommandCompleted += res => completed.Add(res.CommandId);
            host.RevisionChanged += rev => revisions.Add(rev);
            host.IsRecordingChanged += rec => recordingStates.Add(rec);

            var reg = host.RegisterButton("btn.a", () => { });
            host.StartRecording("ev-1");
            var result = host.InvokeAsync("btn.a").GetAwaiter().GetResult();
            host.StopRecording();
            reg.Dispose();

            Assert.That(registered, Has.Count.EqualTo(1));
            Assert.That(registered[0], Is.EqualTo("btn.a"));
            Assert.That(unregistered, Has.Count.EqualTo(1));
            Assert.That(unregistered[0], Is.EqualTo("btn.a"));
            Assert.That(completed, Has.Count.EqualTo(1));
            Assert.That(completed[0], Is.EqualTo(result.CommandId));
            Assert.That(revisions, Has.Count.EqualTo(3));
            Assert.That(revisions[0], Is.EqualTo(1L));
            Assert.That(revisions[1], Is.EqualTo(2L));
            Assert.That(revisions[2], Is.EqualTo(3L));
            Assert.That(recordingStates, Has.Count.EqualTo(2));
            Assert.That(recordingStates[0], Is.True);
            Assert.That(recordingStates[1], Is.False);
        }

        [Test]
        public void FluentSendAndScopeAndInputAndFiltering_WorkEndToEnd()
        {
            using var host = SignalHost.Create().WithImmediateExecution().Build();
            var text = "initial";
            var enabled = true;
            var invoked = 0;

            using (
                var scope = host.BeginScope()
                    .Button("menu.play", () => invoked++, "Play")
                    .Input(
                        "form.name",
                        () => text,
                        v => text = v,
                        "Name",
                        () => enabled,
                        v => v.Length < 2 ? "Too short" : null
                    )
            )
            {
                Assert.That(scope.Count, Is.EqualTo(2));
                Assert.That(host.NodeCount, Is.EqualTo(2));

                var buttons = host.GetNodes(kind: SignalNodeKind.Button);
                Assert.That(buttons.Count, Is.EqualTo(1));
                Assert.That(buttons[0].Id, Is.EqualTo("menu.play"));

                var formNodes = host.GetNodes(idPrefix: "form.");
                Assert.That(formNodes.Count, Is.EqualTo(1));
                Assert.That(formNodes[0].Kind, Is.EqualTo(SignalNodeKind.Input));

                var rejected = host.Send("form.name", SignalActions.SetValue)
                    .WithArg(SignalActions.ValueArgument, "a")
                    .ExecuteAsync()
                    .GetAwaiter()
                    .GetResult();
                Assert.That(rejected.Status, Is.EqualTo(SignalStatus.Rejected));
                Assert.That(rejected.ErrorMessage, Is.EqualTo("Too short"));

                var ok = host.Send("form.name", SignalActions.SetValue)
                    .WithArg(SignalActions.ValueArgument, "Alice")
                    .WithCorrelationId("corr-42")
                    .ExecuteAsync()
                    .GetAwaiter()
                    .GetResult();
                Assert.That(ok.IsSuccess, Is.True);
                Assert.That(ok.Command.CorrelationId, Is.EqualTo("corr-42"));
                Assert.That(text, Is.EqualTo("Alice"));

                enabled = false;
                Assert.That(host.GetNodes(enabledOnly: true).Count, Is.EqualTo(1));

                var waitTask = host.WaitForNodeAsync(
                    "form.name",
                    TimeSpan.FromSeconds(5),
                    expectedValue: SignalValue.From("Alice"),
                    expectedEnabled: false
                );
                Assert.That(waitTask.IsCompleted, Is.True);
                Assert.That(waitTask.GetAwaiter().GetResult(), Is.True);
            }

            Assert.That(host.NodeCount, Is.EqualTo(0));
        }

        [Test]
        public async Task WaitFor_MatchesInt64ToDouble_TimesOutViaTimerWithoutPolling_AndCancelsImmediately()
        {
            var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
            using var host = SignalHost.Create().WithTimeProvider(clock).Build();
            var value = 1.0;
            using var slider = host.RegisterSlider(
                "audio.vol",
                new SignalRange(0, 10, 0.5),
                () => value,
                v => value = v
            );

            // Double(1.0) matches Int64(1)
            var matchTask = host.WaitForNodeAsync(
                "audio.vol",
                TimeSpan.FromSeconds(5),
                expectedValue: SignalValue.From(1L)
            );
            Assert.That(matchTask.IsCompleted, Is.True);
            Assert.That(await matchTask, Is.True);

            // Timer-based timeout without calling ProcessPending()
            var timeoutTask = host.WaitForAsync(s => s.Nodes[0].Value.GetDouble() > 5.0, TimeSpan.FromSeconds(2));
            Assert.That(timeoutTask.IsCompleted, Is.False);
            clock.Advance(TimeSpan.FromSeconds(3));
            Assert.That(await timeoutTask, Is.False);

            // Cancellation releases wait immediately
            using var cts = new CancellationTokenSource();
            var cancelTask = host.WaitForNodeAsync(
                "audio.vol",
                TimeSpan.FromSeconds(30),
                expectedValue: SignalValue.From(9.0),
                cancellationToken: cts.Token
            );
            Assert.That(cancelTask.IsCompleted, Is.False);
            cts.Cancel();
            Assert.ThrowsAsync<TaskCanceledException>(new Func<Task>(async () => await cancelTask));
        }

        [Test]
        public async Task ConcurrentStress_EnqueueCancelWaitAndProcessPending_CompletesWithoutDeadlock()
        {
            using var host = SignalHost.Create().WithMaxQueueSize(256).Build();
            var counter = 0;
            using var reg = host.RegisterButton("stress.btn", () => Interlocked.Increment(ref counter));
            using var state = host.RegisterStateProvider("stress", () =>
                new Dictionary<string, SignalValue> { ["count"] = SignalValue.From(Volatile.Read(ref counter)) }
            );

            var handles = new List<SignalCommandHandle>();
            var handlesLock = new object();
            using var cts = new CancellationTokenSource();

            var producers = new Task[4];
            for (var p = 0; p < producers.Length; p++)
            {
                producers[p] = Task.Run(() =>
                {
                    for (var i = 0; i < 40; i++)
                    {
                        var h = host.Enqueue(SignalCommand.Invoke("stress.btn"));
                        lock (handlesLock)
                        {
                            handles.Add(h);
                        }

                        if (i % 5 == 0)
                        {
                            host.CancelCommand(h.CommandId);
                        }
                    }
                });
            }

            var waiter = host.WaitForAsync(
                s => s.States["stress"]["count"].GetInt64() >= 50,
                TimeSpan.FromSeconds(10),
                cts.Token
            );

            var processor = Task.Run(() =>
            {
                while (!cts.IsCancellationRequested)
                {
                    host.ProcessPending(16);
                    Thread.Yield();
                }
            });

            await Task.WhenAll(producers);
            Assert.That(await waiter, Is.True);

            cts.Cancel();
            await processor;
            host.ProcessPending();

            Assert.That(handles, Has.Count.EqualTo(160));
            var succeededCount = 0;
            foreach (var h in handles)
            {
                var r = await h.Completion;
                Assert.That(
                    r.Status == SignalStatus.Succeeded || r.Status == SignalStatus.Cancelled,
                    Is.True,
                    $"Unexpected status: {r.Status}"
                );
                if (r.Status == SignalStatus.Succeeded)
                {
                    succeededCount++;
                }
            }

            Assert.That(Volatile.Read(ref counter), Is.EqualTo(succeededCount));
        }

        private sealed class PendingReturningNode : ISignalNode
        {
            internal PendingReturningNode(string id) => Id = id;

            public string Id { get; }

            public SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(Id, SignalNodeKind.Custom, true, new[] { SignalActions.Invoke });

            public ValueTask<SignalResult> ExecuteAsync(SignalCommand command, CancellationToken cancellationToken) =>
                new ValueTask<SignalResult>(default(SignalResult));
        }

        private sealed class ThrowingSaveStore : ISignalRecordingStore
        {
            public void Save(SignalRecording recording) => throw new InvalidOperationException("disk full");

            public bool TryLoad(string id, out SignalRecording? recording)
            {
                recording = null;
                return false;
            }

            public IReadOnlyList<string> ListIds() => Array.Empty<string>();

            public bool Delete(string id) => false;
        }

        [Test]
        public async Task ReentrancyAndExceptions_DoNotHangOrLeakEvents()
        {
            // 1. State provider throws during recording ProcessPending -> Completion still finishes
            using (var host = SignalHost.Create().Build())
            {
                var shouldThrow = false;
                host.RegisterButton("btn.ok", () => { });
                host.RegisterStateProvider("flaky", () =>
                    shouldThrow
                        ? throw new InvalidOperationException("snapshot boom")
                        : new Dictionary<string, SignalValue> { ["ok"] = SignalValue.From(true) }
                );
                host.StartRecording("rec-flaky");
                shouldThrow = true;
                var handle = host.Enqueue(SignalCommand.Invoke("btn.ok"));
                host.ProcessPending();
                var result = await handle.Completion;
                Assert.That(result.IsSuccess, Is.True);
            }

            // 2. StopRecording when Save fails still fires IsRecordingChanged(false) and resets IsRecording
            using (var host = SignalHost.Create().WithRecordingStore(new ThrowingSaveStore()).Build())
            {
                var events = new List<bool>();
                host.IsRecordingChanged += v => events.Add(v);
                host.StartRecording("fail-save");
                Assert.That((Action)(() => host.StopRecording()), Throws.TypeOf<InvalidOperationException>());
                Assert.That(host.IsRecording, Is.False);
                Assert.That(events, Is.EqualTo(_expectedRecordingEvents));
            }

            // 3. ExecuteSingle converts Pending return value to Failed("InvalidResult")
            using (var host = SignalHost.Create().WithImmediateExecution().Build())
            {
                host.RegisterNode(new PendingReturningNode("node.pending"));
                var result = await host.InvokeAsync("node.pending");
                Assert.That(result.Status, Is.EqualTo(SignalStatus.Failed));
                Assert.That(result.ErrorCode, Is.EqualTo("InvalidResult"));
            }

            // 4. Disposing registration handles after host.Dispose() does not fire events
            var unregisteredCount = 0;
            var revisionCount = 0;
            IDisposable nodeReg;
            IDisposable stateReg;
            using (var host = SignalHost.Create().Build())
            {
                nodeReg = host.RegisterButton("btn.d", () => { });
                stateReg = host.RegisterStateProvider("st.d", () => new Dictionary<string, SignalValue>());
                host.NodeUnregistered += _ => unregisteredCount++;
                host.RevisionChanged += _ => revisionCount++;
            }

            nodeReg.Dispose();
            stateReg.Dispose();
            Assert.That(unregisteredCount, Is.EqualTo(0));
            Assert.That(revisionCount, Is.EqualTo(0));
        }

        [Test]
        public void DefaultSignalCommandRequest_ThrowsInvalidOperationException()
        {
            SignalCommandRequest req = default;
            Assert.That((Action)(() => _ = req.Command), Throws.TypeOf<InvalidOperationException>());
            Assert.That((Action)(() => req.Enqueue()), Throws.TypeOf<InvalidOperationException>());
            Assert.That((Action)(() => req.ExecuteAsync()), Throws.TypeOf<InvalidOperationException>());
        }

        [Test]
        public async Task WithMaxRetainedResults_EvictsOldestResultsInFifoOrder()
        {
            using var host = SignalHost.Create().WithImmediateExecution().WithMaxRetainedResults(2).Build();
            using var reg = host.RegisterButton("btn.ok", () => { });

            var r1 = await host.InvokeAsync("btn.ok");
            var r2 = await host.InvokeAsync("btn.ok");
            var r3 = await host.InvokeAsync("btn.ok");

            Assert.That(host.TryGetCommand(r1.CommandId, out _), Is.False);
            Assert.That(host.TryGetCommand(r2.CommandId, out var got2), Is.True);
            Assert.That(got2!.CommandId, Is.EqualTo(r2.CommandId));
            Assert.That(host.TryGetCommand(r3.CommandId, out var got3), Is.True);
            Assert.That(got3!.CommandId, Is.EqualTo(r3.CommandId));
        }

        private sealed class CancellingNode : ISignalNode
        {
            private static readonly string[] _invokeAction = { SignalActions.Invoke };

            internal CancellingNode(string id) => Id = id;

            public string Id { get; }

            public SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(Id, SignalNodeKind.Custom, true, _invokeAction);

            public ValueTask<SignalResult> ExecuteAsync(SignalCommand command, CancellationToken cancellationToken) =>
                throw new OperationCanceledException(cancellationToken);
        }

        private sealed class ThrowingDisposable : IDisposable
        {
            private readonly string _message;

            internal ThrowingDisposable(string message) => _message = message;

            public void Dispose() => throw new InvalidOperationException(_message);
        }

        [Test]
        public async Task Dispose_CompletesPendingWaitsAsFalse_FiresIsRecordingChangedFalse_AndRejectsSubsequentOperations()
        {
            var host = SignalHost.Create().Build();
            var recordingEvents = new List<bool>();
            host.IsRecordingChanged += v => recordingEvents.Add(v);

            host.StartRecording("rec-dispose");
            var waitPredicateTask = host.WaitForAsync(_ => false, TimeSpan.FromSeconds(30));
            var waitNodeTask = host.WaitForNodeAsync("missing.node", TimeSpan.FromSeconds(30));

            Assert.That(waitPredicateTask.IsCompleted, Is.False);
            Assert.That(waitNodeTask.IsCompleted, Is.False);

            host.Dispose();
            host.Dispose();

            Assert.That(await waitPredicateTask, Is.False);
            Assert.That(await waitNodeTask, Is.False);
            Assert.That(host.IsRecording, Is.False);
            Assert.That(recordingEvents, Is.EqualTo(_expectedRecordingEvents));

            Assert.That(
                (Action)(() => host.RegisterButton("btn.after", () => { })),
                Throws.TypeOf<ObjectDisposedException>()
            );
            Assert.That(
                (Action)(() => host.RegisterStateProvider("st.after", () => new Dictionary<string, SignalValue>())),
                Throws.TypeOf<ObjectDisposedException>()
            );
            Assert.That((Action)(() => host.GetNodes()), Throws.TypeOf<ObjectDisposedException>());
            Assert.That((Action)(() => host.TryGetNode("btn.after", out _)), Throws.TypeOf<ObjectDisposedException>());
            Assert.That((Action)(() => host.CaptureSnapshot()), Throws.TypeOf<ObjectDisposedException>());
            Assert.That(
                (Action)(() => host.Enqueue(SignalCommand.Invoke("btn.after"))),
                Throws.TypeOf<ObjectDisposedException>()
            );
            Assert.That((Action)(() => host.TryGetCommand("cmd-1", out _)), Throws.TypeOf<ObjectDisposedException>());
            Assert.That((Action)(() => host.CancelCommand("cmd-1")), Throws.TypeOf<ObjectDisposedException>());
            Assert.That(
                (Action)(() => host.WaitForAsync(_ => true, TimeSpan.FromSeconds(1))),
                Throws.TypeOf<ObjectDisposedException>()
            );
            Assert.That(
                (Action)(() => host.WaitForNodeAsync("btn.after", TimeSpan.FromSeconds(1))),
                Throws.TypeOf<ObjectDisposedException>()
            );
            Assert.That((Action)(() => host.StartRecording("rec-after")), Throws.TypeOf<ObjectDisposedException>());
            Assert.That((Action)(() => host.StopRecording()), Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public async Task EvaluateWaits_WhenPredicateThrows_FaultsAndRemovesThrowingWaitWithoutBreakingOtherWaits()
        {
            using var host = SignalHost.Create().Build();
            var ready = false;
            var executed = 0;
            using var reg = host.RegisterButton("btn.ok", () => executed++);
            using var state = host.RegisterStateProvider("flag", () =>
                new Dictionary<string, SignalValue> { ["ready"] = SignalValue.From(ready) }
            );

            var predicateCalls = 0;
            var throwingWait = host.WaitForAsync(
                _ =>
                {
                    predicateCalls++;
                    if (predicateCalls == 1)
                    {
                        return false;
                    }

                    throw new InvalidOperationException("predicate boom");
                },
                TimeSpan.FromSeconds(10)
            );

            var healthyWait = host.WaitForAsync(s => s.States["flag"]["ready"].GetBoolean(), TimeSpan.FromSeconds(10));

            Assert.That(throwingWait.IsCompleted, Is.False);
            Assert.That(healthyWait.IsCompleted, Is.False);

            host.ProcessPending();

            var ex = Assert.ThrowsAsync<InvalidOperationException>(new Func<Task>(async () => await throwingWait));
            Assert.That(ex!.Message, Is.EqualTo("predicate boom"));
            Assert.That(predicateCalls, Is.EqualTo(2));
            Assert.That(healthyWait.IsCompleted, Is.False);

            // Subsequent ProcessPending must not re-invoke the removed throwing predicate,
            // and must resolve the healthy wait and execute queued commands normally.
            ready = true;
            var cmdHandle = host.Enqueue(SignalCommand.Invoke("btn.ok"));
            host.ProcessPending();

            Assert.That(await healthyWait, Is.True);
            Assert.That((await cmdHandle.Completion).IsSuccess, Is.True);
            Assert.That(executed, Is.EqualTo(1));
            Assert.That(predicateCalls, Is.EqualTo(2));
        }

        [Test]
        public async Task EventSubscribers_WhenOneThrows_OtherSubscribersAndSubsequentCommandsContinue()
        {
            using var host = SignalHost.Create().WithImmediateExecution().Build();

            var registeredIds = new List<string>();
            var unregisteredIds = new List<string>();
            var completedIds = new List<string>();
            var revisions = new List<long>();
            var recordingStates = new List<bool>();

            host.NodeRegistered += _ => throw new InvalidOperationException("reg boom");
            host.NodeRegistered += node => registeredIds.Add(node.Id);

            host.NodeUnregistered += _ => throw new InvalidOperationException("unreg boom");
            host.NodeUnregistered += id => unregisteredIds.Add(id);

            host.CommandCompleted += _ => throw new InvalidOperationException("cmd boom");
            host.CommandCompleted += res => completedIds.Add(res.CommandId);

            host.RevisionChanged += _ => throw new InvalidOperationException("rev boom");
            host.RevisionChanged += rev => revisions.Add(rev);

            host.IsRecordingChanged += _ => throw new InvalidOperationException("rec boom");
            host.IsRecordingChanged += rec => recordingStates.Add(rec);

            var count = 0;
            var reg = host.RegisterButton("btn.safe", () => count++);
            host.StartRecording("rec-safe");
            var r1 = await host.InvokeAsync("btn.safe");
            var r2 = await host.InvokeAsync("btn.safe");
            host.StopRecording();
            reg.Dispose();

            Assert.That(r1.IsSuccess, Is.True);
            Assert.That(r2.IsSuccess, Is.True);
            Assert.That(count, Is.EqualTo(2));
            Assert.That(registeredIds, Is.EqualTo(_expectedSafeButtonId));
            Assert.That(unregisteredIds, Is.EqualTo(_expectedSafeButtonId));
            Assert.That(completedIds, Is.EqualTo(new[] { r1.CommandId, r2.CommandId }));
            Assert.That(revisions, Is.EqualTo(_expectedSafeRevisions));
            Assert.That(recordingStates, Is.EqualTo(_expectedRecordingEvents));
        }

        [Test]
        public void SignalNodeScope_Dispose_WhenOneUnregisterThrows_UnregistersAllRemainingNodes()
        {
            using var host = SignalHost.Create().Build();
            var registrationsField = typeof(SignalNodeScope).GetField(
                "_registrations",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            Assert.That(registrationsField, Is.Not.Null);

            // Single throwing registration rethrows original exception after unregistering all nodes
            var scope1 = host.BeginScope()
                .Button("scope.a", () => { })
                .Button("scope.b", () => { })
                .Button("scope.c", () => { });

            var list1 = (List<IDisposable>)registrationsField!.GetValue(scope1)!;
            list1.Insert(1, new ThrowingDisposable("unregister boom"));

            var singleEx = Assert.Throws<InvalidOperationException>((Action)(() => scope1.Dispose()));
            Assert.That(singleEx!.Message, Is.EqualTo("unregister boom"));
            Assert.That(host.NodeCount, Is.EqualTo(0));
            Assert.That(host.TryGetNode("scope.a", out _), Is.False);
            Assert.That(host.TryGetNode("scope.b", out _), Is.False);
            Assert.That(host.TryGetNode("scope.c", out _), Is.False);

            // Multiple throwing registrations throw AggregateException after unregistering all nodes
            var scope2 = host.BeginScope().Button("scope.x", () => { }).Button("scope.y", () => { });

            var list2 = (List<IDisposable>)registrationsField.GetValue(scope2)!;
            list2.Insert(1, new ThrowingDisposable("boom 1"));
            list2.Add(new ThrowingDisposable("boom 2"));

            var aggEx = Assert.Throws<AggregateException>((Action)(() => scope2.Dispose()));
            Assert.That(aggEx!.InnerExceptions, Has.Count.EqualTo(2));
            Assert.That(host.NodeCount, Is.EqualTo(0));
            Assert.That(host.TryGetNode("scope.x", out _), Is.False);
            Assert.That(host.TryGetNode("scope.y", out _), Is.False);
        }

        [Test]
        public async Task PreCancelledToken_AndCancellingNode_ResultInCancelled()
        {
            using var host = SignalHost.Create().WithImmediateExecution().Build();
            var invoked = 0;
            using var btnReg = host.RegisterButton("btn.ok", () => invoked++);
            using var cancelReg = host.RegisterNode(new CancellingNode("node.cancel"));

            using var cts = new CancellationTokenSource();
            cts.Cancel();

            // Pre-cancelled Enqueue completes immediately as Cancelled without invoking node
            var handle = host.Enqueue(SignalCommand.Invoke("btn.ok"), cts.Token);
            Assert.That(handle.Completion.IsCompleted, Is.True);
            var enqueueResult = await handle.Completion;
            Assert.That(enqueueResult.Status, Is.EqualTo(SignalStatus.Cancelled));
            Assert.That(enqueueResult.ErrorCode, Is.EqualTo("Cancelled"));
            Assert.That(invoked, Is.EqualTo(0));

            // Pre-cancelled WaitForAsync / WaitForNodeAsync return already-cancelled tasks
            var waitTask = host.WaitForAsync(_ => true, TimeSpan.FromSeconds(5), cts.Token);
            Assert.That(waitTask.IsCanceled, Is.True);
            Assert.ThrowsAsync<TaskCanceledException>(new Func<Task>(async () => await waitTask));

            var waitNodeTask = host.WaitForNodeAsync("btn.ok", TimeSpan.FromSeconds(5), cancellationToken: cts.Token);
            Assert.That(waitNodeTask.IsCanceled, Is.True);
            Assert.ThrowsAsync<TaskCanceledException>(new Func<Task>(async () => await waitNodeTask));

            // Node throwing OperationCanceledException in ExecuteAsync results in SignalStatus.Cancelled
            var nodeResult = await host.InvokeAsync("node.cancel");
            Assert.That(nodeResult.Status, Is.EqualTo(SignalStatus.Cancelled));
            Assert.That(nodeResult.ErrorCode, Is.EqualTo("Cancelled"));
        }

        [Test]
        public void SignalStateSnapshot_TryGetNode_BinarySearchFindsFirstMiddleLastAndMissingIds()
        {
            var actions = new[] { SignalActions.Invoke };
            var nodes = new[]
            {
                new SignalNodeSnapshot("node.e", SignalNodeKind.Button, true, actions, SignalValue.From("e")),
                new SignalNodeSnapshot("node.b", SignalNodeKind.Button, true, actions, SignalValue.From("b")),
                new SignalNodeSnapshot("node.d", SignalNodeKind.Button, true, actions, SignalValue.From("d")),
                new SignalNodeSnapshot("node.a", SignalNodeKind.Button, true, actions, SignalValue.From("a")),
                new SignalNodeSnapshot("node.c", SignalNodeKind.Button, true, actions, SignalValue.From("c")),
            };

            var snapshot = new SignalStateSnapshot(1, DateTimeOffset.UtcNow, nodes);

            Assert.That(snapshot.TryGetNode("node.a", out var first), Is.True);
            Assert.That(first!.Id, Is.EqualTo("node.a"));
            Assert.That(first.Value.GetString(), Is.EqualTo("a"));

            Assert.That(snapshot.TryGetNode("node.c", out var middle), Is.True);
            Assert.That(middle!.Id, Is.EqualTo("node.c"));
            Assert.That(middle.Value.GetString(), Is.EqualTo("c"));

            Assert.That(snapshot.TryGetNode("node.e", out var last), Is.True);
            Assert.That(last!.Id, Is.EqualTo("node.e"));
            Assert.That(last.Value.GetString(), Is.EqualTo("e"));

            Assert.That(snapshot.TryGetNode("node.b", out var second), Is.True);
            Assert.That(second!.Id, Is.EqualTo("node.b"));

            Assert.That(snapshot.TryGetNode("node.d", out var fourth), Is.True);
            Assert.That(fourth!.Id, Is.EqualTo("node.d"));

            Assert.That(snapshot.TryGetNode("node.0", out var beforeFirst), Is.False);
            Assert.That(beforeFirst, Is.Null);
            Assert.That(snapshot.TryGetNode("node.bb", out var between), Is.False);
            Assert.That(between, Is.Null);
            Assert.That(snapshot.TryGetNode("node.z", out var afterLast), Is.False);
            Assert.That(afterLast, Is.Null);
            Assert.That(snapshot.TryGetNode(string.Empty, out var empty), Is.False);
            Assert.That(empty, Is.Null);
            Assert.That(snapshot.TryGetNode(null!, out var nullResult), Is.False);
            Assert.That(nullResult, Is.Null);
        }
    }
}
