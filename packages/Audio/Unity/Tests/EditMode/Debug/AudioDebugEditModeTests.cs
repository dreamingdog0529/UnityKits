using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Audio.Debug;
using UnityKits.Debug.Signals;

namespace UnityKits.Audio.Tests.EditMode.Debug
{
    [AudioChannels]
    public sealed partial class DebugEditModeAudioChannels
    {
        public sealed partial class GeneralChannel
        {
            public sealed partial class BgmChannel { }

            public sealed partial class SeChannel { }
        }
    }

    public sealed class AudioDebugEditModeTests
    {
        private const float Delta = 0.0001f;

        private sealed class FakeBackend : IAudioPlaybackBackend
        {
            public List<AudioChannel> StoppedChannels { get; } = new();
            public int StopAllCount { get; private set; }

            public void AttachChannels(IReadOnlyList<AudioChannel> channels) { }

            public ValueTask<AudioPlaybackHandle> PlayAsync(
                AudioDefinition definition,
                CancellationToken cancellationToken = default
            )
            {
                definition.Channel.SetCurrentAddress(definition.Address);
                definition.Channel.SetPlaying(true);
                return new ValueTask<AudioPlaybackHandle>(AudioPlaybackHandle.Invalid);
            }

            public void Stop(AudioChannel channel)
            {
                StoppedChannels.Add(channel);
                channel.SetCurrentAddress(null);
                channel.SetPlaying(false);
            }

            public void StopAll() => StopAllCount++;

            public void OnChannelEffectiveStateChanged(AudioChannel channel) { }

            public void Dispose() { }
        }

