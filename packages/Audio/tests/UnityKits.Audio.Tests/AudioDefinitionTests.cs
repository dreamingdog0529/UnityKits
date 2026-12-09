using System;
using NUnit.Framework;

namespace UnityKits.Audio.Tests;

public sealed class AudioDefinitionTests
{
    [Test]
    public void FluentFactoryAndWithMethods_BuildExpectedDefinition()
    {
        var channels = new SampleAudioChannels();
        var position = new AudioPosition(1f, 2f, 3f);
        var spatial = AudioSpatialSettings.ThreeDimensional.WithDistance(2f, 100f).WithSpread(45f);
        var def = AudioDefinition
            .Exclusive(channels.Bgm, "bgm/title")
            .WithVolume(0.6f)
            .WithPitch(1.2f)
            .WithLoop()
            .WithFade(1.5f, 0.5f)
            .WithPriority(10)
            .WithPosition(position)
            .WithSpatialSettings(spatial);

        Assert.That(def.Channel, Is.SameAs(channels.Bgm));
        Assert.That(def.Address, Is.EqualTo("bgm/title"));
        Assert.That(def.Mode, Is.EqualTo(AudioPlaybackMode.Exclusive));
        Assert.That(def.Volume, Is.EqualTo(0.6f));
        Assert.That(def.Pitch, Is.EqualTo(1.2f));
        Assert.That(def.Loop, Is.True);
        Assert.That(def.FadeIn, Is.EqualTo(TimeSpan.FromSeconds(1.5)));
        Assert.That(def.FadeOut, Is.EqualTo(TimeSpan.FromSeconds(0.5)));
        Assert.That(def.Priority, Is.EqualTo(10));
        Assert.That(def.Position, Is.EqualTo(position));
        Assert.That(def.PositionSource, Is.Null);
        Assert.That(def.SpatialSettings, Is.EqualTo(spatial));
    }

    [Test]
    public void Defaults_HaveTwoDimensionalSpatialAndDefaultPriority()
    {
        var channels = new SampleAudioChannels();
        var def = AudioDefinition.Overlapping(channels.Se, "se/click");

        Assert.That(def.Priority, Is.EqualTo(AudioDefinition.DefaultPriority));
        Assert.That(def.Position, Is.Null);
        Assert.That(def.PositionSource, Is.Null);
        Assert.That(def.SpatialSettings, Is.EqualTo(AudioSpatialSettings.TwoDimensional));
        Assert.That(def.SpatialSettings.IsThreeDimensional, Is.False);
    }

    [Test]
    public void SpatialAndPositionMethods_UpgradeAndPreserveSpatialSettings()
    {
        var channels = new SampleAudioChannels();
        var source = new StubPositionSource(new AudioPosition(5f, 6f, 7f));
        var custom3D = AudioSpatialSettings.ThreeDimensional.WithDistance(3f, 80f).WithDopplerLevel(1.5f);

        var withPos = AudioDefinition.Overlapping(channels.Se, "se/step").WithPosition(new AudioPosition(1f, 0f, 2f));
        Assert.That(withPos.Position, Is.EqualTo(new AudioPosition(1f, 0f, 2f)));
        Assert.That(withPos.PositionSource, Is.Null);
        Assert.That(withPos.SpatialSettings, Is.EqualTo(AudioSpatialSettings.ThreeDimensional));

        var switchedToSource = withPos.WithSpatialSettings(custom3D).WithPositionSource(source);
        Assert.That(switchedToSource.Position, Is.Null);
        Assert.That(switchedToSource.PositionSource, Is.SameAs(source));
        Assert.That(switchedToSource.SpatialSettings, Is.EqualTo(custom3D));

        var switchedBackToPos = switchedToSource.WithPosition(new AudioPosition(9f, 8f, 7f));
        Assert.That(switchedBackToPos.Position, Is.EqualTo(new AudioPosition(9f, 8f, 7f)));
        Assert.That(switchedBackToPos.PositionSource, Is.Null);
        Assert.That(switchedBackToPos.SpatialSettings, Is.EqualTo(custom3D));

        var forced2D = switchedBackToPos.WithSpatialSettings(AudioSpatialSettings.TwoDimensional);
        Assert.That(forced2D.Position, Is.EqualTo(new AudioPosition(9f, 8f, 7f)));
        Assert.That(forced2D.SpatialSettings, Is.EqualTo(AudioSpatialSettings.TwoDimensional));

        var ctorWithPos = new AudioDefinition(
            channels.Se,
            "se/step",
            AudioPlaybackMode.Overlapping,
            position: new AudioPosition(1f, 2f, 3f)
        );
        Assert.That(ctorWithPos.SpatialSettings, Is.EqualTo(AudioSpatialSettings.ThreeDimensional));

        var ctorWithSource = new AudioDefinition(
            channels.Se,
            "se/step",
            AudioPlaybackMode.Overlapping,
            positionSource: source
        );
        Assert.That(ctorWithSource.SpatialSettings, Is.EqualTo(AudioSpatialSettings.ThreeDimensional));
    }

