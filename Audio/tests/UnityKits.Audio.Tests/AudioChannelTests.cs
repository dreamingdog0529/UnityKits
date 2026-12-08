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
    private static readonly float[] _expectedSingleHalfVolume = [0.5f];
    private static readonly float[] _expectedSingleDoublePitch = [2f];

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

    [Test]
    public void DirectChangeEvents_ObserveUpdatedEffectiveState()
    {
        var root = new SampleAudioChannels();
        float? observedEffectiveVolume = null;
        float? observedEffectivePitch = null;
        bool? observedEffectiveMuted = null;
        bool? observedEffectivePaused = null;

        root.Bgm.VolumeChanged += _ => observedEffectiveVolume = root.Bgm.EffectiveVolume;
        root.Bgm.PitchChanged += _ => observedEffectivePitch = root.Bgm.EffectivePitch;
        root.Bgm.IsMutedChanged += _ => observedEffectiveMuted = root.Bgm.IsEffectivelyMuted;
        root.Bgm.IsPausedChanged += _ => observedEffectivePaused = root.Bgm.IsEffectivelyPaused;

        root.Bgm.SetVolume(0.4f);
        root.Bgm.SetPitch(1.5f);
        root.Bgm.Mute();
        root.Bgm.Pause();

        Assert.That(observedEffectiveVolume, Is.EqualTo(0.4f).Within(Delta));
        Assert.That(observedEffectivePitch, Is.EqualTo(1.5f).Within(Delta));
        Assert.That(observedEffectiveMuted, Is.True);
        Assert.That(observedEffectivePaused, Is.True);
    }

    [Test]
    public void ReentrantVolumeChange_InEventHandler_KeepsParentAndChildConsistent()
    {
        var root = new SampleAudioChannels();
        var triggered = false;
        root.Bgm.EffectiveVolumeChanged += v =>
        {
            if (!triggered && v == 0.5f)
            {
                triggered = true;
                root.Bgm.SetVolume(0.2f);
            }
        };

        root.Bgm.SetVolume(0.5f);

        Assert.That(root.Bgm.Volume, Is.EqualTo(0.2f).Within(Delta));
        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(0.2f).Within(Delta));
        Assert.That(root.Bgm.Battle.EffectiveVolume, Is.EqualTo(0.2f).Within(Delta));
    }

    [Test]
    public void ReentrantPitchChange_InVolumeChanged_StillFiresEffectiveVolumeChanged()
    {
        var root = new SampleAudioChannels();
        var effectiveVolumes = new List<float>();
        var effectivePitches = new List<float>();

        root.Bgm.VolumeChanged += _ => root.Bgm.SetPitch(2f);
        root.Bgm.EffectiveVolumeChanged += v => effectiveVolumes.Add(v);
        root.Bgm.EffectivePitchChanged += p => effectivePitches.Add(p);

        root.Bgm.SetVolume(0.5f);

        Assert.That(effectiveVolumes, Is.EqualTo(_expectedSingleHalfVolume));
        Assert.That(effectivePitches, Is.EqualTo(_expectedSingleDoublePitch));
        Assert.That(root.Bgm.Battle.EffectiveVolume, Is.EqualTo(0.5f).Within(Delta));
        Assert.That(root.Bgm.Battle.EffectivePitch, Is.EqualTo(2f).Within(Delta));
    }

    [Test]
    public void EffectivePitch_ClampsOverflowAndUnderflowToFinitePositive()
    {
        var root = new SampleAudioChannels();
        root.SetPitch(float.MaxValue);
        root.Bgm.SetPitch(2f);

        Assert.That(float.IsFinite(root.Bgm.EffectivePitch), Is.True);
        Assert.That(root.Bgm.EffectivePitch, Is.EqualTo(float.MaxValue));

        root.SetPitch(float.Epsilon);
        root.Bgm.SetPitch(0.1f);
        Assert.That(root.Bgm.EffectivePitch, Is.GreaterThan(0f));
    }

    [Test]
    public void Reset_PreservesActiveScopesAndResetsExplicitState()
    {
        var root = new SampleAudioChannels();
        root.Bgm.SetVolume(0.5f);
        root.Bgm.SetPitch(1.5f);
        root.Bgm.Mute();
        root.Bgm.Pause();

        using var muteScope = root.Bgm.MuteScope();
        using var pauseScope = root.Bgm.PauseScope();
        using var volumeScope = root.Bgm.VolumeScope(0.5f);

        root.Bgm.Reset();

        Assert.That(root.Bgm.Volume, Is.EqualTo(1f));
        Assert.That(root.Bgm.Pitch, Is.EqualTo(1f));
        Assert.That(root.Bgm.IsMuted, Is.True);
        Assert.That(root.Bgm.IsPaused, Is.True);
        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(0f));

        muteScope.Dispose();
        pauseScope.Dispose();
        Assert.That(root.Bgm.IsMuted, Is.False);
        Assert.That(root.Bgm.IsPaused, Is.False);
        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(0.5f).Within(Delta));
    }

    [Test]
    public void VolumeScope_OutOfOrderDisposeAndInfinityRejection()
    {
        var root = new SampleAudioChannels();
        var s1 = root.Bgm.VolumeScope(0.5f);
        var s2 = root.Bgm.VolumeScope(0.4f);

        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(0.2f).Within(Delta));

        s1.Dispose();
        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(0.4f).Within(Delta));

        s2.Dispose();
        Assert.That(root.Bgm.EffectiveVolume, Is.EqualTo(1f).Within(Delta));

        Assert.Throws<ArgumentOutOfRangeException>(() => root.Bgm.VolumeScope(float.PositiveInfinity));
    }

    [Test]
    public void DisposedChannel_OperationsAreSafeNoOps()
    {
        var root = new SampleAudioChannels();
        root.Bgm.DisposeInternal();

        Assert.DoesNotThrow(() => root.Bgm.SetVolume(0.3f));
        Assert.DoesNotThrow(() => root.Bgm.SetPitch(1.5f));
        Assert.DoesNotThrow(() => root.Bgm.Mute());
        Assert.DoesNotThrow(() => root.Bgm.Pause());
        Assert.DoesNotThrow(() => root.Bgm.Reset());
        using (root.Bgm.MuteScope())
        using (root.Bgm.PauseScope())
        using (root.Bgm.VolumeScope(0.5f))
        {
            Assert.That(root.Bgm.Volume, Is.EqualTo(1f));
            Assert.That(root.Bgm.IsMuted, Is.False);
            Assert.That(root.Bgm.IsPaused, Is.False);
        }
    }
}
