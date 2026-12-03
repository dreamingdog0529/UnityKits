using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.Audio.Tests;

public sealed class AudioChannelStateTests
{
    private const float Delta = 0.0001f;

    private sealed class StubChannel : IAudioChannel
    {
        public StubChannel(string name, IAudioChannel parent)
        {
            Name = name;
            Parent = parent;
            Path = parent == null ? name : parent.Path + "." + name;
        }

        public string Name { get; }

        public string Path { get; }

        public IAudioChannel Parent { get; }
    }

    private sealed class Harness : IDisposable
    {
        private readonly Dictionary<IAudioChannel, AudioChannelState> _states = new();

        public Harness()
        {
            General = new StubChannel("General", null);
            Bgm = new StubChannel("Bgm", General);
            Lobby = new StubChannel("Lobby", Bgm);
            Se = new StubChannel("Se", General);
        }

        public StubChannel General { get; }

        public StubChannel Bgm { get; }

        public StubChannel Lobby { get; }

        public StubChannel Se { get; }

        public AudioChannelState StateOf(IAudioChannel channel)
        {
            if (_states.TryGetValue(channel, out var state))
            {
                return state;
            }

            var parentState = channel.Parent != null ? StateOf(channel.Parent) : null;
            state = new AudioChannelState(channel, parentState);
            _states.Add(channel, state);
            return state;
        }

        public void Dispose()
        {
            foreach (var state in _states.Values)
                state.Dispose();
        }
    }

    [Test]
    public void EffectiveVolume_IsProductOfAncestors()
    {
        using var harness = new Harness();
        harness.StateOf(harness.General).SetVolume(0.5f);
        harness.StateOf(harness.Bgm).SetVolume(0.5f);

        Assert.That(harness.StateOf(harness.Lobby).EffectiveVolume.CurrentValue, Is.EqualTo(0.25f).Within(Delta));
        Assert.That(harness.StateOf(harness.Se).EffectiveVolume.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
    }

    [Test]
    public void EffectiveMuted_IsLogicalOrOfAncestors()
    {
        using var harness = new Harness();
        var lobby = harness.StateOf(harness.Lobby);
        lobby.SetVolume(0.8f);
        harness.StateOf(harness.General).SetMuted(true);

        Assert.That(lobby.IsMuted.CurrentValue, Is.False);
        Assert.That(lobby.IsEffectivelyMuted.CurrentValue, Is.True);
        Assert.That(lobby.Volume.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0f).Within(Delta));

        harness.StateOf(harness.General).SetMuted(false);
        Assert.That(lobby.IsEffectivelyMuted.CurrentValue, Is.False);
        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
    }

    [Test]
    public void SetVolume_ClampsAndRejectsNonFinite()
    {
        using var harness = new Harness();
        var bgm = harness.StateOf(harness.Bgm);

        bgm.SetVolume(1.5f);
        Assert.That(bgm.Volume.CurrentValue, Is.EqualTo(1f));

        bgm.SetVolume(-0.5f);
        Assert.That(bgm.Volume.CurrentValue, Is.EqualTo(0f));

        Assert.That(() => bgm.SetVolume(float.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(() => bgm.SetVolume(float.NegativeInfinity), Throws.TypeOf<ArgumentOutOfRangeException>());
    }
}
