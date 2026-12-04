using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.Audio.Tests.EditMode
{
    public sealed class AudioChannelEditModeTests
    {
        private const float Delta = 0.0001f;

        [Test]
        public void GeneratedChannels_BindIdentityAndHierarchyAtConstruction()
        {
            var root = new EditModeAudioChannels();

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
        public void Volume_PropagatesTopDownAsProductOfAncestors()
        {
            var root = new EditModeAudioChannels();

            root.General.SetVolume(0.5f);
            root.General.Bgm.SetVolume(0.5f);

            Assert.That(root.General.Bgm.Lobby.Volume.CurrentValue, Is.EqualTo(1f));
            Assert.That(root.General.Bgm.Lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.25f).Within(Delta));
            Assert.That(root.General.Se.EffectiveVolume.CurrentValue, Is.EqualTo(0.5f).Within(Delta));

            root.SetVolume(0.5f);
            Assert.That(root.General.Bgm.Lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.125f).Within(Delta));
            Assert.That(root.General.Se.EffectiveVolume.CurrentValue, Is.EqualTo(0.25f).Within(Delta));
        }

        [Test]
        public void Mute_PropagatesAsLogicalOr_AndPreservesOwnVolume()
        {
            var root = new EditModeAudioChannels();
            var lobby = root.General.Bgm.Lobby;

            lobby.SetVolume(0.8f);
            root.General.SetMuted(true);

            Assert.That(lobby.IsMuted.CurrentValue, Is.False);
            Assert.That(lobby.IsEffectivelyMuted.CurrentValue, Is.True);
            Assert.That(lobby.Volume.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
            Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0f).Within(Delta));

            root.General.SetMuted(false);
            Assert.That(lobby.IsEffectivelyMuted.CurrentValue, Is.False);
            Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
        }

        [Test]
        public void EffectiveVolume_EmitsReactiveUpdatesOnAncestorChange()
        {
            var root = new EditModeAudioChannels();
            var received = new List<float>();
            using var subscription = root.General.Bgm.Lobby.EffectiveVolume.Subscribe(value => received.Add(value));

            root.General.SetVolume(0.5f);
            root.General.Bgm.SetVolume(0.4f);

            Assert.That(received, Has.Count.EqualTo(3));
            Assert.That(received[0], Is.EqualTo(1f).Within(Delta));
            Assert.That(received[1], Is.EqualTo(0.5f).Within(Delta));
            Assert.That(received[2], Is.EqualTo(0.2f).Within(Delta));
        }

        [Test]
        public void SetVolume_ClampsOutOfRange_AndRejectsNonFinite()
        {
            var root = new EditModeAudioChannels();
            var bgm = root.General.Bgm;

            bgm.SetVolume(1.5f);
            Assert.That(bgm.Volume.CurrentValue, Is.EqualTo(1f));

            bgm.SetVolume(-0.5f);
            Assert.That(bgm.Volume.CurrentValue, Is.EqualTo(0f));

            Assert.That(() => bgm.SetVolume(float.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => bgm.SetVolume(float.PositiveInfinity), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => bgm.SetVolume(float.NegativeInfinity), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void UnattachedChannel_PlaybackMembersAreSafeNoOps()
        {
            var root = new EditModeAudioChannels();
            var lobby = root.General.Bgm.Lobby;

            AudioClip? notified = null;
            using var subscription = lobby.Played.Subscribe(clip => notified = clip);

            Assert.That(lobby.CurrentClip.CurrentValue, Is.Null);
            Assert.That(lobby.IsPlaying.CurrentValue, Is.False);
            Assert.That(() => lobby.Stop(), Throws.Nothing);
            Assert.That(notified, Is.Null);
        }
    }
}
