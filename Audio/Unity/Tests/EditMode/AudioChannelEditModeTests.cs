using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Audio.Tests.EditMode
{
    public sealed class AudioChannelEditModeTests
    {
        private const float Delta = 0.0001f;

        [Test]
        public void GeneratedChannels_BindIdentityAndHierarchyAtConstruction()
        {
            var root = new EditModeAudioChannels();

            Assert.That(root, Is.InstanceOf<IAudioChannelSet>());
            Assert.That(root.Name, Is.EqualTo(string.Empty));
            Assert.That(root.Path, Is.EqualTo(string.Empty));
            Assert.That(root.Parent, Is.Null);
            Assert.That(root.Children, Has.Count.EqualTo(1));
            Assert.That(root.Children[0], Is.SameAs(root.General));

            Assert.That(root.General.Name, Is.EqualTo("General"));
            Assert.That(root.General.Path, Is.EqualTo("General"));
            Assert.That(root.General.Parent, Is.SameAs(root));
            Assert.That(root.General.Children, Has.Count.EqualTo(2));

            Assert.That(root.General.Bgm.Lobby.Name, Is.EqualTo("Lobby"));
            Assert.That(root.General.Bgm.Lobby.Path, Is.EqualTo("General.Bgm.Lobby"));
            Assert.That(root.General.Bgm.Lobby.Parent, Is.SameAs(root.General.Bgm));
        }

        [Test]
        public void VolumePitchPauseMute_PropagateTopDown()
        {
            var root = new EditModeAudioChannels();

            root.General.SetVolume(0.5f);
            root.General.SetPitch(1.2f);
            root.General.SetPaused(true);
            root.General.Bgm.SetVolume(0.5f);
            root.General.Bgm.SetPitch(1.5f);

            var lobby = root.General.Bgm.Lobby;
            Assert.That(lobby.Volume, Is.EqualTo(1f));
            Assert.That(lobby.EffectiveVolume, Is.EqualTo(0.25f).Within(Delta));
            Assert.That(lobby.EffectivePitch, Is.EqualTo(1.8f).Within(Delta));
            Assert.That(lobby.IsEffectivelyPaused, Is.True);
            Assert.That(root.General.Se.EffectiveVolume, Is.EqualTo(0.5f).Within(Delta));

            root.Mute();
            Assert.That(lobby.IsEffectivelyMuted, Is.True);
            Assert.That(lobby.EffectiveVolume, Is.EqualTo(0f).Within(Delta));

            root.Unmute();
            Assert.That(lobby.IsEffectivelyMuted, Is.False);
            Assert.That(lobby.EffectiveVolume, Is.EqualTo(0.25f).Within(Delta));
        }

        [Test]
        public void R3Adapter_ObserveEffectiveVolume_EmitsReactiveUpdates()
        {
            var root = new EditModeAudioChannels();
            var received = new List<float>();
            using var subscription = root.General.Bgm.Lobby.ObserveEffectiveVolume().Subscribe(v => received.Add(v));

            root.General.SetVolume(0.5f);
            root.General.Bgm.SetVolume(0.4f);

            Assert.That(received, Has.Count.EqualTo(3));
            Assert.That(received[0], Is.EqualTo(1f).Within(Delta));
            Assert.That(received[1], Is.EqualTo(0.5f).Within(Delta));
            Assert.That(received[2], Is.EqualTo(0.2f).Within(Delta));
        }

        [Test]
        public void UnattachedChannel_PlaybackMembersAreSafeNoOps()
        {
            var root = new EditModeAudioChannels();
            var lobby = root.General.Bgm.Lobby;

            AudioPlaybackEvent? notified = null;
            lobby.Played += e => notified = e;

            Assert.That(lobby.CurrentAddress, Is.Null);
            Assert.That(lobby.IsPlaying, Is.False);
            Assert.That(() => lobby.Stop(), Throws.Nothing);
            Assert.That(notified, Is.Null);
        }
    }
}
