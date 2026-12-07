using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests
{
    [TestFixture]
    public sealed class RecordingAndReplayTests
    {
        private static readonly string[] _smokeTestId = { "smoke-test" };

        private static SignalHost CreateWorld(ISignalRecordingStore? store = null, bool injectDivergence = false)
        {
            var host = SignalHost.Create().WithRecordingStore(store).WithImmediateExecution().Build();
            var clicks = 0;
            var name = "init";

            host.RegisterButton("menu.start", () => clicks += injectDivergence ? 2 : 1, "Start");
            host.RegisterNode(new TextInputNode("settings.name", () => name, v => name = v));
            host.RegisterStateProvider("world", () =>
                new Dictionary<string, SignalValue>
                {
                    ["clicks"] = SignalValue.From(clicks),
                    ["name"] = SignalValue.From(name),
                }
            );
            return host;
        }

        private sealed class TextInputNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };
            private readonly Func<string> _getter;
            private readonly Action<string> _setter;

            internal TextInputNode(string id, Func<string> getter, Action<string> setter)
                : base(id)
            {
                _getter = getter;
                _setter = setter;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(Id, SignalNodeKind.Input, true, _actions, SignalValue.From(_getter()));

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!value.TryGetString(out var text))
                {
                    return SignalResult.Rejected("InvalidValue", "Expected string.");
                }

                _setter(text);
                return SignalResult.Succeeded();
            }
        }

        [Test]
        public async Task RecordAndReplay_MatchesIdenticalWorldAndDetectsDivergence()
        {
            var store = new InMemorySignalRecordingStore();
            using var host = CreateWorld(store);

            var recId = host.StartRecording("session-1");
            Assert.That(recId, Is.EqualTo("session-1"));
            Assert.That(host.IsRecording, Is.True);
            Assert.That((Action)(() => host.StartRecording()), Throws.TypeOf<InvalidOperationException>());

            await host.InvokeAsync("menu.start");
            await host.SetValueAsync("settings.name", SignalValue.From("hero"));

            var recording = host.StopRecording();
            Assert.That(host.IsRecording, Is.False);
            Assert.That(recording.Steps.Count, Is.EqualTo(2));
            Assert.That((Action)(() => host.StopRecording()), Throws.TypeOf<InvalidOperationException>());

            var matched = await SignalReplayer.ReplayAsync(store, "session-1", () => CreateWorld());
            Assert.That(matched.IsMatch, Is.True);
            Assert.That(matched.CompletedSteps, Is.EqualTo(2));
            Assert.That(matched.Differences, Is.Empty);

            var diverged = await SignalReplayer.ReplayAsync(store, "session-1", () =>
                CreateWorld(injectDivergence: true)
            );
            Assert.That(diverged.Status, Is.EqualTo(SignalReplayStatus.Mismatched));
            Assert.That(diverged.FailedStepSequence, Is.EqualTo(1));
            Assert.That(diverged.Differences, Has.Count.GreaterThan(0));
            Assert.That(diverged.Differences[0].Path, Is.EqualTo("states.world.clicks"));
            Assert.That(diverged.Differences[0].Expected, Is.EqualTo("1"));
            Assert.That(diverged.Differences[0].Actual, Is.EqualTo("2"));

            var missing = await SignalReplayer.ReplayAsync(store, "does-not-exist", () => CreateWorld());
            Assert.That(missing.Status, Is.EqualTo(SignalReplayStatus.Failed));
        }

        [Test]
        public async Task FileSignalRecordingStore_PersistsListsDeletesAndRejectsPathTraversal()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "sr-store-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FileSignalRecordingStore(tempDir);
                using var host = CreateWorld(store);
                host.StartRecording("smoke-test");
                await host.InvokeAsync("menu.start");
                host.StopRecording();

                Assert.That(store.ListIds(), Is.EqualTo(_smokeTestId));
                Assert.That(store.TryLoad("smoke-test", out var loaded), Is.True);
                Assert.That(loaded!.Steps.Count, Is.EqualTo(1));
                Assert.That(store.Delete("smoke-test"), Is.True);
                Assert.That(store.ListIds(), Is.Empty);

                Assert.That((Action)(() => store.TryLoad("../escape", out _)), Throws.TypeOf<ArgumentException>());
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        [Test]
        public void SignalStateComparer_SupportsIgnoredPathsAndFloatTolerance()
        {
            var now = DateTimeOffset.UtcNow;
            var expected = new SignalStateSnapshot(
                1,
                now,
                new[]
                {
                    new SignalNodeSnapshot(
                        "slider",
                        SignalNodeKind.Slider,
                        true,
                        new[] { SignalActions.SetValue },
                        SignalValue.From(1.000)
                    ),
                },
                new Dictionary<string, IReadOnlyDictionary<string, SignalValue>>
                {
                    ["telemetry"] = new Dictionary<string, SignalValue> { ["fps"] = SignalValue.From(60) },
                }
            );
            var actual = new SignalStateSnapshot(
                2,
                now,
                new[]
                {
                    new SignalNodeSnapshot(
                        "slider",
                        SignalNodeKind.Slider,
                        true,
                        new[] { SignalActions.SetValue },
                        SignalValue.From(1.005)
                    ),
                },
                new Dictionary<string, IReadOnlyDictionary<string, SignalValue>>
                {
                    ["telemetry"] = new Dictionary<string, SignalValue> { ["fps"] = SignalValue.From(59) },
                }
            );

            var strict = SignalStateComparer.Compare(expected, actual);
            Assert.That(strict.IsEqual, Is.False);
            Assert.That(strict.Differences, Has.Count.EqualTo(2));

            var relaxed = SignalStateComparer.Compare(
                expected,
                actual,
                SignalComparisonOptions.Create().WithFloatTolerance(0.01).IgnorePath("states.telemetry")
            );
            Assert.That(relaxed.IsEqual, Is.True);
        }
    }
}
