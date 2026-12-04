using System;
using System.Collections;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioChannelTests
    {
        private const float VolumeTolerance = 0.001f;
        private const float CrossfadeVolumeTolerance = 0.05f;
        private const int CrossfadePollIterations = 50;
        private const int CrossfadePollDelayMilliseconds = 100;

        private Audio<TestAudioChannels> _audio = null!;

        [SetUp]
        public void SetUp()
        {
            _audio = new Audio<TestAudioChannels>(new FakeAudioClipLoader(), new AudioOptions { DontDestroyOnLoad = false });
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
        public IEnumerator PlayExclusive_AppliesEffectiveVolumeAtStart_AndReflectsChangesWhilePlaying() =>
            UniTask.ToCoroutine(async () =>
            {
                var general = _audio.Channels.General;
                var bgm = general.Bgm;
                var lobby = bgm.Lobby;

                general.SetVolume(0.5f);
                bgm.SetVolume(0.4f);

                await _audio.PlayAsync(new AudioDefinition(lobby, "bgm-a", AudioPlaybackMode.Exclusive, loop: true));
                var source = AudioTestInspect.FindSourceWithClip(_audio.Engine.Host, lobby.CurrentClip.CurrentValue);
                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.2f).Within(VolumeTolerance));

                general.SetVolume(0.25f);
                Assert.That(source.volume, Is.EqualTo(0.1f).Within(VolumeTolerance));

                bgm.SetMuted(true);
                Assert.That(source.volume, Is.EqualTo(0f).Within(VolumeTolerance));

                bgm.SetMuted(false);
                Assert.That(source.volume, Is.EqualTo(0.1f).Within(VolumeTolerance));
            });

        [UnityTest]
        public IEnumerator PlayOverlapping_ReflectsChannelChangesWhilePlaying_WithoutCreatingExclusiveDeck() =>
            UniTask.ToCoroutine(async () =>
            {
                var general = _audio.Channels.General;
                var se = general.Se;
                general.SetVolume(0.5f);

                await _audio.PlayAsync(new AudioDefinition(se, "se-tap", AudioPlaybackMode.Overlapping));
                Assert.That(_audio.Engine.TryGetDeckSources(se, out _, out _), Is.False);

                AudioSource? assigned = null;
                foreach (var source in _audio.Engine.PooledSources)
                {
                    if (source.clip != null)
                    {
                        assigned = source;
                    }
                }

                Assert.That(assigned, Is.Not.Null);
                Assert.That(assigned!.volume, Is.EqualTo(0.5f).Within(VolumeTolerance));

                general.SetVolume(0.2f);
                Assert.That(assigned.volume, Is.EqualTo(0.2f).Within(VolumeTolerance));

                se.SetMuted(true);
                Assert.That(assigned.volume, Is.EqualTo(0f).Within(VolumeTolerance));
            });

        [UnityTest]
        public IEnumerator Crossfade_SwitchesExclusiveOverDeckPairUsingDefinitionDurations() =>
            UniTask.ToCoroutine(async () =>
            {
                var channel = _audio.Channels.General.Bgm;
                var fadeDuration = TimeSpan.FromSeconds(0.3);

                await _audio.PlayAsync(new AudioDefinition(channel, "bgm-a", AudioPlaybackMode.Exclusive, loop: true));
                var firstClip = channel.CurrentClip.CurrentValue;
                Assert.That(firstClip, Is.Not.Null);

                await _audio.PlayAsync(new AudioDefinition(channel, "bgm-b", AudioPlaybackMode.Exclusive, loop: true, fadeIn: fadeDuration, fadeOut: fadeDuration));
                Assert.That(channel.CurrentClip.CurrentValue, Is.Not.Null);
                Assert.That(channel.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-b"));
                Assert.That(_audio.Engine.Driver.enabled, Is.True);

                Assert.That(_audio.Engine.TryGetDeckSources(channel, out var sourceA, out var sourceB), Is.True);
                Assert.That(sourceA, Is.Not.Null);
                Assert.That(sourceB, Is.Not.Null);

                var outgoingSource = AudioTestInspect.FindSourceWithClip(_audio.Engine.Host, firstClip);
                Assert.That(outgoingSource, Is.Not.Null);
                Assert.That(AudioTestInspect.FindSourceWithClip(_audio.Engine.Host, channel.CurrentClip.CurrentValue), Is.Not.Null);

                var fadeFinished = false;
                for (var i = 0; i < CrossfadePollIterations && !fadeFinished; i++)
                {
                    await UniTask.Delay(CrossfadePollDelayMilliseconds);
                    fadeFinished = outgoingSource!.clip == null;
                }

                Assert.That(fadeFinished, Is.True);
                var active = AudioTestInspect.FindSourceWithClip(_audio.Engine.Host, channel.CurrentClip.CurrentValue);
                Assert.That(active, Is.Not.Null);
                Assert.That(active!.volume, Is.EqualTo(1f).Within(CrossfadeVolumeTolerance));
                Assert.That(channel.IsPlaying.CurrentValue, Is.True);
                Assert.That(_audio.Engine.Driver.enabled, Is.False);
            });
    }
}
