using System;
using NUnit.Framework;

namespace UnityKits.Audio.Tests;

public sealed class AudioDefinitionTests
{
    private sealed class TestChannel : AudioChannel
    {
        public TestChannel(string name, AudioChannel? parent = null)
            : base(name, parent) { }
    }

    [Test]
    public void Constructor_CarriesChannelModeAndSettings()
    {
        var channel = new TestChannel("Bgm");
        var definition = new AudioDefinition(channel, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.75f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2));

        Assert.That(definition.Channel, Is.SameAs(channel));
        Assert.That(definition.Address, Is.EqualTo("bgm-a"));
        Assert.That(definition.Mode, Is.EqualTo(AudioPlaybackMode.Exclusive));
        Assert.That(definition.Volume, Is.EqualTo(0.75f));
        Assert.That(definition.Loop, Is.True);
        Assert.That(definition.FadeIn, Is.EqualTo(TimeSpan.FromSeconds(1)));
        Assert.That(definition.FadeOut, Is.EqualTo(TimeSpan.FromSeconds(2)));
    }

    [Test]
    public void Constructor_RejectsInvalidArguments()
    {
        var channel = new TestChannel("Bgm");

        Assert.That(() => new AudioDefinition(null!, "bgm-a", AudioPlaybackMode.Exclusive), Throws.TypeOf<ArgumentNullException>());
        Assert.That(() => new AudioDefinition(channel, null!, AudioPlaybackMode.Exclusive), Throws.TypeOf<ArgumentNullException>());
        Assert.That(() => new AudioDefinition(channel, "", AudioPlaybackMode.Exclusive), Throws.TypeOf<ArgumentException>());
        Assert.That(() => new AudioDefinition(channel, "   ", AudioPlaybackMode.Exclusive), Throws.TypeOf<ArgumentException>());
        Assert.That(() => new AudioDefinition(channel, "bgm-a", AudioPlaybackMode.Exclusive, volume: -0.1f), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(() => new AudioDefinition(channel, "bgm-a", AudioPlaybackMode.Exclusive, volume: 1.1f), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(() => new AudioDefinition(channel, "bgm-a", AudioPlaybackMode.Exclusive, volume: float.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(() => new AudioDefinition(channel, "bgm-a", AudioPlaybackMode.Exclusive, fadeIn: TimeSpan.FromSeconds(-1)), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(() => new AudioDefinition(channel, "bgm-a", AudioPlaybackMode.Exclusive, fadeOut: TimeSpan.FromSeconds(-1)), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public void Equality_MatchesByValue()
    {
        var bgm = new TestChannel("Bgm");
        var se = new TestChannel("Se");

        var first = new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.8f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2));
        var same = new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.8f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2));
        var differentVolume = new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.5f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2));
        var differentChannel = new AudioDefinition(se, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.8f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2));

        Assert.That(first, Is.EqualTo(same));
        Assert.That(first == same, Is.True);
        Assert.That(first != same, Is.False);
        Assert.That(first.GetHashCode(), Is.EqualTo(same.GetHashCode()));

        Assert.That(first, Is.Not.EqualTo(differentVolume));
        Assert.That(first != differentVolume, Is.True);
        Assert.That(first, Is.Not.EqualTo(differentChannel));
    }

    [Test]
    public void Options_HasExpectedDefaults()
    {
        var options = new AudioOptions();
        Assert.That(options.PooledSourceCount, Is.EqualTo(8));
        Assert.That(options.DontDestroyOnLoad, Is.True);
    }
}
