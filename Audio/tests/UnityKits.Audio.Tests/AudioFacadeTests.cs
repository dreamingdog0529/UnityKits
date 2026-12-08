using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Audio.Tests;

public sealed class AudioFacadeTests
{
    [Test]
    public async Task PlayRequest_FluentChainExecutesDefinitionOnBackend()
    {
        var backend = new FakeAudioPlaybackBackend();
        using var audio = new Audio<SampleAudioChannels>(backend);

        AudioPlaybackEvent? received = null;
        audio.Channels.Bgm.Played += e => received = e;

        await audio
            .PlayExclusive(audio.Channels.Bgm, "bgm/field")
            .WithVolume(0.7f)
            .WithPitch(1.1f)
            .WithFadeIn(1f)
            .WithFadeOut(0.5f)
            .Loop()
            .StartAsync();

        Assert.That(backend.PlayedDefinitions.Count, Is.EqualTo(1));
        var def = backend.PlayedDefinitions[0];
        Assert.That(def.Channel, Is.SameAs(audio.Channels.Bgm));
        Assert.That(def.Address, Is.EqualTo("bgm/field"));
        Assert.That(def.Mode, Is.EqualTo(AudioPlaybackMode.Exclusive));
        Assert.That(def.Volume, Is.EqualTo(0.7f));
        Assert.That(def.Pitch, Is.EqualTo(1.1f));
        Assert.That(def.Loop, Is.True);
        Assert.That(audio.Channels.Bgm.IsPlaying, Is.True);
        Assert.That(audio.Channels.Bgm.CurrentAddress, Is.EqualTo("bgm/field"));
        Assert.That(received.HasValue, Is.True);
        Assert.That(received!.Value.Address, Is.EqualTo("bgm/field"));
    }

    [Test]
    public void TryFindChannel_FindsByCaseInsensitivePath()
    {
        var backend = new FakeAudioPlaybackBackend();
        using var audio = new Audio<SampleAudioChannels>(backend);

        Assert.That(audio.TryFindChannel("bgm.battle", out var ch), Is.True);
        Assert.That(ch, Is.SameAs(audio.Channels.Bgm.Battle));
        Assert.That(audio.TryFindChannel("missing", out _), Is.False);
        Assert.That(audio.TryFindChannel(string.Empty, out _), Is.False);
    }

    [Test]
    public void GlobalControls_AndStop_DelegateAndPropagate()
    {
        var backend = new FakeAudioPlaybackBackend();
        using var audio = new Audio<SampleAudioChannels>(backend);

        audio.MuteAll();
        audio.PauseAll();
        Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyMuted, Is.True);
        Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyPaused, Is.True);

        audio.UnmuteAll();
        audio.ResumeAll();
        Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyMuted, Is.False);
        Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyPaused, Is.False);

        audio.Channels.Bgm.SetVolume(0.3f);
        audio.Channels.Bgm.SetPitch(1.5f);
        audio.ResetAll();
        Assert.That(audio.Channels.Bgm.Volume, Is.EqualTo(1f));
        Assert.That(audio.Channels.Bgm.Pitch, Is.EqualTo(1f));

        audio.Channels.Bgm.Stop();
        audio.StopAll();
        Assert.That(backend.StoppedChannels, Is.EqualTo(new[] { audio.Channels.Bgm }));
        Assert.That(backend.StopAllCount, Is.EqualTo(1));
    }

    [Test]
    public void Dispose_DisposesBackendAndRejectsFurtherPlay()
    {
        var backend = new FakeAudioPlaybackBackend();
        var audio = new Audio<SampleAudioChannels>(backend);

        audio.Dispose();
        audio.Dispose();

        Assert.That(audio.IsDisposed, Is.True);
        Assert.That(backend.DisposedCount, Is.EqualTo(1));
        Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await audio.Play(audio.Channels.Se, "se/hit").StartAsync()
        );
        Assert.DoesNotThrow(() => audio.Stop(audio.Channels.Se));
        Assert.DoesNotThrow(() => audio.StopAll());
        Assert.Throws<ArgumentNullException>(() => audio.Stop(null!));
    }

    [Test]
    public void Constructor_WhenAttachChannelsThrows_DetachesBackendFromChannels()
    {
        var backend = new ThrowingAttachBackend();

        Assert.Throws<InvalidOperationException>(() => _ = new Audio<SampleAudioChannels>(backend));
        Assert.That(backend.CapturedChannels, Is.Not.Null);
        Assert.DoesNotThrow(() => backend.CapturedChannels![0].Stop());
    }

    [Test]
    public void GlobalScopes_AndNullTryFindChannel_BehaveCorrectly()
    {
        var backend = new FakeAudioPlaybackBackend();
        using var audio = new Audio<SampleAudioChannels>(backend);

        Assert.That(audio.TryFindChannel(null, out _), Is.False);
        Assert.ThrowsAsync<ArgumentNullException>(async () => await audio.PlayAsync(null!));

        using (audio.MuteAllScope())
        using (audio.PauseAllScope())
        {
            Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyMuted, Is.True);
            Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyPaused, Is.True);
        }

        Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyMuted, Is.False);
        Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyPaused, Is.False);
    }

    private sealed class ThrowingAttachBackend : IAudioPlaybackBackend
    {
        public IReadOnlyList<AudioChannel>? CapturedChannels { get; private set; }

        public void AttachChannels(IReadOnlyList<AudioChannel> channels)
        {
            CapturedChannels = channels;
            throw new InvalidOperationException("Attach failed.");
        }

        public ValueTask PlayAsync(AudioDefinition definition, CancellationToken cancellationToken = default) =>
            default;

        public void Stop(AudioChannel channel) =>
            throw new AssertionException("Detached channel should not call Stop.");

        public void StopAll() { }

        public void OnChannelEffectiveStateChanged(AudioChannel channel) { }

        public void Dispose() { }
    }

    private sealed class FakeAudioPlaybackBackend : IAudioPlaybackBackend
    {
        public List<AudioDefinition> PlayedDefinitions { get; } = new();
        public List<AudioChannel> StoppedChannels { get; } = new();
        public int StopAllCount { get; private set; }
        public int DisposedCount { get; private set; }

        public void AttachChannels(IReadOnlyList<AudioChannel> channels) { }

        public ValueTask PlayAsync(AudioDefinition definition, CancellationToken cancellationToken = default)
        {
            PlayedDefinitions.Add(definition);
            definition.Channel.SetPlaying(true);
            if (definition.Mode == AudioPlaybackMode.Exclusive)
            {
                definition.Channel.SetCurrentAddress(definition.Address);
            }

            definition.Channel.NotifyPlayed(
                new AudioPlaybackEvent(
                    definition.Channel,
                    definition.Address,
                    definition.Mode,
                    definition.Volume,
                    definition.Pitch,
                    definition.Loop
                )
            );
            return default;
        }

        public void Stop(AudioChannel channel)
        {
            StoppedChannels.Add(channel);
            channel.SetCurrentAddress(null);
            channel.SetPlaying(false);
            channel.NotifyStopped();
        }

        public void StopAll() => StopAllCount++;

        public void OnChannelEffectiveStateChanged(AudioChannel channel) { }

        public void Dispose() => DisposedCount++;
    }
}
