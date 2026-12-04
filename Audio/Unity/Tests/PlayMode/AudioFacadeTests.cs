using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioFacadeTests
    {
        private const string ExpectedHostName = "UnityKits.Audio";
        private const string DontDestroyOnLoadSceneName = "DontDestroyOnLoad";

        [UnityTest]
        public IEnumerator SelfHosted_PlaysExclusiveAndStopsThroughChannelFace() =>
            UniTask.ToCoroutine(async () =>
            {
                using var audio = new Audio<TestAudioChannels>(new FakeAudioClipLoader(), new AudioOptions { DontDestroyOnLoad = false });
                Assert.That(audio.Engine.Host.name, Is.EqualTo(ExpectedHostName));
                Assert.That(audio.Engine.Driver.enabled, Is.False);

                var lobby = audio.Channels.General.Bgm.Lobby;
                var definition = new AudioDefinition(lobby, "bgm-a", AudioPlaybackMode.Exclusive, loop: true);

                await audio.PlayAsync(definition);

                Assert.That(lobby.CurrentClip.CurrentValue, Is.Not.Null);
                Assert.That(lobby.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-a"));
                Assert.That(lobby.IsPlaying.CurrentValue, Is.True);
                Assert.That(audio.Engine.Driver.enabled, Is.False);

                lobby.Stop();
                Assert.That(lobby.IsPlaying.CurrentValue, Is.False);
                Assert.That(lobby.CurrentClip.CurrentValue, Is.Null);
            });

        [UnityTest]
        public IEnumerator SelfHosted_OverlappingPlay_NotifiesChannelPlayed_AndSupportsLoopStop() =>
            UniTask.ToCoroutine(async () =>
            {
                using var audio = new Audio<TestAudioChannels>(new FakeAudioClipLoader(), new AudioOptions { DontDestroyOnLoad = false });
                var se = audio.Channels.General.Se;
                AudioClip? notified = null;
                using var subscription = se.Played.Subscribe(played => notified = played);

                await audio.PlayAsync(new AudioDefinition(se, "se-loop", AudioPlaybackMode.Overlapping, loop: true));

                Assert.That(notified, Is.Not.Null);
                Assert.That(notified!.name, Is.EqualTo("se-loop"));
                Assert.That(se.IsPlaying.CurrentValue, Is.True);
                Assert.That(se.CurrentClip.CurrentValue, Is.Null);
                Assert.That(audio.Engine.Driver.enabled, Is.False);

                audio.Stop(se);
                Assert.That(se.IsPlaying.CurrentValue, Is.False);
            });

        [UnityTest]
        public IEnumerator StopAll_StopsBothExclusiveAndOverlappingChannels() =>
            UniTask.ToCoroutine(async () =>
            {
                using var audio = new Audio<TestAudioChannels>(new FakeAudioClipLoader(), new AudioOptions { DontDestroyOnLoad = false });
                var bgm = audio.Channels.General.Bgm;
                var se = audio.Channels.General.Se;

                await audio.PlayAsync(new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, loop: true));
                await audio.PlayAsync(new AudioDefinition(se, "se-loop", AudioPlaybackMode.Overlapping, loop: true));

                audio.StopAll();

                Assert.That(bgm.IsPlaying.CurrentValue, Is.False);
                Assert.That(bgm.CurrentClip.CurrentValue, Is.Null);
                Assert.That(se.IsPlaying.CurrentValue, Is.False);
            });

        [Test]
        public void DefaultOptions_AppliesDontDestroyOnLoadInPlayMode()
        {
            using var persistent = new Audio<TestAudioChannels>(new FakeAudioClipLoader());
            Assert.That(persistent.Engine.Host.scene.name, Is.EqualTo(DontDestroyOnLoadSceneName));

            using var sceneScoped = new Audio<TestAudioChannels>(new FakeAudioClipLoader(), new AudioOptions { DontDestroyOnLoad = false });
            Assert.That(sceneScoped.Engine.Host.scene.name, Is.Not.EqualTo(DontDestroyOnLoadSceneName));
        }

        [Test]
        public void Dispose_IsIdempotent_AndPlayAsyncAfterDisposeThrowsObjectDisposed()
        {
            var audio = new Audio<TestAudioChannels>(new FakeAudioClipLoader(), new AudioOptions { DontDestroyOnLoad = false });
            audio.Dispose();
            Assert.That(() => audio.Dispose(), Throws.Nothing);

            var definition = new AudioDefinition(audio.Channels.General.Bgm, "bgm-a", AudioPlaybackMode.Exclusive);
            Assert.That(() => audio.PlayAsync(definition), Throws.TypeOf<ObjectDisposedException>());
        }

        [UnityTest]
        public IEnumerator EarlyHostDestroy_LogsWarning_AndSubsequentDisposeDoesNotThrow() =>
            UniTask.ToCoroutine(async () =>
            {
                var logger = new RecordingLogger<Audio<TestAudioChannels>>();
                var audio = new Audio<TestAudioChannels>(new FakeAudioClipLoader(), new AudioOptions { DontDestroyOnLoad = false }, logger);
                await audio.PlayAsync(new AudioDefinition(audio.Channels.General.Bgm, "bgm-a", AudioPlaybackMode.Exclusive, loop: true));

                UnityEngine.Object.Destroy(audio.Engine.Host);
                await UniTask.NextFrame();
                await UniTask.NextFrame();

                Assert.That(logger.CountAt(LogLevel.Warning), Is.GreaterThanOrEqualTo(1));
                Assert.That(audio.Channels.General.Bgm.IsPlaying.CurrentValue, Is.False);
                Assert.That(() => audio.Dispose(), Throws.Nothing);
            });

        [UnityTest]
        public IEnumerator Dispose_WhenLeaseThrows_LogsWarningAndContinuesDisposal() =>
            UniTask.ToCoroutine(async () =>
            {
                var logger = new RecordingLogger<Audio<TestAudioChannels>>();
                var loader = new FakeAudioClipLoader(throwOnDispose: true);
                var audio = new Audio<TestAudioChannels>(loader, new AudioOptions { DontDestroyOnLoad = false }, logger);

                await audio.PlayAsync(new AudioDefinition(audio.Channels.General.Bgm, "bgm-a", AudioPlaybackMode.Exclusive, loop: true));
                await audio.PlayAsync(new AudioDefinition(audio.Channels.General.Se, "se-tap", AudioPlaybackMode.Overlapping));

                Assert.That(() => audio.Dispose(), Throws.Nothing);
                Assert.That(loader.ReleasedCount, Is.EqualTo(2));
                Assert.That(logger.CountAt(LogLevel.Warning), Is.EqualTo(2));
            });
    }
}
