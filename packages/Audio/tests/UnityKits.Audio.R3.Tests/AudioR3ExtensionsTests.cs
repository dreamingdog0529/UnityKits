using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.Audio.R3.Tests;

[AudioChannels]
public sealed partial class R3SampleChannels
{
    public sealed partial class BgmChannel { }
}

public sealed class AudioR3ExtensionsTests
{
    private static readonly float[] _expectedVolumeReplay = [0.5f, 0.8f];
    private static readonly float[] _expectedEffectiveVolumeEvents = [0.5f, 0f];
    private static readonly bool[] _expectedSingleTrue = [true];
    private static readonly float[] _expectedSinglePitch = [1.5f];
    private static readonly bool[] _expectedPlayingSequence = [false, true, false];
    private static readonly string[] _expectedPlayedAddresses = ["bgm/theme"];
    private static readonly float[] _expectedReplayMutation = [1f, 0.25f];
    private static readonly float[] _expectedSingleFullVolume = [1f];
    private static readonly float[] _expectedPitchSequence = [1f, 1.5f];
    private static readonly bool[] _expectedFalseThenTrue = [false, true];

    [Test]
    public void ObserveVolume_ReplaysCurrentAndUnsubscribesOnDispose()
    {
        var channels = new R3SampleChannels();
        channels.Bgm.SetVolume(0.5f);

        var values = new List<float>();
        var sub = channels.Bgm.ObserveVolume().Subscribe(v => values.Add(v));
        channels.Bgm.SetVolume(0.8f);
        sub.Dispose();
        channels.Bgm.SetVolume(0.2f);

        Assert.That(values, Is.EqualTo(_expectedVolumeReplay));
    }

    [Test]
    public void ObserveEffectiveState_WithoutReplay_EmitsOnlyChanges()
    {
        var channels = new R3SampleChannels();
        var volumes = new List<float>();
        var muted = new List<bool>();
        var paused = new List<bool>();
        var pitches = new List<float>();

        using var d1 = channels.Bgm.ObserveEffectiveVolume(replayCurrent: false).Subscribe(v => volumes.Add(v));
        using var d2 = channels.Bgm.ObserveIsEffectivelyMuted(replayCurrent: false).Subscribe(v => muted.Add(v));
        using var d3 = channels.Bgm.ObserveIsEffectivelyPaused(replayCurrent: false).Subscribe(v => paused.Add(v));
        using var d4 = channels.Bgm.ObserveEffectivePitch(replayCurrent: false).Subscribe(v => pitches.Add(v));

        Assert.That(volumes, Is.Empty);

        channels.SetVolume(0.5f);
        channels.Mute();
        channels.Pause();
        channels.SetPitch(1.5f);

        Assert.That(volumes, Is.EqualTo(_expectedEffectiveVolumeEvents));
        Assert.That(muted, Is.EqualTo(_expectedSingleTrue));
        Assert.That(paused, Is.EqualTo(_expectedSingleTrue));
        Assert.That(pitches, Is.EqualTo(_expectedSinglePitch));
    }

    [Test]
    public async Task ObservePlaybackEvents_TracksPlayingAddressPlayedAndStopped()
    {
        using var audio = new Audio<R3SampleChannels>(new StubBackend());
        var playing = new List<bool>();
        var addresses = new List<string?>();
        var played = new List<string>();
        var stoppedCount = 0;

        using var d1 = audio.Channels.Bgm.ObserveIsPlaying().Subscribe(v => playing.Add(v));
        using var d2 = audio.Channels.Bgm.ObserveCurrentAddress().Subscribe(v => addresses.Add(v));
        using var d3 = audio.Channels.Bgm.ObservePlayed().Subscribe(e => played.Add(e.Address));
        using var d4 = audio.Channels.Bgm.ObserveStopped().Subscribe(_ => stoppedCount++);

        await audio.PlayExclusive(audio.Channels.Bgm, "bgm/theme").StartAsync();
        audio.Stop(audio.Channels.Bgm);

        Assert.That(playing, Is.EqualTo(_expectedPlayingSequence));
        Assert.That(addresses, Is.EqualTo(new[] { null, "bgm/theme", null }));
        Assert.That(played, Is.EqualTo(_expectedPlayedAddresses));
        Assert.That(stoppedCount, Is.EqualTo(1));
    }

    [Test]
    public void ObserveState_DuringReplayCallbackMutation_DeliversSynchronousChangeInOrder()
    {
        var channels = new R3SampleChannels();
        var received = new List<float>();

        using var sub = channels
            .Bgm.ObserveVolume(replayCurrent: true)
            .Subscribe(v =>
            {
                received.Add(v);
                if (received.Count == 1)
                {
                    channels.Bgm.SetVolume(0.25f);
                }
            });

        Assert.That(received, Is.EqualTo(_expectedReplayMutation));
    }

    [Test]
    public void ObserveState_TakeOne_DisposesSubscriptionImmediatelyAfterReplay()
    {
        var channels = new R3SampleChannels();
        var received = new List<float>();

        using var sub = channels.Bgm.ObserveVolume(replayCurrent: true).Take(1).Subscribe(v => received.Add(v));
        channels.Bgm.SetVolume(0.5f);

        Assert.That(received, Is.EqualTo(_expectedSingleFullVolume));
    }

    [Test]
    public void ObserveDirectProperties_AndDoubleDispose_WorkCorrectly()
    {
        var channels = new R3SampleChannels();
        var pitches = new List<float>();
        var muted = new List<bool>();
        var paused = new List<bool>();

        var d1 = channels.Bgm.ObservePitch().Subscribe(v => pitches.Add(v));
        var d2 = channels.Bgm.ObserveIsMuted().Subscribe(v => muted.Add(v));
        var d3 = channels.Bgm.ObserveIsPaused().Subscribe(v => paused.Add(v));

        channels.Bgm.SetPitch(1.5f);
        channels.Bgm.Mute();
        channels.Bgm.Pause();

        d1.Dispose();
        d1.Dispose();
        d2.Dispose();
        d3.Dispose();

        channels.Bgm.SetPitch(2f);
        channels.Bgm.Unmute();
        channels.Bgm.Resume();

        Assert.That(pitches, Is.EqualTo(_expectedPitchSequence));
        Assert.That(muted, Is.EqualTo(_expectedFalseThenTrue));
        Assert.That(paused, Is.EqualTo(_expectedFalseThenTrue));
    }

    [Test]
    public void AllExtensionMethods_RejectNullChannel()
    {
        AudioChannel nullChannel = null!;

        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveVolume());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveEffectiveVolume());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveIsMuted());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveIsEffectivelyMuted());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveIsPaused());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveIsEffectivelyPaused());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObservePitch());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveEffectivePitch());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveIsPlaying());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveCurrentAddress());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObservePlayed());
        Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveStopped());
    }

    private sealed class StubBackend : IAudioPlaybackBackend
    {
        public void AttachChannels(IReadOnlyList<AudioChannel> channels) { }

        public ValueTask<AudioPlaybackHandle> PlayAsync(
            AudioDefinition definition,
            CancellationToken cancellationToken = default
        )
        {
            definition.Channel.SetCurrentAddress(definition.Address);
            definition.Channel.SetPlaying(true);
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
            return new(AudioPlaybackHandle.Invalid);
        }

        public void Stop(AudioChannel channel)
        {
            channel.SetCurrentAddress(null);
            channel.SetPlaying(false);
            channel.NotifyStopped();
        }

        public void StopAll() { }

        public void OnChannelEffectiveStateChanged(AudioChannel channel) { }

        public void Dispose() { }
    }
}
