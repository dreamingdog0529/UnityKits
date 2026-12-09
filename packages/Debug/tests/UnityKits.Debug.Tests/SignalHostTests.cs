using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Tests
{
    public sealed class SignalHostTests
    {
        private static readonly bool[] _expectedRecordingEvents = { true, false };
        private static readonly string[] _modeOptions = { "Easy", "Normal", "Hard" };

        [Test]
        public async Task ImmediateExecution_ButtonsTogglesSlidersSelectsInputsDialogsAndSections_WorkEndToEnd()
        {
            using var host = SignalHost.Create().Build();
            var clicked = 0;
            var paused = false;
            var volume = 0.5;
            var mode = "Normal";
            var playerName = "Hero";
            var closed = false;

            using var scope = host.Scope()
                .AddSection("game", () =>
                    new
                    {
                        clicked,
                        paused,
                        volume,
                        mode,
                        playerName,
                    }
                )
                .AddButton("game.click", () => clicked++, "Click")
                .AddToggle("game.paused", () => paused, v => paused = v, "Paused")
                .AddSlider("game.volume", 0, 1, () => volume, v => volume = v, step: 0.1, label: "Volume")
                .AddSelect("game.mode", _modeOptions, () => mode, v => mode = v, "Mode")
                .AddInput("game.name", () => playerName, v => playerName = v, "Name")
                .AddDialog("ui.dialog", () => closed = true, "Dialog")
                .Build();

            Assert.That(host.SectionCount, Is.EqualTo(1));
            Assert.That(host.NodeCount, Is.EqualTo(6));

            var r1 = await host.InvokeAsync("game.click");
            Assert.That(r1.IsSuccess, Is.True);
            Assert.That(clicked, Is.EqualTo(1));

            var r2 = await host.SetValueAsync("game.paused", SignalValue.From(true));
            Assert.That(r2.IsSuccess, Is.True);
            Assert.That(paused, Is.True);

            var r3 = await host.SetValueAsync("game.volume", SignalValue.From(0.8));
            Assert.That(r3.IsSuccess, Is.True);
            Assert.That(volume, Is.EqualTo(0.8).Within(1e-6));

            var r4 = await host.SetValueAsync("game.mode", SignalValue.From("Hard"));
            Assert.That(r4.IsSuccess, Is.True);
            Assert.That(mode, Is.EqualTo("Hard"));

            var r5 = await host.SetValueAsync("game.name", SignalValue.From("Mage"));
            Assert.That(r5.IsSuccess, Is.True);
            Assert.That(playerName, Is.EqualTo("Mage"));

            var r6 = await host.CloseAsync("ui.dialog");
            Assert.That(r6.IsSuccess, Is.True);
            Assert.That(closed, Is.True);

            var snap = host.CaptureSnapshot();
            Assert.That(snap.Sections, Has.Count.EqualTo(1));
            Assert.That(snap.Nodes, Has.Count.EqualTo(6));
            Assert.That(snap.TryGetSection("game", out var gameSection), Is.True);
            Assert.That(gameSection!.Data!.Value.GetProperty("playerName").GetString(), Is.EqualTo("Mage"));
            Assert.That(snap.TryGetNode("game.volume", out var volNode), Is.True);
            Assert.That(volNode!.Value.TryGetNumber(out var vNum) && Math.Abs(vNum - 0.8) < 1e-6, Is.True);
            Assert.That(snap.ToJson(), Does.Contain("\"game.click\""));
        }

        [Test]
        public async Task ErrorHandling_MissingDisabledInvalidValueAndExceptions_ReturnStructuredResults()
        {
            using var host = SignalHost.Create().Build();
            var value = 1.0;

            using var reg = host.Scope()
                .AddButton("btn.disabled", () => { }, isEnabled: () => false)
                .AddButton("btn.throws", () => throw new InvalidOperationException("boom"))
                .AddSlider("slider.x", 0, 10, () => value, v => value = v)
                .Build();

            var missing = await host.InvokeAsync("no.such.node");
            Assert.That(missing.Status, Is.EqualTo(SignalCommandStatus.Rejected));
            Assert.That(missing.Result.ErrorCode, Is.EqualTo("NodeNotFound"));

            var disabled = await host.InvokeAsync("btn.disabled");
            Assert.That(disabled.Status, Is.EqualTo(SignalCommandStatus.Rejected));
            Assert.That(disabled.Result.ErrorCode, Is.EqualTo("NodeDisabled"));

            var oob = await host.SetValueAsync("slider.x", SignalValue.From(99.0));
            Assert.That(oob.Status, Is.EqualTo(SignalCommandStatus.Rejected));
            Assert.That(oob.Result.ErrorCode, Is.EqualTo("OutOfRange"));

            var unsupported = await host.CloseAsync("slider.x");
            Assert.That(unsupported.Status, Is.EqualTo(SignalCommandStatus.Rejected));
            Assert.That(unsupported.Result.ErrorCode, Is.EqualTo("UnsupportedAction"));

            var thrown = await host.InvokeAsync("btn.throws");
            Assert.That(thrown.Status, Is.EqualTo(SignalCommandStatus.Failed));
            Assert.That(thrown.Result.ErrorCode, Is.EqualTo("OperationFailed"));
        }

        [Test]
        public async Task QueuedExecution_ProcessPendingAndCancel_WorkDeterministically()
        {
            using var host = SignalHost.Create().WithImmediateExecution(false).Build();
            var count = 0;
            using var reg = host.RegisterButton("btn.inc", () => count++);

            var h1 = host.Enqueue(SignalCommand.Invoke("btn.inc"));
            var h2 = host.Enqueue(SignalCommand.Invoke("btn.inc"));
            Assert.That(host.PendingCommandCount, Is.EqualTo(2));
            Assert.That(host.CancelCommand(h2.CommandId), Is.True);

            var processed = host.ProcessPending();
            Assert.That(processed, Is.EqualTo(1));
            Assert.That(count, Is.EqualTo(1));

            var r1 = await h1.Completion;
            var r2 = await h2.Completion;
            Assert.That(r1.Status, Is.EqualTo(SignalCommandStatus.Succeeded));
            Assert.That(r2.Status, Is.EqualTo(SignalCommandStatus.Cancelled));
            Assert.That(host.TryGetCommand(h1.CommandId, out var stored), Is.True);
            Assert.That(stored!.IsSuccess, Is.True);
        }

        [Test]
        public async Task WaitForNode_AndWaitForSection_CompleteWhenConditionSatisfied()
        {
            using var host = SignalHost.Create().Build();
            var ready = false;
            using var reg = host.Scope()
                .AddToggle("app.ready", () => ready, v => ready = v)
                .AddSection("app", () => new { ready })
                .Build();

            var waitTask = host.WaitForNodeAsync(
                "app.ready",
                expectedValue: SignalValue.From(true),
                timeout: TimeSpan.FromSeconds(2)
            );
            Assert.That(waitTask.IsCompleted, Is.False);

            await host.SetValueAsync("app.ready", SignalValue.From(true));
            var matched = await waitTask;
            Assert.That(matched, Is.True);

            var timeoutMatched = await host.WaitForNodeAsync(
                "app.ready",
                expectedValue: SignalValue.From(false),
                timeout: TimeSpan.FromMilliseconds(50)
            );
            Assert.That(timeoutMatched, Is.False);
        }

        [Test]
        public void FilteringAndDuplicateRegistration_BehaveCorrectly()
        {
            using var host = SignalHost.Create().Build();
            using var r1 = host.RegisterButton("ui.ok", () => { });
            using var r2 = host.RegisterButton("ui.disabled", () => { }, isEnabled: () => false);
            using var r3 = host.RegisterToggle("game.paused", () => false, _ => { });
            using var s1 = host.RegisterSection("alpha", () => new { a = 1 });

            Assert.That(host.GetNodes(prefix: "ui."), Has.Count.EqualTo(2));
            Assert.That(host.GetNodes(prefix: "ui.", enabledOnly: true), Has.Count.EqualTo(1));
            Assert.That(host.GetNodes(kind: SignalNodeKind.Toggle), Has.Count.EqualTo(1));
            var sections = host.GetSections();
            Assert.That(sections, Has.Count.EqualTo(1));
            Assert.That(sections[0].Name, Is.EqualTo("alpha"));

            Assert.That(() => host.RegisterButton("ui.ok", () => { }), Throws.TypeOf<ArgumentException>());
            Assert.That(() => host.RegisterSection("alpha", () => new { a = 2 }), Throws.TypeOf<ArgumentException>());
        }

        private sealed class ThrowingSaveStore : ISignalRecordingStore
        {
            public void Save(SignalRecording recording) => throw new InvalidOperationException("disk full");

            public bool TryGet(string id, [NotNullWhen(true)] out SignalRecording? recording)
            {
                recording = null;
                return false;
            }

            public IReadOnlyList<string> ListIds() => Array.Empty<string>();
        }

        [Test]
        public async Task ReentrancyAndExceptions_DoNotHangOrLeakRecordingState()
        {
            // 1. Failing section snapshot does not block command completion during recording
            using (var host = SignalHost.Create().WithImmediateExecution(false).Build())
            {
                var shouldThrow = false;
                host.RegisterButton("btn.ok", () => { });
                host.RegisterSection("flaky", () =>
                    shouldThrow
                        ? throw new InvalidOperationException("snapshot boom")
                        : JsonSerializer.SerializeToElement(new { ok = true })
                );
                host.StartRecording("rec-flaky");
                shouldThrow = true;
                var handle = host.Enqueue(SignalCommand.Invoke("btn.ok"));
                host.ProcessPending();
                var result = await handle.Completion;
                Assert.That(result.IsSuccess, Is.True);
                var snap = host.CaptureSnapshot();
                Assert.That(snap.TryGetSection("flaky", out var sec), Is.True);
                Assert.That(sec!.Error, Does.Contain("snapshot boom"));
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
        }
    }
}
