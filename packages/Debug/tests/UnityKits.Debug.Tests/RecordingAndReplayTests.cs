using System;
using System.Text.Json;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Tests
{
    public sealed class RecordingAndReplayTests
    {
        [Test]
        public async Task RecordAndReplay_MatchesFinalStateAcrossNodesAndSections()
        {
            var store = new InMemorySignalRecordingStore();

            // Record
            SignalRecording recording;
            using (var host = SignalHost.Create().WithRecordingStore(store).Build())
            {
                var count = 0;
                var flag = false;
                using var reg = host.Scope()
                    .AddSection("state", () => new { count, flag })
                    .AddButton("btn.inc", () => count++)
                    .AddToggle("tgl.flag", () => flag, v => flag = v)
                    .Build();

                host.StartRecording("session-1");
                await host.InvokeAsync("btn.inc");
                await host.SetValueAsync("tgl.flag", SignalValue.From(true));
                await host.InvokeAsync("btn.inc");
                recording = host.StopRecording();
            }

            Assert.That(recording.Id, Is.EqualTo("session-1"));
            Assert.That(recording.Steps, Has.Count.EqualTo(3));
            Assert.That(store.TryGet("session-1", out var loaded), Is.True);
            Assert.That(loaded!.Steps, Has.Count.EqualTo(3));

            // Replay on a fresh host
            using (var replayHost = SignalHost.Create().WithRecordingStore(store).Build())
            {
                var count = 0;
                var flag = false;
                using var reg = replayHost
                    .Scope()
                    .AddSection("state", () => new { count, flag })
                    .AddButton("btn.inc", () => count++)
                    .AddToggle("tgl.flag", () => flag, v => flag = v)
                    .Build();

                var replay = await SignalReplayer.ReplayAsync(replayHost, recording);
                Assert.That(replay.IsSuccess, Is.True);
                Assert.That(replay.Steps, Has.Count.EqualTo(3));
                Assert.That(replay.Comparison, Is.Not.Null);
                Assert.That(replay.Comparison!.IsMatch, Is.True);
                Assert.That(count, Is.EqualTo(2));
                Assert.That(flag, Is.True);
            }
        }

        [Test]
        public void StateComparer_DetectsNodeAndSectionDifferences()
        {
            var now = DateTimeOffset.UtcNow;
            var s1 = new SignalStateSnapshot(
                1,
                now,
                new[] { new SignalSectionSnapshot("game", JsonSerializer.SerializeToElement(new { hp = 100 })) },
                new[]
                {
                    new SignalNodeSnapshot(
                        "n.flag",
                        SignalNodeKind.Toggle,
                        true,
                        new[] { SignalActions.SetValue },
                        SignalValue.From(true),
                        label: "Flag"
                    ),
                }
            );
            var s2 = new SignalStateSnapshot(
                2,
                now,
                new[] { new SignalSectionSnapshot("game", JsonSerializer.SerializeToElement(new { hp = 50 })) },
                new[]
                {
                    new SignalNodeSnapshot(
                        "n.flag",
                        SignalNodeKind.Toggle,
                        true,
                        new[] { SignalActions.SetValue },
                        SignalValue.From(false),
                        label: "Flag"
                    ),
                }
            );

            var same = SignalStateComparer.Compare(s1, s1);
            Assert.That(same.IsMatch, Is.True);

            var diff = SignalStateComparer.Compare(s1, s2);
            Assert.That(diff.IsMatch, Is.False);
            Assert.That(diff.Diffs, Has.Count.EqualTo(2));
        }

        [Test]
        public async Task Replay_StopOnFailure_HaltsEarly()
        {
            SignalRecording recording;
            using (var host = SignalHost.Create().Build())
            {
                using var reg = host.Scope().AddButton("btn.1", () => { }).AddButton("btn.2", () => { }).Build();

                host.StartRecording("rec-stop");
                await host.InvokeAsync("btn.1");
                await host.InvokeAsync("btn.2");
                recording = host.StopRecording();
            }

            // Missing btn.1 on replay host
            using var target = SignalHost.Create().Build();
            using var reg2 = target.RegisterButton("btn.2", () => { });

            var result = await SignalReplayer.ReplayAsync(
                target,
                recording,
                new SignalReplayOptions { StopOnFailure = true, CompareFinalSnapshot = false }
            );
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Steps, Has.Count.EqualTo(1));
        }
    }
}
