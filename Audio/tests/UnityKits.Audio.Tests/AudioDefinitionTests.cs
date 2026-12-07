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
    public void AudioOptions_FluentMethodsConfigureAndValidate()
    {
        var options = new AudioOptions().WithPooledSourceCount(16).WithDontDestroyOnLoad(false);

        Assert.That(options.PooledSourceCount, Is.EqualTo(16));
        Assert.That(options.DontDestroyOnLoad, Is.False);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WithPooledSourceCount(0));
    }
}
