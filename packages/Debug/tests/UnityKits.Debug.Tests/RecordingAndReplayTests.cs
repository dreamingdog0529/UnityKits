using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Tests
{
    [TestFixture]
    public sealed class RecordingAndReplayTests
    {
        private static readonly string[] _smokeTestId = { "smoke-test" };
        private static readonly string[] _setValueActions = { SignalActions.SetValue };
        private static readonly string[] _optsEasyHard = { "easy", "hard" };
        private static readonly string[] _optsEasyHardInsane = { "easy", "hard", "insane" };
        private static readonly string[] _optsEasy = { "easy" };
        private static readonly string[] _optsHardEasy = { "hard", "easy" };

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

        [Test]
        public void SignalStateComparer_DetectsRangeAndOptionsDiffsConsistentWithDigest()
        {
            var now = DateTimeOffset.UtcNow;
            var baseRange = new SignalRange(0, 10, 0.5);
            var baseOptions = new SignalOptions(_optsEasyHard);

            SignalStateSnapshot MakeSnapshot(SignalRange? range, SignalOptions? options) =>
                new SignalStateSnapshot(
                    1,
                    now,
                    new[]
                    {
                        new SignalNodeSnapshot(
                            "ctrl",
                            SignalNodeKind.Slider,
                            true,
                            _setValueActions,
                            SignalValue.From(5),
                            range: range,
                            options: options
                        ),
                    }
                );

            var baseline = MakeSnapshot(baseRange, baseOptions);

            // Range Min/Max/Step/Presence diffs
            var diffCases = new[]
            {
                MakeSnapshot(new SignalRange(1, 10, 0.5), baseOptions),
                MakeSnapshot(new SignalRange(0, 20, 0.5), baseOptions),
                MakeSnapshot(new SignalRange(0, 10, 1.0), baseOptions),
                MakeSnapshot(new SignalRange(0, 10, null), baseOptions),
                MakeSnapshot(null, baseOptions),
                // Options presence, added/removed item, reordered items
                MakeSnapshot(baseRange, null),
                MakeSnapshot(baseRange, new SignalOptions(_optsEasyHardInsane)),
                MakeSnapshot(baseRange, new SignalOptions(_optsEasy)),
                MakeSnapshot(baseRange, new SignalOptions(_optsHardEasy)),
            };

            foreach (var candidate in diffCases)
            {
                var result = SignalStateComparer.Compare(baseline, candidate);
                Assert.That(result.IsEqual, Is.False);
                Assert.That(candidate.Digest, Is.Not.EqualTo(baseline.Digest));
                Assert.That(result.Differences, Has.Count.GreaterThan(0));
            }

            // Identical Range and Options match both Comparer and Digest
            var identical = MakeSnapshot(new SignalRange(0, 10, 0.5), new SignalOptions(_optsEasyHard));
            Assert.That(SignalStateComparer.Compare(baseline, identical).IsEqual, Is.True);
            Assert.That(identical.Digest, Is.EqualTo(baseline.Digest));
        }

        [Test]
        public async Task SignalValue_Int64AndDouble_MatchWithoutToleranceAndInReplayAfterJsonRoundTrip()
        {
            var now = DateTimeOffset.UtcNow;
            var snapInt = new SignalStateSnapshot(
                1,
                now,
                new[]
                {
                    new SignalNodeSnapshot(
                        "slider",
                        SignalNodeKind.Slider,
                        true,
                        new[] { SignalActions.SetValue },
                        SignalValue.From(1L)
                    ),
                },
                new Dictionary<string, IReadOnlyDictionary<string, SignalValue>>
                {
                    ["stats"] = new Dictionary<string, SignalValue> { ["hp"] = SignalValue.From(50L) },
                }
            );
            var snapDouble = new SignalStateSnapshot(
                1,
                now,
                new[]
                {
                    new SignalNodeSnapshot(
                        "slider",
                        SignalNodeKind.Slider,
                        true,
                        new[] { SignalActions.SetValue },
                        SignalValue.From(1.0)
                    ),
                },
                new Dictionary<string, IReadOnlyDictionary<string, SignalValue>>
                {
                    ["stats"] = new Dictionary<string, SignalValue> { ["hp"] = SignalValue.From(50.0) },
                }
            );

            var cmp = SignalStateComparer.Compare(snapInt, snapDouble, SignalComparisonOptions.Create());
            Assert.That(cmp.IsEqual, Is.True);

            // JSON round-trip in recording where live host has 50.0 (Double) and JSON deserializes 50.0 or 50
            static SignalHost CreateNumericHost()
            {
                var host = SignalHost.Create().WithImmediateExecution().Build();
                var vol = 50.0;
                host.RegisterSlider("audio.vol", new SignalRange(0, 100, 1), () => vol, v => vol = v);
                host.RegisterStateProvider("audio", () =>
                    new Dictionary<string, SignalValue> { ["vol"] = SignalValue.From(vol) }
                );
                return host;
            }

            using var recHost = CreateNumericHost();
            recHost.StartRecording("num-rec");
            await recHost.SetValueAsync("audio.vol", SignalValue.From(50L));
            var rec = recHost.StopRecording();
            var restored = SignalRecording.FromJson(rec.ToJson());

            var replayResult = await SignalReplayer.ReplayAsync(restored, CreateNumericHost);
            Assert.That(replayResult.IsMatch, Is.True);
        }

        [Test]
        public void SignalStateComparer_EnforcesIgnorePathPrefixBoundaryAndRejectsInvalidFloatTolerance()
        {
            var now = DateTimeOffset.UtcNow;
            var expected = new SignalStateSnapshot(
                1,
                now,
                Array.Empty<SignalNodeSnapshot>(),
                new Dictionary<string, IReadOnlyDictionary<string, SignalValue>>
                {
                    ["a"] = new Dictionary<string, SignalValue> { ["x"] = SignalValue.From(1) },
                    ["ab"] = new Dictionary<string, SignalValue> { ["x"] = SignalValue.From(1) },
                }
            );
            var actual = new SignalStateSnapshot(
                2,
                now,
                Array.Empty<SignalNodeSnapshot>(),
                new Dictionary<string, IReadOnlyDictionary<string, SignalValue>>
                {
                    ["a"] = new Dictionary<string, SignalValue> { ["x"] = SignalValue.From(2) },
                    ["ab"] = new Dictionary<string, SignalValue> { ["x"] = SignalValue.From(2) },
                }
            );

            var cmp = SignalStateComparer.Compare(
                expected,
                actual,
                SignalComparisonOptions.Create().IgnorePath("states.a")
            );
            Assert.That(cmp.IsEqual, Is.False);
            Assert.That(cmp.Differences, Has.Count.EqualTo(1));
            Assert.That(cmp.Differences[0].Path, Is.EqualTo("states.ab.x"));

            Assert.That(
                (Action)(() => SignalComparisonOptions.Create().WithFloatTolerance(-0.01)),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                (Action)(() => SignalComparisonOptions.Create().WithFloatTolerance(double.NaN)),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                (Action)(() => SignalComparisonOptions.Create().WithFloatTolerance(double.PositiveInfinity)),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                (Action)(() => SignalComparisonOptions.Create().WithFloatTolerance(double.NegativeInfinity)),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }

        [Test]
        public async Task SignalReplayer_CoversOptionsOutcomeMismatchEmptyRecordingAndCancellation()
        {
            static SignalHost CreateConfigurableHost(int initialClicks, int stepDelta, bool buttonEnabled)
            {
                var host = SignalHost.Create().WithImmediateExecution().Build();
                var clicks = initialClicks;
                host.RegisterButton("menu.start", () => clicks += stepDelta, "Start", () => buttonEnabled);
                host.RegisterStateProvider("world", () =>
                    new Dictionary<string, SignalValue> { ["clicks"] = SignalValue.From(clicks) }
                );
                return host;
            }

            using var recHost = CreateConfigurableHost(initialClicks: 0, stepDelta: 1, buttonEnabled: true);
            recHost.StartRecording("opt-rec");
            await recHost.InvokeAsync("menu.start");
            await recHost.InvokeAsync("menu.start");
            var recording = recHost.StopRecording();

            // 1. VerifyInitialSnapshot: default true fails when initial differs; false allows matching final
            var initialMismatch = await SignalReplayer.ReplayAsync(recording, () =>
                CreateConfigurableHost(initialClicks: 10, stepDelta: 1, buttonEnabled: true)
            );
            Assert.That(initialMismatch.Status, Is.EqualTo(SignalReplayStatus.Mismatched));
            Assert.That(initialMismatch.FailedStepSequence, Is.EqualTo(0));

            var skipInitial = await SignalReplayer.ReplayAsync(
                recording,
                () =>
                {
                    var host = SignalHost.Create().WithImmediateExecution().Build();
                    var clicks = 10;
                    host.RegisterButton("menu.start", () => clicks = clicks == 10 ? 1 : 2, "Start");
                    host.RegisterStateProvider("world", () =>
                        new Dictionary<string, SignalValue> { ["clicks"] = SignalValue.From(clicks) }
                    );
                    return host;
                },
                SignalReplayOptions.Create().WithVerifyInitialSnapshot(false)
            );
            Assert.That(skipInitial.IsMatch, Is.True);

            // 2. VerifyIntermediateSnapshots(false): step 1 diverges, step 2 converges to final=2
            var skipIntermediate = await SignalReplayer.ReplayAsync(
                recording,
                () =>
                {
                    var host = SignalHost.Create().WithImmediateExecution().Build();
                    var clicks = 0;
                    host.RegisterButton("menu.start", () => clicks = clicks == 0 ? 99 : 2, "Start");
                    host.RegisterStateProvider("world", () =>
                        new Dictionary<string, SignalValue> { ["clicks"] = SignalValue.From(clicks) }
                    );
                    return host;
                },
                SignalReplayOptions.Create().WithVerifyIntermediateSnapshots(false)
            );
            Assert.That(skipIntermediate.IsMatch, Is.True);

            // 3. WithComparison ignoring world.clicks allows diverged state to match
            var ignoredDiff = await SignalReplayer.ReplayAsync(
                recording,
                () => CreateConfigurableHost(initialClicks: 0, stepDelta: 5, buttonEnabled: true),
                SignalReplayOptions
                    .Create()
                    .WithComparison(SignalComparisonOptions.Create().IgnorePath("states.world.clicks"))
            );
            Assert.That(ignoredDiff.IsMatch, Is.True);

            // 4. Command result Status/ErrorCode mismatch
            var statusMismatch = await SignalReplayer.ReplayAsync(recording, () =>
            {
                var host = SignalHost.Create().WithImmediateExecution().Build();
                host.RegisterButton("menu.start", () => throw new InvalidOperationException("boom"), "Start");
                host.RegisterStateProvider("world", () =>
                    new Dictionary<string, SignalValue> { ["clicks"] = SignalValue.From(0) }
                );
                return host;
            });
            Assert.That(statusMismatch.Status, Is.EqualTo(SignalReplayStatus.Mismatched));
            Assert.That(statusMismatch.FailedStepSequence, Is.EqualTo(1));
            Assert.That(statusMismatch.Differences[0].Path, Is.EqualTo("steps[1].status"));

            // 5. 0-step recording
            using var emptyHost = CreateConfigurableHost(0, 1, true);
            emptyHost.StartRecording("empty-rec");
            var emptyRec = emptyHost.StopRecording();
            var emptyReplay = await SignalReplayer.ReplayAsync(emptyRec, () => CreateConfigurableHost(0, 1, true));
            Assert.That(emptyReplay.IsMatch, Is.True);
            Assert.That(emptyReplay.CompletedSteps, Is.EqualTo(0));
            Assert.That(emptyReplay.TotalSteps, Is.EqualTo(0));

            // 6. Cancellation mid-replay
            using var cts = new System.Threading.CancellationTokenSource();
            cts.Cancel();
            Assert.ThrowsAsync<OperationCanceledException>(
                new Func<Task>(async () =>
                    await SignalReplayer.ReplayAsync(
                        recording,
                        () => CreateConfigurableHost(0, 1, true),
                        cancellationToken: cts.Token
                    )
                )
            );
        }

        [Test]
        public async Task FileSignalRecordingStore_RejectsInvalidIdsOverwritesAndReturnsFalseOnMissingDelete()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "sr-store-ext-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FileSignalRecordingStore(tempDir);
                var invalidIds = new[] { "a\\b", "a:b", "a\0b", "..", ".", "a..b", "", "   " };
                foreach (var badId in invalidIds)
                {
                    Assert.That((Action)(() => store.TryLoad(badId, out _)), Throws.TypeOf<ArgumentException>());
                    Assert.That((Action)(() => store.Delete(badId)), Throws.TypeOf<ArgumentException>());
                }

                // Absent delete returns false
                Assert.That(store.Delete("does-not-exist"), Is.False);

                // Overwrite save
                using var host1 = CreateWorld();
                host1.StartRecording("same-id");
                await host1.InvokeAsync("menu.start");
                var rec1 = host1.StopRecording();
                store.Save(rec1);

                using var host2 = CreateWorld();
                host2.StartRecording("same-id");
                await host2.InvokeAsync("menu.start");
                await host2.InvokeAsync("menu.start");
                var rec2 = host2.StopRecording();
                store.Save(rec2);

                Assert.That(store.TryLoad("same-id", out var loaded), Is.True);
                Assert.That(loaded!.Steps.Count, Is.EqualTo(2));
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
        public void FileSignalRecordingStore_RejectsReservedWindowsDeviceNamesAndForbiddenCharacters()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "sr-store-win-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FileSignalRecordingStore(tempDir);
                var now = DateTimeOffset.UtcNow;
                var emptySnapshot = new SignalStateSnapshot(0, now, Array.Empty<SignalNodeSnapshot>());

                var invalidIds = new[]
                {
                    "CON",
                    "con",
                    "PRN",
                    "AUX",
                    "nul",
                    "NUL",
                    "COM1",
                    "com9",
                    "LPT1",
                    "LPT9.log",
                    "con.txt",
                    "a<b",
                    "a>b",
                    "a\"b",
                    "a|b",
                    "a?b",
                    "a*b",
                };

                foreach (var badId in invalidIds)
                {
                    var recording = new SignalRecording(
                        badId,
                        now,
                        now,
                        emptySnapshot,
                        Array.Empty<SignalRecordingStep>(),
                        emptySnapshot
                    );

                    Assert.That(
                        (Action)(() => store.Save(recording)),
                        Throws.TypeOf<ArgumentException>(),
                        $"Save should reject '{badId}'."
                    );
                    Assert.That(
                        (Action)(() => store.TryLoad(badId, out _)),
                        Throws.TypeOf<ArgumentException>(),
                        $"TryLoad should reject '{badId}'."
                    );
                    Assert.That(
                        (Action)(() => store.Delete(badId)),
                        Throws.TypeOf<ArgumentException>(),
                        $"Delete should reject '{badId}'."
                    );
                }
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }
    }
}
