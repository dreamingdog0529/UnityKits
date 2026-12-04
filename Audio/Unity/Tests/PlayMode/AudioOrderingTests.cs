using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine.TestTools;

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
            _audio = new Audio<TestAudioChannels>(_loader, new AudioOptions { DontDestroyOnLoad = false }, _logger);
        }

        [TearDown]
        public void TearDown()
        {
            _audio.Dispose();
        }

        private AudioDefinition Exclusive(string address) => new(_audio.Channels.General.Bgm, address, AudioPlaybackMode.Exclusive, loop: true);

        private AudioDefinition Overlapping(string address) => new(_audio.Channels.General.Se, address, AudioPlaybackMode.Overlapping);

        [UnityTest]
        public IEnumerator ConcurrentOverlappingLoad_SameAddress_CoalescesInFlightLoad()
        {
            _loader.PendOn("se-x");
            var definition = Overlapping("se-x");

            var first = _audio.PlayAsync(definition);
            var second = _audio.PlayAsync(definition);

            Assert.That(_loader.LoadCount, Is.EqualTo(1));

            _loader.Complete("se-x");
            yield return first.ToCoroutine();
            yield return second.ToCoroutine();

            Assert.That(_loader.LoadCount, Is.EqualTo(1));
            Assert.That(_loader.ReleasedCount, Is.EqualTo(0));

            yield return _audio.PlayAsync(definition).ToCoroutine();
            Assert.That(_loader.LoadCount, Is.EqualTo(1));

            _audio.Dispose();
            Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator FailedSwitch_PreservesCurrentExclusiveAndLogsError()
        {
            yield return _audio.PlayAsync(Exclusive("bgm-main")).ToCoroutine();
            _loader.FailOn("bgm-next");

            Exception? caught = null;
            _audio.PlayAsync(Exclusive("bgm-next")).Forget(error => caught = error);
            yield return null;

            var bgm = _audio.Channels.General.Bgm;
            Assert.That(caught, Is.TypeOf<InvalidOperationException>());
            Assert.That(bgm.CurrentClip.CurrentValue, Is.Not.Null);
            Assert.That(bgm.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-main"));
            Assert.That(bgm.IsPlaying.CurrentValue, Is.True);
            Assert.That(_loader.ReleasedCount, Is.EqualTo(0));
            Assert.That(_logger.CountAt(LogLevel.Error), Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator StaleCompletion_DoesNotOverrideNewerSwitch()
        {
            _loader.PendOn("bgm-a");
            var staleTask = _audio.PlayAsync(Exclusive("bgm-a"));
            yield return _audio.PlayAsync(Exclusive("bgm-b")).ToCoroutine();

            _loader.Complete("bgm-a");
            yield return staleTask.ToCoroutine();

            var bgm = _audio.Channels.General.Bgm;
            Assert.That(bgm.CurrentClip.CurrentValue, Is.Not.Null);
            Assert.That(bgm.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-b"));
            Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Stop_PendingLoad_DoesNotStartPlayback()
        {
            _loader.PendOn("bgm-a");
            var pendingTask = _audio.PlayAsync(Exclusive("bgm-a"));
            _audio.Stop(_audio.Channels.General.Bgm);

            _loader.Complete("bgm-a");
            yield return pendingTask.ToCoroutine();

            var bgm = _audio.Channels.General.Bgm;
            Assert.That(bgm.IsPlaying.CurrentValue, Is.False);
            Assert.That(bgm.CurrentClip.CurrentValue, Is.Null);
            Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Dispose_DuringLoad_ThrowsObjectDisposedAndReleasesLateLease()
        {
            _loader.PendOn("bgm-a");
            var pendingTask = _audio.PlayAsync(Exclusive("bgm-a"));
            _audio.Dispose();

            Exception? caught = null;
            pendingTask.Forget(error => caught = error);
            _loader.Complete("bgm-a");
            yield return null;
            yield return null;

            Assert.That(caught, Is.TypeOf<ObjectDisposedException>());
            Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
        }
    }
}
