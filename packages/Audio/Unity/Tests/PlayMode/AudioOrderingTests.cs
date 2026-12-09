using System;
using System.Collections;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioOrderingTests
    {
        private ControllableAudioResourceLoader _loader = null!;
        private RecordingLogger<Audio<TestAudioChannels>> _logger = null!;
        private Audio<TestAudioChannels> _audio = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new ControllableAudioResourceLoader();
            _logger = new RecordingLogger<Audio<TestAudioChannels>>();
            _audio = UnityAudio
                .Create<TestAudioChannels>(_loader)
                .WithDontDestroyOnLoad(false)
                .WithLogger(_logger)
                .Build();
        }

        [TearDown]
        public void TearDown()
        {
            _audio.Dispose();
        }

        [UnityTest]
        public IEnumerator FailedSwitch_PreservesCurrentExclusiveAndLogsError() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();
                _loader.FailOn("bgm-next");

                Exception? caught = null;
                try
                {
                    await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-next").Loop().StartAsync();
                }
                catch (Exception ex)
                {
                    caught = ex;
                }

                var bgm = _audio.Channels.General.Bgm;
                Assert.That(caught, Is.TypeOf<InvalidOperationException>());
                Assert.That(bgm.CurrentAddress, Is.EqualTo("bgm-main"));
                Assert.That(bgm.IsPlaying, Is.True);
                Assert.That(_loader.ReleasedCount, Is.EqualTo(0));
                Assert.That(_logger.CountAt(LogLevel.Error), Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator StaleCompletion_DoesNotOverrideNewerSwitch() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                _loader.PendOn("bgm-a");
                var staleTask = _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-a").Loop().StartAsync().AsTask();
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-b").Loop().StartAsync();

                _loader.Complete("bgm-a");
                await staleTask;

                var bgm = _audio.Channels.General.Bgm;
                Assert.That(bgm.CurrentAddress, Is.EqualTo("bgm-b"));
                Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator Stop_PendingLoad_DoesNotStartPlayback() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                _loader.PendOn("bgm-a");
                var pendingTask = _audio
                    .PlayExclusive(_audio.Channels.General.Bgm, "bgm-a")
                    .Loop()
                    .StartAsync()
                    .AsTask();
                _audio.Stop(_audio.Channels.General.Bgm);

                _loader.Complete("bgm-a");
                await pendingTask;

                var bgm = _audio.Channels.General.Bgm;
                Assert.That(bgm.IsPlaying, Is.False);
                Assert.That(bgm.CurrentAddress, Is.Null);
                Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator Dispose_DuringLoad_ThrowsObjectDisposedAndReleasesLateLease() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                _loader.PendOn("bgm-a");
                var pendingTask = _audio
                    .PlayExclusive(_audio.Channels.General.Bgm, "bgm-a")
                    .Loop()
                    .StartAsync()
                    .AsTask();
                _audio.Dispose();

                _loader.Complete("bgm-a");

                Exception? caught = null;
                try
                {
                    await pendingTask;
                }
                catch (Exception ex)
                {
                    caught = ex;
                }

                Assert.That(caught, Is.TypeOf<ObjectDisposedException>());
                Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator Stop_PendingOverlappingLoad_DoesNotStartPlaybackAndReleasesLease() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                _loader.PendOn("se-a");
                var pendingTask = _audio
                    .PlayOverlapping(_audio.Channels.General.Se, "se-a")
                    .Loop()
                    .StartAsync()
                    .AsTask();
                _audio.Stop(_audio.Channels.General.Se);

                _loader.Complete("se-a");
                await pendingTask;

                var se = _audio.Channels.General.Se;
                Assert.That(se.IsPlaying, Is.False);
                Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator StopAll_PendingOverlappingLoad_DoesNotStartPlaybackAndReleasesLease() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                _loader.PendOn("se-a");
                var pendingTask = _audio
                    .PlayOverlapping(_audio.Channels.General.Se, "se-a")
                    .Loop()
                    .StartAsync()
                    .AsTask();
                _audio.StopAll();

                _loader.Complete("se-a");
                await pendingTask;

                var se = _audio.Channels.General.Se;
                Assert.That(se.IsPlaying, Is.False);
                Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
            });
    }
}
