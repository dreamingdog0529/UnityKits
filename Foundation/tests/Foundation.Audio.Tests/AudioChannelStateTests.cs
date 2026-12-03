using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityKits.Foundation.Channels;

namespace UnityKits.Audio.Tests;

public sealed class AudioChannelStateTests
{
    private const float Delta = 0.0001f;

    public sealed class HandwrittenChannels
    {
        public GeneralChannel General { get; } = new GeneralChannel();

        public sealed class GeneralChannel : AudioChannelNode
        {
            public BgmChannel Bgm { get; } = new BgmChannel();

            public SeChannel Se { get; } = new SeChannel();

            public sealed class BgmChannel : AudioChannelNode
            {
                public LobbyChannel Lobby { get; } = new LobbyChannel();

                public sealed class LobbyChannel : AudioChannelNode { }
            }

            public sealed class SeChannel : AudioChannelNode { }
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly Dictionary<IAudioChannel, AudioChannelState> _states = new();

        public Harness()
        {
            Channels = new HandwrittenChannels();
            AllChannels = ChannelTree.Bind<AudioChannelNode>(Channels, node => node.BindState(GetOrCreate(node)));
        }

        public HandwrittenChannels Channels { get; }

        public IReadOnlyList<AudioChannelNode> AllChannels { get; }

        public AudioChannelState GetOrCreate(IAudioChannel channel)
        {
            if (_states.TryGetValue(channel, out var state))
            {
                return state;
            }

            var parentState = channel.Parent != null ? GetOrCreate(channel.Parent) : null;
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
    public void TreeBind_AssignsNamePathAndParent()
    {
        using var harness = new Harness();
        var lobby = harness.Channels.General.Bgm.Lobby;

        Assert.That(lobby.Name, Is.EqualTo("Lobby"));
        Assert.That(lobby.Path, Is.EqualTo("General.Bgm.Lobby"));
        Assert.That(lobby.Parent, Is.SameAs(harness.Channels.General.Bgm));
        Assert.That(ChannelTree.TryFind(harness.AllChannels, "General.Bgm.Lobby", out var found), Is.True);
        Assert.That(found, Is.SameAs(lobby));
        Assert.That(ChannelTree.TryFind(harness.AllChannels, "Lobby", out _), Is.False);
    }

    [Test]
    public void EffectiveVolume_IsProductOfAncestors()
    {
        using var harness = new Harness();
        harness.Channels.General.SetVolume(0.5f);
        harness.Channels.General.Bgm.SetVolume(0.5f);

        Assert.That(harness.Channels.General.Bgm.Lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.25f).Within(Delta));
        Assert.That(harness.Channels.General.Se.EffectiveVolume.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
    }

    [Test]
    public void EffectiveMuted_IsLogicalOrOfAncestors()
    {
        using var harness = new Harness();
        var lobby = harness.Channels.General.Bgm.Lobby;
        lobby.SetVolume(0.8f);
        harness.Channels.General.Mute();

        Assert.That(lobby.IsMuted.CurrentValue, Is.False);
        Assert.That(lobby.IsEffectivelyMuted.CurrentValue, Is.True);
        Assert.That(lobby.Volume.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0f).Within(Delta));

        harness.Channels.General.Unmute();
        Assert.That(lobby.IsEffectivelyMuted.CurrentValue, Is.False);
        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
    }

    [Test]
    public void SetVolume_ClampsAndRejectsNonFinite()
    {
        using var harness = new Harness();
        var bgm = harness.Channels.General.Bgm;

        bgm.SetVolume(1.5f);
        Assert.That(bgm.Volume.CurrentValue, Is.EqualTo(1f));

        bgm.SetVolume(-0.5f);
        Assert.That(bgm.Volume.CurrentValue, Is.EqualTo(0f));

        Assert.That(() => bgm.SetVolume(float.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(() => bgm.SetVolume(float.NegativeInfinity), Throws.TypeOf<ArgumentOutOfRangeException>());
    }
}