        [Test]
        public void BindDebug_ValidatesArguments()
        {
            using var audio = new Audio<DebugEditModeAudioChannels>(new FakeBackend());
            using var hub = SignalHost.Create().Build();
            IAudio<DebugEditModeAudioChannels>? nullAudio = null;

            Assert.That(() => nullAudio!.BindDebug(hub), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => audio.BindDebug(null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => audio.BindDebug(hub, sectionName: ""), Throws.TypeOf<ArgumentException>());
            Assert.That(() => audio.BindDebug(hub, sectionName: "   "), Throws.TypeOf<ArgumentException>());
            Assert.That(() => audio.BindDebug(hub, controlPrefix: ""), Throws.TypeOf<ArgumentException>());
            Assert.That(() => audio.BindDebug(hub, controlPrefix: "   "), Throws.TypeOf<ArgumentException>());
            Assert.That(() => audio.BindDebug(hub, volumeStep: 0), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(
                () => audio.BindDebug(hub, volumeStep: double.NaN),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(() => audio.BindDebug(hub, pitchStep: -0.1), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(
                () => audio.BindDebug(hub, pitchStep: double.PositiveInfinity),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }

        [Test]
        public async Task BindDebug_CapturesFullSnapshotMutatesControlsAndUnregistersOnDispose()
        {
            var backend = new FakeBackend();
            using var audio = new Audio<DebugEditModeAudioChannels>(backend);
            audio.Channels.General.Bgm.SetVolume(0.6f);
            audio.Channels.General.Bgm.SetPitch(1.25f);
            audio.PlayExclusive(audio.Channels.General.Bgm, "bgm/title").StartAsync().GetAwaiter().GetResult();

            using var hub = SignalHost.Create().Build();
            using (audio.BindDebug(hub))
            {
                var snapshot = hub.CaptureSnapshot();
                Assert.That(snapshot.Sections.Count, Is.EqualTo(1));
                Assert.That(snapshot.Sections[0].Name, Is.EqualTo("audio"));
                Assert.That(snapshot.Sections[0].Data.HasValue, Is.True);

                var data = snapshot.Sections[0].Data!.Value;
                Assert.That(data.GetProperty("isGloballyMuted").GetBoolean(), Is.False);
                Assert.That(data.GetProperty("isGloballyPaused").GetBoolean(), Is.False);
                var channels = data.GetProperty("channels");
                Assert.That(channels.GetArrayLength(), Is.EqualTo(3));

                var bgmDto = channels[1];
                Assert.That(bgmDto.GetProperty("name").GetString(), Is.EqualTo("Bgm"));
                Assert.That(bgmDto.GetProperty("path").GetString(), Is.EqualTo("General.Bgm"));
                Assert.That(bgmDto.GetProperty("parentPath").GetString(), Is.EqualTo("General"));
                Assert.That(bgmDto.GetProperty("volume").GetSingle(), Is.EqualTo(0.6f).Within(Delta));
                Assert.That(bgmDto.GetProperty("pitch").GetSingle(), Is.EqualTo(1.25f).Within(Delta));
                Assert.That(bgmDto.GetProperty("isPlaying").GetBoolean(), Is.True);
                Assert.That(bgmDto.GetProperty("currentAddress").GetString(), Is.EqualTo("bgm/title"));

                await hub.SetValueAsync("audio.General.Bgm.volume", 0.4);
                Assert.That(audio.Channels.General.Bgm.Volume, Is.EqualTo(0.4f).Within(Delta));

                await hub.SetValueAsync("audio.General.Bgm.pitch", 1.5);
                Assert.That(audio.Channels.General.Bgm.Pitch, Is.EqualTo(1.5f).Within(Delta));

                await hub.SetValueAsync("audio.General.Bgm.muted", true);
                Assert.That(audio.Channels.General.Bgm.IsMuted, Is.True);

                await hub.SetValueAsync("audio.General.Bgm.paused", true);
                Assert.That(audio.Channels.General.Bgm.IsPaused, Is.True);

                await hub.InvokeAsync("audio.General.Bgm.stop");
                Assert.That(backend.StoppedChannels, Contains.Item(audio.Channels.General.Bgm));

                await hub.SetValueAsync("audio.muteAll", true);
                await hub.SetValueAsync("audio.pauseAll", true);
                Assert.That(audio.Channels.IsMuted, Is.True);
                Assert.That(audio.Channels.IsPaused, Is.True);

                await hub.InvokeAsync("audio.stopAll");
                Assert.That(backend.StopAllCount, Is.EqualTo(1));

                await hub.InvokeAsync("audio.resetAll");
                Assert.That(audio.Channels.IsMuted, Is.False);
                Assert.That(audio.Channels.IsPaused, Is.False);
                Assert.That(audio.Channels.General.Bgm.Volume, Is.EqualTo(1f).Within(Delta));
                Assert.That(audio.Channels.General.Bgm.Pitch, Is.EqualTo(1f).Within(Delta));
                Assert.That(audio.Channels.General.Bgm.IsMuted, Is.False);
                Assert.That(audio.Channels.General.Bgm.IsPaused, Is.False);
            }

            Assert.That(hub.CaptureSnapshot().Sections, Is.Empty);
            Assert.That(hub.CaptureSnapshot().Nodes, Is.Empty);
        }

        [Test]
        public async Task BindDebug_SlidersIgnoreNonFiniteAndClampOutOfRangeValues()
        {
            using var audio = new Audio<DebugEditModeAudioChannels>(new FakeBackend());
            using var hub = SignalHost.Create().Build();

            using (audio.BindDebug(hub))
            {
                Assert.That(hub.TryGetNode("audio.General.Bgm.volume", out var volNode), Is.True);
                Assert.That(volNode!.Kind, Is.EqualTo(SignalNodeKind.Slider));
                Assert.That(hub.TryGetNode("audio.General.Bgm.pitch", out var pitchNode), Is.True);
                Assert.That(pitchNode!.Kind, Is.EqualTo(SignalNodeKind.Slider));

                audio.Channels.General.Bgm.SetVolume(0.5f);
                audio.Channels.General.Bgm.SetPitch(1.2f);

                static async Task AssertThrowsOutOfRangeAsync(Func<Task> action)
                {
                    try
                    {
                        await action();
                        Assert.Fail("Expected ArgumentOutOfRangeException was not thrown.");
                    }
                    catch (ArgumentOutOfRangeException) { }
                }

                await AssertThrowsOutOfRangeAsync(() => hub.SetValueAsync("audio.General.Bgm.volume", double.NaN));
                await AssertThrowsOutOfRangeAsync(() =>
                    hub.SetValueAsync("audio.General.Bgm.volume", double.PositiveInfinity)
                );
                await AssertThrowsOutOfRangeAsync(() => hub.SetValueAsync("audio.General.Bgm.pitch", double.NaN));
                await AssertThrowsOutOfRangeAsync(() =>
                    hub.SetValueAsync("audio.General.Bgm.pitch", double.NegativeInfinity)
                );
                Assert.That((await hub.SetValueAsync("audio.General.Bgm.pitch", 0.0)).IsSuccess, Is.False);
                Assert.That((await hub.SetValueAsync("audio.General.Bgm.pitch", 10.0)).IsSuccess, Is.False);

                Assert.That(audio.Channels.General.Bgm.Volume, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(audio.Channels.General.Bgm.Pitch, Is.EqualTo(1.2f).Within(Delta));

                Assert.That(
                    (await hub.SetValueAsync("audio.General.Bgm.pitch", AudioDebugExtensions.MinPitch)).IsSuccess,
                    Is.True
                );
                Assert.That(
                    audio.Channels.General.Bgm.Pitch,
                    Is.EqualTo((float)AudioDebugExtensions.MinPitch).Within(Delta)
                );

                Assert.That(
                    (await hub.SetValueAsync("audio.General.Bgm.pitch", AudioDebugExtensions.MaxPitch)).IsSuccess,
                    Is.True
                );
                Assert.That(
                    audio.Channels.General.Bgm.Pitch,
                    Is.EqualTo((float)AudioDebugExtensions.MaxPitch).Within(Delta)
                );
            }
        }
    }
}
