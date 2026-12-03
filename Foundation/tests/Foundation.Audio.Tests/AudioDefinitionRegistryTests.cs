using System;
using NUnit.Framework;

namespace UnityKits.Audio.Tests;

public sealed class AudioDefinitionRegistryTests
{
    private sealed class StubChannel : IAudioChannel
    {
        public StubChannel(string name)
        {
            Name = name;
            Path = name;
        }

        public string Name { get; }

        public string Path { get; }

        public IAudioChannel Parent => null;
    }

    [Test]
    public void Define_ReturnsSameInstanceForSameKey_OnReload()
    {
        var registry = new AudioDefinitionRegistry();
        var channel = new StubChannel("Bgm");

        var first = registry.Define(channel, "bgm-a", AudioPlaybackMode.Stream, volume: 0.8f, loop: true);
        var second = registry.Define(channel, "bgm-a", AudioPlaybackMode.Stream, volume: 0.5f, loop: false);

        Assert.That(second, Is.SameAs(first));
        Assert.That(second.Volume, Is.EqualTo(0.8f));
        Assert.That(second.Loop, Is.True);
        Assert.That(registry.Count, Is.EqualTo(1));
    }

    [Test]
    public void Define_DifferentKey_CreatesDifferentDefinition()
    {
        var registry = new AudioDefinitionRegistry();
        var bgm = new StubChannel("Bgm");
        var se = new StubChannel("Se");

        var stream = registry.Define(bgm, "clip-a", AudioPlaybackMode.Stream);
        var pooled = registry.Define(bgm, "clip-a", AudioPlaybackMode.Pooled);
        var otherChannel = registry.Define(se, "clip-a", AudioPlaybackMode.Stream);
        var otherAddress = registry.Define(bgm, "clip-b", AudioPlaybackMode.Stream);

        Assert.That(pooled, Is.Not.SameAs(stream));
        Assert.That(otherChannel, Is.Not.SameAs(stream));
        Assert.That(otherAddress, Is.Not.SameAs(stream));
        Assert.That(registry.Count, Is.EqualTo(4));
    }

    [Test]
    public void Define_CarriesChannelModeAndSettings()
    {
        var registry = new AudioDefinitionRegistry();
        var channel = new StubChannel("Bgm");

        var definition = registry.Define(channel, "bgm-a", AudioPlaybackMode.Stream, volume: 1.5f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2));

        Assert.That(definition.Channel, Is.SameAs(channel));
        Assert.That(definition.Address, Is.EqualTo("bgm-a"));
        Assert.That(definition.Mode, Is.EqualTo(AudioPlaybackMode.Stream));
        Assert.That(definition.Volume, Is.EqualTo(1f));
        Assert.That(definition.Loop, Is.True);
        Assert.That(definition.FadeIn, Is.EqualTo(TimeSpan.FromSeconds(1)));
        Assert.That(definition.FadeOut, Is.EqualTo(TimeSpan.FromSeconds(2)));
    }

    [Test]
    public void Define_RejectsInvalidArguments()
    {
        var registry = new AudioDefinitionRegistry();
        var channel = new StubChannel("Bgm");

        Assert.That(() => registry.Define(null, "bgm-a", AudioPlaybackMode.Stream), Throws.TypeOf<ArgumentNullException>());
        Assert.That(() => registry.Define(channel, "", AudioPlaybackMode.Stream), Throws.TypeOf<ArgumentException>());
        Assert.That(() => registry.Define(channel, "bgm-a", AudioPlaybackMode.Stream, volume: float.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(() => registry.Define(channel, "bgm-a", AudioPlaybackMode.Stream, fadeIn: TimeSpan.FromSeconds(-1)), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public void TryGet_FindsDefinedDefinition()
    {
        var registry = new AudioDefinitionRegistry();
        var channel = new StubChannel("Bgm");
        var definition = registry.Define(channel, "bgm-a", AudioPlaybackMode.Stream);

        Assert.That(registry.TryGet(channel, "bgm-a", AudioPlaybackMode.Stream, out var found), Is.True);
        Assert.That(found, Is.SameAs(definition));
        Assert.That(registry.TryGet(channel, "bgm-a", AudioPlaybackMode.Pooled, out _), Is.False);
    }
}
