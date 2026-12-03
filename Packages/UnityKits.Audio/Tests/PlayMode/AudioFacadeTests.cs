using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioFacadeTests
    {
        [UnityTest]
        public IEnumerator SelfHosted_PlaysStreamThroughChannelFace() =>
            UniTask.ToCoroutine(async () =>
            {
                using var audio = new Audio<HandwrittenAudioChannels>(new FakeAssetLoader());
                var lobby = audio.Channels.General.Bgm.Lobby;
                var definition = audio.Definitions.Define(lobby, "bgm-a", AudioPlaybackMode.Stream, loop: true);

                await audio.PlayAsync(definition);

                Assert.That(lobby.CurrentClip.CurrentValue, Is.Not.Null);
                Assert.That(lobby.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-a"));
                Assert.That(lobby.IsPlaying.CurrentValue, Is.True);

                lobby.Stop();
                Assert.That(lobby.IsPlaying.CurrentValue, Is.False);
                Assert.That(lobby.CurrentClip.CurrentValue, Is.Null);
            });

        [UnityTest]
        public IEnumerator SelfHosted_PooledPlay_NotifiesChannelPlayed() =>
            UniTask.ToCoroutine(async () =>
            {
                using var audio = new Audio<HandwrittenAudioChannels>(new FakeAssetLoader());
                var se = audio.Channels.General.Se;
                AudioClip? notified = null;
                using var subscription = se.Played.Subscribe(played => notified = played);

                await audio.PlayAsync(audio.Definitions.Define(se, "se-tap", AudioPlaybackMode.Pooled));

                Assert.That(notified, Is.Not.Null);
                Assert.That(notified!.name, Is.EqualTo("se-tap"));
                Assert.That(se.IsPlaying.CurrentValue, Is.True);
            });

        [Test]
        public void Definitions_ReuseInstanceOnReload()
        {
            using var audio = new Audio<HandwrittenAudioChannels>(new FakeAssetLoader());
            var lobby = audio.Channels.General.Bgm.Lobby;

            var first = audio.Definitions.Define(lobby, "bgm-a", AudioPlaybackMode.Stream, loop: true);
            var second = audio.Definitions.Define(lobby, "bgm-a", AudioPlaybackMode.Stream, loop: true);

            Assert.That(second, Is.SameAs(first));
        }
    }
}