    [Test]
    public void AudioPlayRequest_PositionedMethods_PromoteTwoDimensionalSymmetricallyWithAudioDefinition()
    {
        using var audio = new Audio<SampleAudioChannels>(new NullAudioBackend());
        var pos = new AudioPosition(3f, 4f, 5f);
        var source = new StubPositionSource(pos);
        var custom3D = AudioSpatialSettings.ThreeDimensional.WithDistance(2f, 60f).WithSpread(30f);

        var reqWithPos = audio
            .PlayOverlapping(audio.Channels.Se, "se/step")
            .WithSpatialSettings(AudioSpatialSettings.TwoDimensional)
            .AtPosition(pos)
            .ToDefinition();
        var defWithPos = AudioDefinition
            .Overlapping(audio.Channels.Se, "se/step")
            .WithSpatialSettings(AudioSpatialSettings.TwoDimensional)
            .WithPosition(pos);

        Assert.That(reqWithPos.SpatialSettings, Is.EqualTo(AudioSpatialSettings.ThreeDimensional));
        Assert.That(reqWithPos, Is.EqualTo(defWithPos));

        var reqWithFollow = audio
            .PlayOverlapping(audio.Channels.Se, "se/step")
            .WithSpatialSettings(AudioSpatialSettings.TwoDimensional)
            .Follow(source)
            .ToDefinition();
        var defWithFollow = AudioDefinition
            .Overlapping(audio.Channels.Se, "se/step")
            .WithSpatialSettings(AudioSpatialSettings.TwoDimensional)
            .WithPositionSource(source);

        Assert.That(reqWithFollow.SpatialSettings, Is.EqualTo(AudioSpatialSettings.ThreeDimensional));
        Assert.That(reqWithFollow, Is.EqualTo(defWithFollow));

        var reqCustom3DPos = audio
            .PlayOverlapping(audio.Channels.Se, "se/step")
            .WithSpatialSettings(custom3D)
            .AtPosition(pos)
            .ToDefinition();
        var defCustom3DPos = AudioDefinition
            .Overlapping(audio.Channels.Se, "se/step")
            .WithSpatialSettings(custom3D)
            .WithPosition(pos);

        Assert.That(reqCustom3DPos.SpatialSettings, Is.EqualTo(custom3D));
        Assert.That(reqCustom3DPos, Is.EqualTo(defCustom3DPos));

        var reqCustom3DFollow = audio
            .PlayOverlapping(audio.Channels.Se, "se/step")
            .WithSpatialSettings(custom3D)
            .Follow(source)
            .ToDefinition();
        var defCustom3DFollow = AudioDefinition
            .Overlapping(audio.Channels.Se, "se/step")
            .WithSpatialSettings(custom3D)
            .WithPositionSource(source);

        Assert.That(reqCustom3DFollow.SpatialSettings, Is.EqualTo(custom3D));
        Assert.That(reqCustom3DFollow, Is.EqualTo(defCustom3DFollow));

        var reqForced2D = audio
            .PlayOverlapping(audio.Channels.Se, "se/step")
            .AtPosition(pos)
            .WithSpatialSettings(AudioSpatialSettings.TwoDimensional)
            .ToDefinition();
        var defForced2D = AudioDefinition
            .Overlapping(audio.Channels.Se, "se/step")
            .WithPosition(pos)
            .WithSpatialSettings(AudioSpatialSettings.TwoDimensional);

        Assert.That(reqForced2D.SpatialSettings, Is.EqualTo(AudioSpatialSettings.TwoDimensional));
        Assert.That(reqForced2D, Is.EqualTo(defForced2D));
    }

