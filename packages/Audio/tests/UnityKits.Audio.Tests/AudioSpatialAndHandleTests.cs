using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Audio.Tests;

public sealed class AudioSpatialAndHandleTests
{
    [Test]
    public void AudioPosition_RejectsNonFiniteCoordinates()
    {
        float[] invalidValues = [float.NaN, float.PositiveInfinity, float.NegativeInfinity];

        foreach (var invalid in invalidValues)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioPosition(invalid, 0f, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioPosition(0f, invalid, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioPosition(0f, 0f, invalid));
        }
    }

    [Test]
    public void AudioPosition_NormalizesNegativeZeroAndSupportsDistanceAndEquality()
    {
        var negZero = new AudioPosition(-0f, -0f, -0f);
        var zero = AudioPosition.Zero;

        Assert.That(BitConverter.SingleToInt32Bits(negZero.X), Is.EqualTo(BitConverter.SingleToInt32Bits(0f)));
        Assert.That(BitConverter.SingleToInt32Bits(negZero.Y), Is.EqualTo(BitConverter.SingleToInt32Bits(0f)));
        Assert.That(BitConverter.SingleToInt32Bits(negZero.Z), Is.EqualTo(BitConverter.SingleToInt32Bits(0f)));
        Assert.That(negZero, Is.EqualTo(zero));
        Assert.That(negZero == zero, Is.True);
        Assert.That(negZero != zero, Is.False);
        Assert.That(negZero.Equals((object)zero), Is.True);
        Assert.That(negZero.GetHashCode(), Is.EqualTo(zero.GetHashCode()));

        var a = new AudioPosition(1f, 2f, 3f);
        var b = new AudioPosition(4f, 6f, 3f);
        var c = new AudioPosition(1f, 2f, 3f);

        Assert.That(a.DistanceSquaredTo(a), Is.EqualTo(0f));
        Assert.That(a.DistanceSquaredTo(b), Is.EqualTo(25f));
        Assert.That(b.DistanceSquaredTo(a), Is.EqualTo(25f));
        Assert.That(zero.DistanceSquaredTo(new AudioPosition(1f, 2f, 2f)), Is.EqualTo(9f));

        Assert.That(a == c, Is.True);
        Assert.That(a != b, Is.True);
        Assert.That(a.Equals((object)"not a position"), Is.False);
        Assert.That(a.GetHashCode(), Is.EqualTo(c.GetHashCode()));
        Assert.That(a.ToString(), Is.EqualTo("(1, 2, 3)"));
    }

    [Test]
    public void AudioSpatialSettings_ParameterlessConstructor_MatchesTwoDimensionalDefaults()
    {
        var settings = new AudioSpatialSettings();

        Assert.That(settings.SpatialBlend, Is.EqualTo(0f));
        Assert.That(settings.MinDistance, Is.EqualTo(AudioSpatialSettings.DefaultMinDistance));
        Assert.That(settings.MaxDistance, Is.EqualTo(AudioSpatialSettings.DefaultMaxDistance));
        Assert.That(settings.DopplerLevel, Is.EqualTo(AudioSpatialSettings.DefaultDopplerLevel));
        Assert.That(settings.Spread, Is.EqualTo(AudioSpatialSettings.DefaultSpread));
        Assert.That(settings.RolloffMode, Is.EqualTo(AudioRolloffMode.Logarithmic));
        Assert.That(settings.IsThreeDimensional, Is.False);
        Assert.That(settings, Is.EqualTo(AudioSpatialSettings.TwoDimensional));
        Assert.That(settings == AudioSpatialSettings.TwoDimensional, Is.True);
        Assert.That(settings.GetHashCode(), Is.EqualTo(AudioSpatialSettings.TwoDimensional.GetHashCode()));
    }

