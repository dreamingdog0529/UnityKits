using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Audio.Tests.EditMode.R3
{
    [AudioChannels]
    public sealed partial class R3EditModeAudioChannels
    {
        public sealed partial class GeneralChannel
        {
            public sealed partial class BgmChannel
            {
                public sealed partial class LobbyChannel { }
            }
        }
    }

    public sealed class AudioR3EditModeTests
    {
        private const float Delta = 0.0001f;

        [Test]
        public void ObserveEffectiveVolume_EmitsReactiveUpdates()
        {
            var root = new R3EditModeAudioChannels();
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
        public void ObserveVolume_DeliversSynchronousMutationDuringInitialReplay()
        {
            var root = new R3EditModeAudioChannels();
            var received = new List<float>();
            using var subscription = root
                .General.Bgm.ObserveVolume(replayCurrent: true)
                .Subscribe(v =>
                {
                    received.Add(v);
                    if (received.Count == 1)
                    {
                        root.General.Bgm.SetVolume(0.3f);
                    }
                });

            Assert.That(received, Has.Count.EqualTo(2));
            Assert.That(received[0], Is.EqualTo(1f).Within(Delta));
            Assert.That(received[1], Is.EqualTo(0.3f).Within(Delta));
        }
    }
}
