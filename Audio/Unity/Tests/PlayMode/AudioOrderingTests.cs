using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine.TestTools;
using UnityKits.Audio.Unity;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioOrderingTests
    {
        private ControllableAudioClipLoader _loader = null!;
        private RecordingLogger<Audio<TestAudioChannels>> _logger = null!;
        private Audio<TestAudioChannels> _audio = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new ControllableAudioClipLoader();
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
            UniTask.ToCoroutine(async () =>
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
            UniTask.ToCoroutine(async () =>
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
            UniTask.ToCoroutine(async () =>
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
            UniTask.ToCoroutine(async () =>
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
    }
}
