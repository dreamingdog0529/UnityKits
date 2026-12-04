using System;
using NUnit.Framework;

namespace UnityKits.Audio.Tests;

public sealed class AudioChannelTests
{
    private const float Delta = 0.0001f;

    private sealed class TestChannel : AudioChannel
    {
        public TestChannel(string name, AudioChannel? parent)
            : base(name, parent) { }
    }

    [Test]
    public void EffectiveVolume_IsProductOfAncestors()
    {
        var root = new TestChannel(string.Empty, null);
        var general = new TestChannel("General", root);
        var bgm = new TestChannel("Bgm", general);
        var lobby = new TestChannel("Lobby", bgm);
        var se = new TestChannel("Se", general);

        general.SetVolume(0.5f);
        bgm.SetVolume(0.5f);

        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.25f).Within(Delta));
        Assert.That(se.EffectiveVolume.CurrentValue, Is.EqualTo(0.5f).Within(Delta));

        root.SetVolume(0.5f);
        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.125f).Within(Delta));
        Assert.That(se.EffectiveVolume.CurrentValue, Is.EqualTo(0.25f).Within(Delta));
    }

    [Test]
    public void EffectiveMuted_IsLogicalOrOfAncestors()
    {
        var root = new TestChannel(string.Empty, null);
        var general = new TestChannel("General", root);
        var bgm = new TestChannel("Bgm", general);
        var lobby = new TestChannel("Lobby", bgm);

        lobby.SetVolume(0.8f);
        general.SetMuted(true);

        Assert.That(lobby.IsMuted.CurrentValue, Is.False);
        Assert.That(lobby.IsEffectivelyMuted.CurrentValue, Is.True);
        Assert.That(lobby.Volume.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0f).Within(Delta));

        general.SetMuted(false);
        Assert.That(lobby.IsEffectivelyMuted.CurrentValue, Is.False);
        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
    }

    [Test]
    public void SetVolume_ClampsAndRejectsNonFinite()
    {
        var channel = new TestChannel("Bgm", null);

        channel.SetVolume(1.5f);
        Assert.That(channel.Volume.CurrentValue, Is.EqualTo(1f));

        channel.SetVolume(-0.5f);
        Assert.That(channel.Volume.CurrentValue, Is.EqualTo(0f));

        Assert.That(() => channel.SetVolume(float.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(() => channel.SetVolume(float.NegativeInfinity), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(() => channel.SetVolume(float.PositiveInfinity), Throws.TypeOf<ArgumentOutOfRangeException>());
    }
}
