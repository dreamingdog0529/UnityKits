using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.Audio.Tests;

[AudioChannels]
public sealed partial class SampleAudioChannels
{
    public sealed partial class BgmChannel
    {
        public sealed partial class BattleChannel { }
    }

    public sealed partial class SeChannel { }
}

public sealed class AudioChannelTests
{
    private const float Delta = 0.0001f;
    private static readonly float[] _expectedEffectiveVolumes = [0.5f, 0f, 1f];
    private static readonly bool[] _expectedBoolToggle = [true, false];
    private static readonly float[] _expectedEffectivePitches = [1.25f, 1f];

    [Test]
    public void Defaults_AreInitializedCorrectly()
    {
        var root = new SampleAudioChannels();

        Assert.That(root.Name, Is.EqualTo(string.Empty));
        Assert.That(root.Path, Is.EqualTo(string.Empty));
        Assert.That(root.Bgm.Path, Is.EqualTo("Bgm"));
        Assert.That(root.Bgm.Battle.Path, Is.EqualTo("Bgm.Battle"));
        Assert.That(root.Bgm.Volume, Is.EqualTo(1f));
        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(1f));
        Assert.That(root.Bgm.IsMuted, Is.False);
        Assert.That(root.Bgm.IsEffectivelyMuted, Is.False);
        Assert.That(root.Bgm.IsPaused, Is.False);
        Assert.That(root.Bgm.IsEffectivelyPaused, Is.False);
        Assert.That(root.Bgm.Pitch, Is.EqualTo(1f));
        Assert.That(root.Bgm.EffectivePitch, Is.EqualTo(1f));
        Assert.That(root.Bgm.IsPlaying, Is.False);
        Assert.That(root.Bgm.CurrentAddress, Is.Null);
    }

    [Test]
    public void ChannelControls_UpdateVolumeMutedPausedPitchAndPropagate()
    {
        var root = new SampleAudioChannels();

        root.Bgm.SetVolume(0.5f);
        root.Bgm.SetPitch(1.5f);
        root.Bgm.SetPaused(true);
        Assert.That(root.Bgm.Battle.EffectiveVolume, Is.EqualTo(0.5f).Within(Delta));
        Assert.That(root.Bgm.Battle.EffectivePitch, Is.EqualTo(1.5f).Within(Delta));
        Assert.That(root.Bgm.Battle.IsEffectivelyPaused, Is.True);

        root.Bgm.Battle.SetVolume(0.5f);
        root.Bgm.Battle.SetPitch(2f);
        Assert.That(root.Bgm.Battle.EffectiveVolume, Is.EqualTo(0.25f).Within(Delta));
        Assert.That(root.Bgm.Battle.EffectivePitch, Is.EqualTo(3f).Within(Delta));

        root.Bgm.Mute();
        Assert.That(root.Bgm.Battle.IsEffectivelyMuted, Is.True);
        Assert.That(root.Bgm.Battle.EffectiveVolume, Is.EqualTo(0f));

        root.Bgm.Unmute();
        root.Bgm.Resume();
        Assert.That(root.Bgm.Battle.IsEffectivelyMuted, Is.False);
        Assert.That(root.Bgm.Battle.IsEffectivelyPaused, Is.False);
        Assert.That(root.Bgm.Battle.EffectiveVolume, Is.EqualTo(0.25f).Within(Delta));
    }

    [Test]
    public void Volume_ClampsOutOfRangeAndRejectsNonFinite()
    {
        var root = new SampleAudioChannels();

        root.Bgm.SetVolume(-0.5f);
        Assert.That(root.Bgm.Volume, Is.EqualTo(0f));

        root.Bgm.SetVolume(2.5f);
        Assert.That(root.Bgm.Volume, Is.EqualTo(1f));

        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.SetVolume(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.SetVolume(float.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.SetVolume(float.NegativeInfinity));
    }

    [Test]
    public void Pitch_RejectsZeroNegativeAndNonFinite()
    {
        var root = new SampleAudioChannels();

        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.SetPitch(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.SetPitch(-1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.SetPitch(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.SetPitch(float.PositiveInfinity));
    }

    [Test]
    public void MuteScope_CoexistsWithExplicitMuteAndIsIdempotent()
    {
        var root = new SampleAudioChannels();
        var s1 = root.Bgm.MuteScope();
        var s2 = root.Bgm.MuteScope();

        Assert.That(root.Bgm.IsMuted, Is.True);
        Assert.That(root.Bgm.Battle.IsEffectivelyMuted, Is.True);

        root.Bgm.Unmute();
        Assert.That(root.Bgm.IsMuted, Is.True);

        s1.Dispose();
        s1.Dispose();
        Assert.That(root.Bgm.IsMuted, Is.True);

        s2.Dispose();
        Assert.That(root.Bgm.IsMuted, Is.False);
        Assert.That(root.Bgm.Battle.IsEffectivelyMuted, Is.False);
    }

    [Test]
    public void PauseScope_CoexistsWithExplicitPauseAndPropagates()
    {
        var root = new SampleAudioChannels();
        root.Bgm.Pause();
        using (root.Bgm.PauseScope())
        {
            root.Bgm.Resume();
            Assert.That(root.Bgm.IsPaused, Is.True);
            Assert.That(root.Bgm.Battle.IsEffectivelyPaused, Is.True);
        }

        Assert.That(root.Bgm.IsPaused, Is.False);
        Assert.That(root.Bgm.Battle.IsEffectivelyPaused, Is.False);
    }

    [Test]
    public void VolumeScope_StacksAndRestoresWithoutFloatDrift()
    {
        var root = new SampleAudioChannels();
        root.Bgm.SetVolume(0.8f);

        var duck = root.Bgm.VolumeScope(0.25f);
        var zero = root.Bgm.VolumeScope(0f);

        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(0f));
        Assert.That(root.Bgm.Battle.EffectiveVolume, Is.EqualTo(0f));

        zero.Dispose();
        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(0.2f).Within(Delta));

        duck.Dispose();
        duck.Dispose();
        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(0.8f).Within(Delta));
        Assert.That(root.Bgm.Battle.EffectiveVolume, Is.EqualTo(0.8f).Within(Delta));

        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.VolumeScope(-0.1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.VolumeScope(float.NaN));
    }

    [Test]
    public void Events_FireOnlyOnActualChange()
    {
        var root = new SampleAudioChannels();
        var effectiveVolumes = new List<float>();
        var effectiveMuted = new List<bool>();
        var effectivePaused = new List<bool>();
        var effectivePitches = new List<float>();

        root.Bgm.Battle.EffectiveVolumeChanged += v => effectiveVolumes.Add(v);
        root.Bgm.Battle.IsEffectivelyMutedChanged += v => effectiveMuted.Add(v);
        root.Bgm.Battle.IsEffectivelyPausedChanged += v => effectivePaused.Add(v);
        root.Bgm.Battle.EffectivePitchChanged += v => effectivePitches.Add(v);

        root.Bgm.SetVolume(0.5f);
        root.Bgm.SetVolume(0.5f);
        root.Bgm.Mute();
        root.Bgm.Mute();
        root.Bgm.Pause();
        root.Bgm.SetPitch(1.25f);
        root.Bgm.Reset();

        Assert.That(effectiveVolumes, Is.EqualTo(_expectedEffectiveVolumes));
        Assert.That(effectiveMuted, Is.EqualTo(_expectedBoolToggle));
        Assert.That(effectivePaused, Is.EqualTo(_expectedBoolToggle));
        Assert.That(effectivePitches, Is.EqualTo(_expectedEffectivePitches));
    }
}