    [Test]
    public void Equality_MatchesIdenticalDefinitionsAndDetectsSpatialOrPriorityDifferences()
    {
        var channels = new SampleAudioChannels();
        var pos = new AudioPosition(1f, 2f, 3f);
        var sourceA = new StubPositionSource(pos);
        var sourceB = new StubPositionSource(pos);
        var spatial = AudioSpatialSettings.ThreeDimensional.WithDistance(2f, 50f);

        var a = AudioDefinition
            .Overlapping(channels.Se, "se/click")
            .WithVolume(0.75f)
            .WithPitch(1.1f)
            .WithPriority(5)
            .WithPosition(pos)
            .WithSpatialSettings(spatial);
        var b = new AudioDefinition(
            channels.Se,
            "se/click",
            AudioPlaybackMode.Overlapping,
            volume: 0.75f,
            pitch: 1.1f,
            priority: 5,
            position: pos,
            spatialSettings: spatial
        );

        Assert.That(a, Is.EqualTo(b));
        Assert.That(a == b, Is.True);
        Assert.That(a != b, Is.False);
        Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));

        Assert.That(a, Is.Not.EqualTo(a.WithPitch(0.9f)));
        Assert.That(a, Is.Not.EqualTo(a.WithPriority(-5)));
        Assert.That(a, Is.Not.EqualTo(a.WithPosition(new AudioPosition(1f, 2f, 4f))));
        Assert.That(a, Is.Not.EqualTo(a.WithSpatialSettings(AudioSpatialSettings.ThreeDimensional)));

        var withSourceA1 = AudioDefinition.Overlapping(channels.Se, "se/follow").WithPositionSource(sourceA);
        var withSourceA2 = AudioDefinition.Overlapping(channels.Se, "se/follow").WithPositionSource(sourceA);
        var withSourceB = AudioDefinition.Overlapping(channels.Se, "se/follow").WithPositionSource(sourceB);

        Assert.That(withSourceA1, Is.EqualTo(withSourceA2));
        Assert.That(withSourceA1.GetHashCode(), Is.EqualTo(withSourceA2.GetHashCode()));
        Assert.That(withSourceA1, Is.Not.EqualTo(withSourceB));
    }

    [Test]
    public void Validation_RejectsInvalidArguments()
    {
        var channels = new SampleAudioChannels();

        Assert.Throws<ArgumentNullException>(() => new AudioDefinition(null!, "a", AudioPlaybackMode.Exclusive));
        Assert.Throws<ArgumentNullException>(() =>
            new AudioDefinition(channels.Bgm, null!, AudioPlaybackMode.Exclusive)
        );
        Assert.Throws<ArgumentException>(() => new AudioDefinition(channels.Bgm, "  ", AudioPlaybackMode.Exclusive));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AudioDefinition(channels.Bgm, "a", (AudioPlaybackMode)999)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AudioDefinition(channels.Bgm, "a", AudioPlaybackMode.Exclusive, volume: 1.1f)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AudioDefinition(channels.Bgm, "a", AudioPlaybackMode.Exclusive, pitch: 0f)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AudioDefinition(channels.Bgm, "a", AudioPlaybackMode.Exclusive, fadeIn: TimeSpan.FromSeconds(-1))
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AudioDefinition(channels.Bgm, "a", AudioPlaybackMode.Exclusive, fadeOut: TimeSpan.FromSeconds(-1))
        );
        Assert.Throws<ArgumentNullException>(() =>
            AudioDefinition.Overlapping(channels.Se, "a").WithPositionSource(null!)
        );
    }

    [Test]
    public void AudioOptions_PropertiesConfigureAndValidate()
    {
        var options = new AudioOptions { PooledSourceCount = 16, DontDestroyOnLoad = false };

        Assert.That(options.PooledSourceCount, Is.EqualTo(16));
        Assert.That(options.DontDestroyOnLoad, Is.False);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.PooledSourceCount = 0);
    }

    [Test]
    public void FadeSeconds_RejectsOverflowNonFiniteAndNegative()
    {
        var channels = new SampleAudioChannels();
        var def = AudioDefinition.Exclusive(channels.Bgm, "bgm/a");

        Assert.Throws<ArgumentOutOfRangeException>(() => def.WithFadeIn(float.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => def.WithFadeOut(float.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => def.WithFadeIn(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => def.WithFadeOut(float.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => def.WithFadeIn(-0.1f));
    }

    [Test]
    public void NegativeZeroVolume_NormalizesToPositiveZero()
    {
        var channels = new SampleAudioChannels();
        var a = AudioDefinition.Exclusive(channels.Bgm, "bgm/a").WithVolume(-0f);
        var b = AudioDefinition.Exclusive(channels.Bgm, "bgm/a").WithVolume(0f);

        Assert.That(BitConverter.SingleToInt32Bits(a.Volume), Is.EqualTo(BitConverter.SingleToInt32Bits(0f)));
        Assert.That(a, Is.EqualTo(b));
        Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
    }

    [Test]
    public void DefaultAudioPlayRequest_ThrowsInvalidOperationExceptionOnAllMethods()
    {
        var request = default(AudioPlayRequest);
        var source = new StubPositionSource(AudioPosition.Zero);

        Assert.Throws<InvalidOperationException>(() => request.Exclusive());
        Assert.Throws<InvalidOperationException>(() => request.Overlapping());
        Assert.Throws<InvalidOperationException>(() => request.WithMode(AudioPlaybackMode.Exclusive));
        Assert.Throws<InvalidOperationException>(() => request.WithVolume(0.5f));
        Assert.Throws<InvalidOperationException>(() => request.WithPitch(1.2f));
        Assert.Throws<InvalidOperationException>(() => request.Loop());
        Assert.Throws<InvalidOperationException>(() => request.WithFadeIn(TimeSpan.FromSeconds(1)));
        Assert.Throws<InvalidOperationException>(() => request.WithFadeIn(1f));
        Assert.Throws<InvalidOperationException>(() => request.WithFadeOut(TimeSpan.FromSeconds(1)));
        Assert.Throws<InvalidOperationException>(() => request.WithFadeOut(1f));
        Assert.Throws<InvalidOperationException>(() => request.WithFade(TimeSpan.Zero, TimeSpan.Zero));
        Assert.Throws<InvalidOperationException>(() => request.WithFade(0f, 0f));
        Assert.Throws<InvalidOperationException>(() => request.WithPriority(10));
        Assert.Throws<InvalidOperationException>(() => request.AtPosition(AudioPosition.Zero));
        Assert.Throws<InvalidOperationException>(() => request.Follow(source));
        Assert.Throws<InvalidOperationException>(() =>
            request.WithSpatialSettings(AudioSpatialSettings.ThreeDimensional)
        );
        Assert.Throws<InvalidOperationException>(() => request.ToDefinition());
        Assert.ThrowsAsync<InvalidOperationException>(async () => await request.StartAsync());
    }

    [Test]
    public void AudioPlaybackEvent_ValidatesAndSupportsValueEquality()
    {
        var channels = new SampleAudioChannels();
        var a = new AudioPlaybackEvent(channels.Bgm, "bgm/a", AudioPlaybackMode.Exclusive, -0f, 1.2f, true);
        var b = new AudioPlaybackEvent(channels.Bgm, "bgm/a", AudioPlaybackMode.Exclusive, 0f, 1.2f, true);
        var c = new AudioPlaybackEvent(channels.Bgm, "bgm/b", AudioPlaybackMode.Exclusive, 0f, 1.2f, true);

        Assert.That(a == b, Is.True);
        Assert.That(a != c, Is.True);
        Assert.That(a.Equals((object)b), Is.True);
        Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));

        Assert.Throws<ArgumentNullException>(() =>
            new AudioPlaybackEvent(null!, "a", AudioPlaybackMode.Exclusive, 1f, 1f, false)
        );
        Assert.Throws<ArgumentNullException>(() =>
            new AudioPlaybackEvent(channels.Bgm, null!, AudioPlaybackMode.Exclusive, 1f, 1f, false)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AudioPlaybackEvent(channels.Bgm, "a", (AudioPlaybackMode)99, 1f, 1f, false)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AudioPlaybackEvent(channels.Bgm, "a", AudioPlaybackMode.Exclusive, float.NaN, 1f, false)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AudioPlaybackEvent(channels.Bgm, "a", AudioPlaybackMode.Exclusive, 1f, 0f, false)
        );
    }

    private sealed class StubPositionSource : IAudioPositionSource
    {
        private readonly AudioPosition _position;

        public StubPositionSource(AudioPosition position)
        {
            _position = position;
        }

        public bool TryGetPosition(out AudioPosition position)
        {
            position = _position;
            return true;
        }
    }
}
