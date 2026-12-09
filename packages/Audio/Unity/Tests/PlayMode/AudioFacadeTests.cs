using System;
using System.Collections;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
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
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var backend = AudioTestInspect.GetBackend(audio);

                Assert.That(backend.Host.name, Is.EqualTo(ExpectedHostName));
                Assert.That(backend.Driver.enabled, Is.False);

                var lobby = audio.Channels.General.Bgm.Lobby;
                await audio.PlayExclusive(lobby, "bgm-a").Loop().StartAsync();

                Assert.That(lobby.CurrentAddress, Is.EqualTo("bgm-a"));
                Assert.That(lobby.IsPlaying, Is.True);
                Assert.That(backend.Driver.enabled, Is.False);

                var stoppedCount = 0;
                lobby.Stopped += () => stoppedCount++;

                lobby.Stop();
                Assert.That(lobby.IsPlaying, Is.False);
                Assert.That(lobby.CurrentAddress, Is.Null);
                Assert.That(stoppedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator SelfHosted_OverlappingPlay_NotifiesChannelPlayed_AndSupportsLoopStop() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var backend = AudioTestInspect.GetBackend(audio);
                var se = audio.Channels.General.Se;
                AudioPlaybackEvent? notified = null;
                se.Played += played => notified = played;

                await audio.PlayOverlapping(se, "se-loop").Loop().StartAsync();

                Assert.That(notified.HasValue, Is.True);
                Assert.That(notified!.Value.Address, Is.EqualTo("se-loop"));
                Assert.That(se.IsPlaying, Is.True);
                Assert.That(se.CurrentAddress, Is.Null);
                Assert.That(backend.Driver.enabled, Is.False);

                audio.Stop(se);
                Assert.That(se.IsPlaying, Is.False);
            });

        [UnityTest]
        public IEnumerator StopAll_StopsBothExclusiveAndOverlappingChannels() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var bgm = audio.Channels.General.Bgm;
                var se = audio.Channels.General.Se;

                await audio.PlayExclusive(bgm, "bgm-a").Loop().StartAsync();
                await audio.PlayOverlapping(se, "se-loop").Loop().StartAsync();

                audio.StopAll();

                Assert.That(bgm.IsPlaying, Is.False);
                Assert.That(bgm.CurrentAddress, Is.Null);
                Assert.That(se.IsPlaying, Is.False);
            });

        [Test]
        public void DefaultOptions_AppliesDontDestroyOnLoadInPlayMode()
        {
            using var persistent = UnityAudio.Create<TestAudioChannels>(new FakeAudioResourceLoader()).Build();
            Assert.That(
                AudioTestInspect.GetBackend(persistent).Host.scene.name,
                Is.EqualTo(DontDestroyOnLoadSceneName)
            );

            using var sceneScoped = UnityAudio
                .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                .WithDontDestroyOnLoad(false)
                .Build();
            Assert.That(
                AudioTestInspect.GetBackend(sceneScoped).Host.scene.name,
                Is.Not.EqualTo(DontDestroyOnLoadSceneName)
            );
        }

        [Test]
        public void Dispose_IsIdempotent_AndPlayAsyncAfterDisposeThrowsObjectDisposed()
        {
            var audio = UnityAudio
                .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                .WithDontDestroyOnLoad(false)
                .Build();
            audio.Dispose();
            Assert.That(() => audio.Dispose(), Throws.Nothing);

            var definition = AudioDefinition.Exclusive(audio.Channels.General.Bgm, "bgm-a");
            Assert.That(() => audio.PlayAsync(definition), Throws.TypeOf<ObjectDisposedException>());
        }

        [UnityTest]
        public IEnumerator EarlyHostDestroy_LogsWarningNotifiesStopped_AndSubsequentDisposeDoesNotThrow()
        {
            var logger = new RecordingLogger<Audio<TestAudioChannels>>();
            var audio = UnityAudio
                .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                .WithDontDestroyOnLoad(false)
                .WithLogger(logger)
                .Build();

            var stoppedCount = 0;
            audio.Channels.General.Bgm.Stopped += () => stoppedCount++;

            var playTask = audio.PlayExclusive(audio.Channels.General.Bgm, "bgm-a").Loop().StartAsync().AsTask();
            while (!playTask.IsCompleted)
            {
                yield return null;
            }

            playTask.GetAwaiter().GetResult();

            UnityEngine.Object.Destroy(AudioTestInspect.GetBackend(audio).Host);
            yield return null;
            yield return null;

            Assert.That(logger.CountAt(LogLevel.Warning), Is.GreaterThanOrEqualTo(1));
            Assert.That(audio.Channels.General.Bgm.IsPlaying, Is.False);
            Assert.That(stoppedCount, Is.EqualTo(1));
            Assert.That(() => audio.Dispose(), Throws.Nothing);
        }

        [UnityTest]
        public IEnumerator Dispose_WhenLeaseThrows_LogsWarningAndContinuesDisposal() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var logger = new RecordingLogger<Audio<TestAudioChannels>>();
                var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader(throwOnDispose: true))
                    .WithDontDestroyOnLoad(false)
                    .WithLogger(logger)
                    .Build();

                await audio.PlayExclusive(audio.Channels.General.Bgm, "bgm-a").Loop().StartAsync();

                Assert.That(() => audio.Dispose(), Throws.Nothing);
                Assert.That(logger.CountAt(LogLevel.Warning), Is.GreaterThanOrEqualTo(1));
            });
    }
}