    [Test]
    public void AudioSpatialSettings_Equality_DetectsSinglePropertyDifferences()
    {
        var baseline = new AudioSpatialSettings(
            spatialBlend: 0.75f,
            minDistance: 2f,
            maxDistance: 100f,
            dopplerLevel: 1.5f,
            spread: 45f,
            rolloffMode: AudioRolloffMode.Logarithmic
        );

        AudioSpatialSettings[] differing =
        [
            baseline.WithSpatialBlend(0.5f),
            baseline.WithDistance(3f, baseline.MaxDistance),
            baseline.WithDistance(baseline.MinDistance, 200f),
            baseline.WithDopplerLevel(2.5f),
            baseline.WithSpread(90f),
            baseline.WithRolloffMode(AudioRolloffMode.Linear),
        ];

        foreach (var candidate in differing)
        {
            Assert.That(baseline, Is.Not.EqualTo(candidate));
            Assert.That(baseline == candidate, Is.False);
            Assert.That(baseline != candidate, Is.True);
        }
    }

    [Test]
    public void AudioSpatialSettings_PresetsAndWithMethods_WorkAsExpected()
    {
        var twoD = AudioSpatialSettings.TwoDimensional;
        Assert.That(twoD.SpatialBlend, Is.EqualTo(0f));
        Assert.That(twoD.MinDistance, Is.EqualTo(AudioSpatialSettings.DefaultMinDistance));
        Assert.That(twoD.MaxDistance, Is.EqualTo(AudioSpatialSettings.DefaultMaxDistance));
        Assert.That(twoD.DopplerLevel, Is.EqualTo(AudioSpatialSettings.DefaultDopplerLevel));
        Assert.That(twoD.Spread, Is.EqualTo(AudioSpatialSettings.DefaultSpread));
        Assert.That(twoD.RolloffMode, Is.EqualTo(AudioRolloffMode.Logarithmic));
        Assert.That(twoD.IsThreeDimensional, Is.False);

        var threeD = AudioSpatialSettings.ThreeDimensional;
        Assert.That(threeD.SpatialBlend, Is.EqualTo(1f));
        Assert.That(threeD.MinDistance, Is.EqualTo(AudioSpatialSettings.DefaultMinDistance));
        Assert.That(threeD.MaxDistance, Is.EqualTo(AudioSpatialSettings.DefaultMaxDistance));
        Assert.That(threeD.DopplerLevel, Is.EqualTo(AudioSpatialSettings.DefaultDopplerLevel));
        Assert.That(threeD.Spread, Is.EqualTo(AudioSpatialSettings.DefaultSpread));
        Assert.That(threeD.RolloffMode, Is.EqualTo(AudioRolloffMode.Logarithmic));
        Assert.That(threeD.IsThreeDimensional, Is.True);

        var modified = twoD.WithSpatialBlend(0.5f)
            .WithDistance(2f, 100f)
            .WithDopplerLevel(2.5f)
            .WithSpread(180f)
            .WithRolloffMode(AudioRolloffMode.Linear);

        Assert.That(modified.SpatialBlend, Is.EqualTo(0.5f));
        Assert.That(modified.IsThreeDimensional, Is.True);
        Assert.That(modified.MinDistance, Is.EqualTo(2f));
        Assert.That(modified.MaxDistance, Is.EqualTo(100f));
        Assert.That(modified.DopplerLevel, Is.EqualTo(2.5f));
        Assert.That(modified.Spread, Is.EqualTo(180f));
        Assert.That(modified.RolloffMode, Is.EqualTo(AudioRolloffMode.Linear));

        var equivalent = new AudioSpatialSettings(
            spatialBlend: 0.5f,
            minDistance: 2f,
            maxDistance: 100f,
            dopplerLevel: 2.5f,
            spread: 180f,
            rolloffMode: AudioRolloffMode.Linear
        );

        Assert.That(modified == equivalent, Is.True);
        Assert.That(modified != threeD, Is.True);
        Assert.That(modified.Equals((object)equivalent), Is.True);
        Assert.That(modified.Equals((object)"other"), Is.False);
        Assert.That(modified.GetHashCode(), Is.EqualTo(equivalent.GetHashCode()));
    }

