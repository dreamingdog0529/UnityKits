using System;
using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioChannelTests
    {
        private const float VolumeTolerance = 0.001f;
        private const float PitchTolerance = 0.001f;
        private const int CrossfadePollIterations = 50;
        private const int CrossfadePollDelayMilliseconds = 50;

        private Audio<TestAudioChannels> _audio = null!;

        [SetUp]
        public void SetUp()
        {
            _audio = UnityAudio
                .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                .WithDontDestroyOnLoad(false)
                .Build();
        }

        [TearDown]
        public void TearDown()
        {
            _audio.Dispose();
        }

        [Test]
        public void GeneratedTree_CollectsAllChannelsAndResolvesTryFindChannel()
        {
            var paths = _audio.AllChannels.Select(channel => channel.Path).ToArray();
            Assert.That(paths, Is.EqualTo(new[] { "General", "General.Bgm", "General.Bgm.Lobby", "General.Se" }));

            var lobby = _audio.Channels.General.Bgm.Lobby;
            Assert.That(lobby.Name, Is.EqualTo("Lobby"));
            Assert.That(lobby.Path, Is.EqualTo("General.Bgm.Lobby"));
            Assert.That(lobby.Parent, Is.SameAs(_audio.Channels.General.Bgm));

            Assert.That(_audio.TryFindChannel("General.Bgm.Lobby", out var found), Is.True);
            Assert.That(found, Is.SameAs(lobby));
            Assert.That(_audio.TryFindChannel("general.bgm.lobby", out _), Is.True);
            Assert.That(_audio.TryFindChannel("Lobby", out _), Is.False);
            Assert.That(_audio.TryFindChannel(string.Empty, out _), Is.False);
        }

        [UnityTest]
        public IEnumerator PlayExclusive_AppliesEffectiveVolumePitchPauseAndDuckingScopeWhilePlaying() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var backend = AudioTestInspect.GetBackend(_audio);
                var general = _audio.Channels.General;
                var bgm = general.Bgm;
                var lobby = bgm.Lobby;

                general.SetVolume(0.5f);
                general.SetPitch(1.2f);
                bgm.SetVolume(0.4f);

                await _audio.PlayExclusive(lobby, "bgm-a").WithPitch(1.25f).Loop().StartAsync();
                var source = AudioTestInspect.FindSourceWithClipName(backend.Host, "bgm-a");
                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.2f).Within(VolumeTolerance));
                Assert.That(source.pitch, Is.EqualTo(1.5f).Within(PitchTolerance));

                using (bgm.VolumeScope(0.5f))
                {
                    Assert.That(source.volume, Is.EqualTo(0.1f).Within(VolumeTolerance));
                }

                Assert.That(source.volume, Is.EqualTo(0.2f).Within(VolumeTolerance));

                bgm.Pause();
                Assert.That(lobby.IsEffectivelyPaused, Is.True);
                Assert.That(source.isPlaying, Is.False);

                bgm.Resume();
                Assert.That(lobby.IsEffectivelyPaused, Is.False);

                bgm.Mute();
                Assert.That(source.volume, Is.EqualTo(0f).Within(VolumeTolerance));

                bgm.Unmute();
                Assert.That(source.volume, Is.EqualTo(0.2f).Within(VolumeTolerance));
            });

        [UnityTest]
        public IEnumerator PlayOverlapping_ReflectsChannelChangesWhilePlaying_WithoutCreatingExclusiveDeck() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var backend = AudioTestInspect.GetBackend(_audio);
                var general = _audio.Channels.General;
                var se = general.Se;
                general.SetVolume(0.5f);

                await _audio.PlayOverlapping(se, "se-tap").WithPitch(1.5f).Loop().StartAsync();
                Assert.That(backend.TryGetDeckSources(se, out _, out _), Is.False);

                AudioSource? assigned = null;
                foreach (var source in backend.PooledSources)
                {
                    if (source.resource != null)
                    {
                        assigned = source;
                    }
                }

                Assert.That(assigned, Is.Not.Null);
                Assert.That(assigned!.volume, Is.EqualTo(0.5f).Within(VolumeTolerance));
                Assert.That(assigned.pitch, Is.EqualTo(1.5f).Within(PitchTolerance));

                general.SetVolume(0.2f);
                general.SetPitch(0.5f);
                Assert.That(assigned.volume, Is.EqualTo(0.2f).Within(VolumeTolerance));
                Assert.That(assigned.pitch, Is.EqualTo(0.75f).Within(PitchTolerance));

                se.Mute();
                Assert.That(assigned.volume, Is.EqualTo(0f).Within(VolumeTolerance));
            });

        [UnityTest]
        public IEnumerator Crossfade_SwitchesExclusiveOverDeckPairUsingDefinitionDurations() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var backend = AudioTestInspect.GetBackend(_audio);
                var channel = _audio.Channels.General.Bgm;
                var fadeDuration = TimeSpan.FromSeconds(0.2);

                await _audio.PlayExclusive(channel, "bgm-a").Loop().StartAsync();
                await _audio.PlayExclusive(channel, "bgm-b").Loop().WithFade(fadeDuration, fadeDuration).StartAsync();

                Assert.That(channel.CurrentAddress, Is.EqualTo("bgm-b"));
                Assert.That(backend.Driver.enabled, Is.True);

                for (var i = 0; i < CrossfadePollIterations && backend.Driver.enabled; i++)
                {
                    await Task.Delay(CrossfadePollDelayMilliseconds);
                }

                Assert.That(backend.Driver.enabled, Is.False);
                Assert.That(backend.TryGetDeckSources(channel, out var sourceA, out var sourceB), Is.True);
                var active = sourceA!.resource != null ? sourceA : sourceB!;
                var inactive = ReferenceEquals(active, sourceA) ? sourceB! : sourceA;
                Assert.That(active.resource!.name, Is.EqualTo("bgm-b"));
                Assert.That(active.volume, Is.EqualTo(1f).Within(VolumeTolerance));
                Assert.That(inactive.resource, Is.Null);
            });
    }
}
