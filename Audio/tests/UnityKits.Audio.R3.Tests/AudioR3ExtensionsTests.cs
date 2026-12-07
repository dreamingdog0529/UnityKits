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

    private sealed class StubBackend : IAudioPlaybackBackend
    {
        public void AttachChannels(IReadOnlyList<AudioChannel> channels) { }

        public ValueTask PlayAsync(AudioDefinition definition, CancellationToken cancellationToken = default)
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
            return default;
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