    [Test]
    public void AudioSpatialSettings_ValidatesBoundariesAndNormalizesNegativeZero()
    {
        var minBounds = new AudioSpatialSettings(
            spatialBlend: -0f,
            minDistance: -0f,
            maxDistance: -0f,
            dopplerLevel: -0f,
            spread: -0f,
            rolloffMode: AudioRolloffMode.Logarithmic
        );
        var posZeroBounds = new AudioSpatialSettings(
            spatialBlend: 0f,
            minDistance: 0f,
            maxDistance: 0f,
            dopplerLevel: 0f,
            spread: 0f,
            rolloffMode: AudioRolloffMode.Logarithmic
        );

        Assert.That(
            BitConverter.SingleToInt32Bits(minBounds.SpatialBlend),
            Is.EqualTo(BitConverter.SingleToInt32Bits(0f))
        );
        Assert.That(
            BitConverter.SingleToInt32Bits(minBounds.MinDistance),
            Is.EqualTo(BitConverter.SingleToInt32Bits(0f))
        );
        Assert.That(
            BitConverter.SingleToInt32Bits(minBounds.MaxDistance),
            Is.EqualTo(BitConverter.SingleToInt32Bits(0f))
        );
        Assert.That(
            BitConverter.SingleToInt32Bits(minBounds.DopplerLevel),
            Is.EqualTo(BitConverter.SingleToInt32Bits(0f))
        );
        Assert.That(BitConverter.SingleToInt32Bits(minBounds.Spread), Is.EqualTo(BitConverter.SingleToInt32Bits(0f)));
        Assert.That(minBounds, Is.EqualTo(posZeroBounds));
        Assert.That(minBounds.GetHashCode(), Is.EqualTo(posZeroBounds.GetHashCode()));

        var maxBounds = new AudioSpatialSettings(
            spatialBlend: 1f,
            minDistance: 10f,
            maxDistance: 10f,
            dopplerLevel: 5f,
            spread: 360f,
            rolloffMode: AudioRolloffMode.Linear
        );
        Assert.That(maxBounds.SpatialBlend, Is.EqualTo(1f));
        Assert.That(maxBounds.MinDistance, Is.EqualTo(10f));
        Assert.That(maxBounds.MaxDistance, Is.EqualTo(10f));
        Assert.That(maxBounds.DopplerLevel, Is.EqualTo(5f));
        Assert.That(maxBounds.Spread, Is.EqualTo(360f));

        // SpatialBlend out of [0, 1] or NaN/Infinity
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(spatialBlend: -0.01f));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(spatialBlend: 1.01f));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(spatialBlend: float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(spatialBlend: float.PositiveInfinity)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(spatialBlend: float.NegativeInfinity)
        );

        // MinDistance < 0 or non-finite
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(minDistance: -0.1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(minDistance: float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(minDistance: float.PositiveInfinity)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(minDistance: float.NegativeInfinity)
        );

        // MaxDistance < MinDistance or non-finite
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(minDistance: 10f, maxDistance: 9.9f)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(maxDistance: float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(maxDistance: float.PositiveInfinity)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(maxDistance: float.NegativeInfinity)
        );

        // DopplerLevel out of [0, 5] or NaN/Infinity
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(dopplerLevel: -0.1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(dopplerLevel: 5.1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(dopplerLevel: float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(dopplerLevel: float.PositiveInfinity)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(dopplerLevel: float.NegativeInfinity)
        );

        // Spread out of [0, 360] or NaN/Infinity
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(spread: -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(spread: 360.1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(spread: float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(spread: float.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioSpatialSettings(spread: float.NegativeInfinity));

        // Undefined RolloffMode
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new AudioSpatialSettings(rolloffMode: (AudioRolloffMode)999)
        );

        // With* validation
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioSpatialSettings.ThreeDimensional.WithSpatialBlend(2f));
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioSpatialSettings.ThreeDimensional.WithDistance(5f, 4f));
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioSpatialSettings.ThreeDimensional.WithDistance(-1f, 10f));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AudioSpatialSettings.ThreeDimensional.WithDistance(float.NaN, 10f)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AudioSpatialSettings.ThreeDimensional.WithDistance(1f, float.NaN)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AudioSpatialSettings.ThreeDimensional.WithDistance(float.PositiveInfinity, float.PositiveInfinity)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AudioSpatialSettings.ThreeDimensional.WithDistance(1f, float.PositiveInfinity)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AudioSpatialSettings.ThreeDimensional.WithDistance(float.NegativeInfinity, 10f)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AudioSpatialSettings.ThreeDimensional.WithDistance(1f, float.NegativeInfinity)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioSpatialSettings.ThreeDimensional.WithDopplerLevel(6f));
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioSpatialSettings.ThreeDimensional.WithSpread(400f));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AudioSpatialSettings.ThreeDimensional.WithRolloffMode((AudioRolloffMode)(-1))
        );
    }

    [Test]
    public void AudioPlaybackHandle_ConstructorValidation_RejectsInvalidArguments()
    {
        var controller = new RecordingHandleController();

        Assert.Throws<ArgumentNullException>(() => _ = new AudioPlaybackHandle(null!, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioPlaybackHandle(controller, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioPlaybackHandle(controller, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new AudioPlaybackHandle(controller, 0, -5));

        var valid = new AudioPlaybackHandle(controller, 0, 1);
        Assert.That(valid.IsValid, Is.True);
    }

    [Test]
    public void AudioPlaybackHandle_InvalidAndDefault_AreSafeNoOps()
    {
        var invalid = AudioPlaybackHandle.Invalid;
        var defaultHandle = default(AudioPlaybackHandle);

        Assert.That(invalid, Is.EqualTo(defaultHandle));
        Assert.That(invalid.IsValid, Is.False);
        Assert.That(invalid.IsAlive, Is.False);
        Assert.That(defaultHandle.IsValid, Is.False);
        Assert.That(defaultHandle.IsAlive, Is.False);

        Assert.DoesNotThrow(() => invalid.Stop());
        Assert.DoesNotThrow(() => invalid.SetPosition(new AudioPosition(1f, 2f, 3f)));
        Assert.DoesNotThrow(() => defaultHandle.Stop());
        Assert.DoesNotThrow(() => defaultHandle.SetPosition(AudioPosition.Zero));
    }

    [Test]
    public void AudioPlaybackHandle_Equality_DistinguishesDifferentControllersAndIds()
    {
        var controllerA = new RecordingHandleController();
        var controllerB = new RecordingHandleController();

        var handleAId1 = new AudioPlaybackHandle(controllerA, id: 1, generation: 1);
        var handleBId1 = new AudioPlaybackHandle(controllerB, id: 1, generation: 1);
        var handleAId2 = new AudioPlaybackHandle(controllerA, id: 2, generation: 1);

        Assert.That(handleAId1, Is.Not.EqualTo(handleBId1));
        Assert.That(handleAId1 == handleBId1, Is.False);
        Assert.That(handleAId1 != handleBId1, Is.True);
        Assert.That(handleAId1.Equals((object)handleBId1), Is.False);

        Assert.That(handleAId1, Is.Not.EqualTo(handleAId2));
        Assert.That(handleAId1 == handleAId2, Is.False);
        Assert.That(handleAId1 != handleAId2, Is.True);
        Assert.That(handleAId1.Equals((object)handleAId2), Is.False);
    }

    [Test]
    public void AudioPlaybackHandle_DelegatesToControllerAndRespectsGenerationMismatch()
    {
        var controller = new RecordingHandleController();
        controller.Register(id: 3, generation: 1);

        var handleGen1 = new AudioPlaybackHandle(controller, id: 3, generation: 1);
        var handleGen1Copy = new AudioPlaybackHandle(controller, id: 3, generation: 1);

        Assert.That(handleGen1 == handleGen1Copy, Is.True);
        Assert.That(handleGen1 != AudioPlaybackHandle.Invalid, Is.True);
        Assert.That(handleGen1.Equals((object)handleGen1Copy), Is.True);
        Assert.That(handleGen1.Equals((object)"other"), Is.False);
        Assert.That(handleGen1.GetHashCode(), Is.EqualTo(handleGen1Copy.GetHashCode()));

        Assert.That(handleGen1.IsValid, Is.True);
        Assert.That(handleGen1.IsAlive, Is.True);

        var pos1 = new AudioPosition(1f, 2f, 3f);
        handleGen1.SetPosition(pos1);
        Assert.That(controller.GetPosition(3), Is.EqualTo(pos1));

        // Reuse same voice id with generation 2
        controller.Register(id: 3, generation: 2);
        var handleGen2 = new AudioPlaybackHandle(controller, id: 3, generation: 2);

        Assert.That(handleGen1, Is.Not.EqualTo(handleGen2));
        Assert.That(handleGen1.IsValid, Is.True);
        Assert.That(handleGen1.IsAlive, Is.False);
        Assert.That(handleGen2.IsAlive, Is.True);

        // Stale handle operations must not affect generation 2
        var pos2 = new AudioPosition(10f, 20f, 30f);
        handleGen2.SetPosition(pos2);
        handleGen1.SetPosition(new AudioPosition(99f, 99f, 99f));
        handleGen1.Stop();

        Assert.That(handleGen2.IsAlive, Is.True);
        Assert.That(controller.GetPosition(3), Is.EqualTo(pos2));

        // Active handle stop succeeds
        handleGen2.Stop();
        Assert.That(handleGen2.IsAlive, Is.False);
    }

    [Test]
    public async Task NullAudioBackend_WithAudioFacade_HandlesPlayStopChannelStateAndDisposeSafely()
    {
        var backend = new NullAudioBackend();
        var audio = new Audio<SampleAudioChannels>(backend);

        var handle1 = await audio.PlayAsync(AudioDefinition.Exclusive(audio.Channels.Bgm, "bgm/title"));
        var handle2 = await audio
            .PlayOverlapping(audio.Channels.Se, "se/click")
            .WithPriority(10)
            .AtPosition(new AudioPosition(1f, 2f, 3f))
            .StartAsync();

        Assert.That(handle1, Is.EqualTo(AudioPlaybackHandle.Invalid));
        Assert.That(handle1.IsValid, Is.False);
        Assert.That(handle1.IsAlive, Is.False);
        Assert.That(handle2, Is.EqualTo(AudioPlaybackHandle.Invalid));

        Assert.DoesNotThrow(() => handle1.SetPosition(AudioPosition.Zero));
        Assert.DoesNotThrow(() => handle1.Stop());
        Assert.DoesNotThrow(() => audio.Stop(audio.Channels.Bgm));
        Assert.DoesNotThrow(() => audio.Channels.Se.Stop());
        Assert.DoesNotThrow(() => audio.StopAll());

        audio.Channels.Bgm.SetVolume(0.5f);
        audio.Channels.Bgm.SetPitch(1.25f);
        Assert.That(audio.Channels.Bgm.Battle.EffectiveVolume, Is.EqualTo(0.5f));
        Assert.That(audio.Channels.Bgm.Battle.EffectivePitch, Is.EqualTo(1.25f));

        using (audio.MuteAllScope())
        using (audio.PauseAllScope())
        {
            Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyMuted, Is.True);
            Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyPaused, Is.True);
        }

        Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyMuted, Is.False);
        Assert.That(audio.Channels.Bgm.Battle.IsEffectivelyPaused, Is.False);

        audio.ResetAll();
        Assert.That(audio.Channels.Bgm.Volume, Is.EqualTo(1f));
        Assert.That(audio.Channels.Bgm.Pitch, Is.EqualTo(1f));

        audio.Dispose();
        audio.Dispose();
        Assert.That(audio.IsDisposed, Is.True);
        Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await audio.Play(audio.Channels.Se, "se/after-dispose").StartAsync()
        );
        Assert.DoesNotThrow(() => audio.Stop(audio.Channels.Se));
        Assert.DoesNotThrow(() => audio.StopAll());
    }

    private sealed class RecordingHandleController : IAudioPlaybackHandleController
    {
        private readonly Dictionary<int, (long Generation, AudioPosition Position)> _active = new();

        public void Register(int id, long generation)
        {
            _active[id] = (generation, AudioPosition.Zero);
        }

        public AudioPosition? GetPosition(int id) => _active.TryGetValue(id, out var entry) ? entry.Position : null;

        public bool IsAlive(int id, long generation) =>
            _active.TryGetValue(id, out var entry) && entry.Generation == generation;

        public void Stop(int id, long generation)
        {
            if (_active.TryGetValue(id, out var entry) && entry.Generation == generation)
            {
                _active.Remove(id);
            }
        }

        public void SetPosition(int id, long generation, AudioPosition position)
        {
            if (_active.TryGetValue(id, out var entry) && entry.Generation == generation)
            {
                _active[id] = (generation, position);
            }
        }
    }
}
