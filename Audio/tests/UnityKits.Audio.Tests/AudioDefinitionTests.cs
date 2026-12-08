using System;
using NUnit.Framework;

namespace UnityKits.Audio.Tests;

public sealed class AudioDefinitionTests
{
    [Test]
    public void FluentFactoryAndWithMethods_BuildExpectedDefinition()
    {
        var channels = new SampleAudioChannels();
        var def = AudioDefinition
            .Exclusive(channels.Bgm, "bgm/title")
            .WithVolume(0.6f)
            .WithPitch(1.2f)
            .WithLoop()
            .WithFade(1.5f, 0.5f);

        Assert.That(def.Channel, Is.SameAs(channels.Bgm));
        Assert.That(def.Address, Is.EqualTo("bgm/title"));
        Assert.That(def.Mode, Is.EqualTo(AudioPlaybackMode.Exclusive));
        Assert.That(def.Volume, Is.EqualTo(0.6f));
        Assert.That(def.Pitch, Is.EqualTo(1.2f));
        Assert.That(def.Loop, Is.True);
        Assert.That(def.FadeIn, Is.EqualTo(TimeSpan.FromSeconds(1.5)));
        Assert.That(def.FadeOut, Is.EqualTo(TimeSpan.FromSeconds(0.5)));
    }

    [Test]
    public void Equality_MatchesIdenticalDefinitions()
    {
        var channels = new SampleAudioChannels();
        var a = AudioDefinition.Overlapping(channels.Se, "se/click").WithVolume(0.75f).WithPitch(1.1f);
        var b = new AudioDefinition(channels.Se, "se/click", AudioPlaybackMode.Overlapping, volume: 0.75f, pitch: 1.1f);
        var c = a.WithPitch(0.9f);

        Assert.That(a, Is.EqualTo(b));
        Assert.That(a == b, Is.True);
        Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
        Assert.That(a, Is.Not.EqualTo(c));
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
}
