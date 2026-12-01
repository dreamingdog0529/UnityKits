#nullable enable
using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    /// <summary>
    /// アドレス経由の BGM 切り替えで、失敗・競合・破棄が割り込んだときの振る舞いを確かめる。
    /// </summary>
    public class AudioOrderingTests
    {
        private ControllableAudioAssetSource _source = null!;
        private AudioService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _source = new ControllableAudioAssetSource();
            _service = new AudioService(_source);
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
        }

        [UnityTest]
        public IEnumerator FailedSwitch_PreservesCurrentBgm()
        {
            yield return _service.PlayBgmAsync("bgm-main").ToCoroutine();
            _source.FailOn("bgm-next");

            Exception? caught = null;
            _service.PlayBgmAsync("bgm-next").Forget(error => caught = error);
            yield return null;

            Assert.That(caught, Is.TypeOf<InvalidOperationException>());
            Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Not.Null);
            Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-main"));
            Assert.That(_service.IsBgmPlaying.CurrentValue, Is.True);
            Assert.That(_source.ReleasedCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator StaleCompletion_DoesNotOverrideNewerSwitch()
        {
            _source.PendOn("bgm-a");
            var staleTask = _service.PlayBgmAsync("bgm-a");
            yield return _service.PlayBgmAsync("bgm-b").ToCoroutine();

            _source.Complete("bgm-a");
            yield return staleTask.ToCoroutine();

            Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Not.Null);
            Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-b"));
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator StopBgm_PendingAcquire_DoesNotStartPlayback()
        {
            _source.PendOn("bgm-a");
            var pendingTask = _service.PlayBgmAsync("bgm-a");
            _service.StopBgm();

            _source.Complete("bgm-a");
            yield return pendingTask.ToCoroutine();

            Assert.That(_service.IsBgmPlaying.CurrentValue, Is.False);
            Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Null);
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Dispose_DuringAcquire_ReleasesLateLease()
        {
            _source.PendOn("bgm-a");
            var pendingTask = _service.PlayBgmAsync("bgm-a");
            _service.Dispose();

            Exception? caught = null;
            pendingTask.Forget(error => caught = error);
            _source.Complete("bgm-a");
            yield return null;
            yield return null;

            Assert.That(caught, Is.TypeOf<ObjectDisposedException>());
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
        }
    }
}
