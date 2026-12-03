using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioServiceTests
    {
        private AudioService _service = null!;
        private GameObject _host = null!;

        [SetUp]
        public void SetUp()
        {
            _service = AudioTestHost.Create(new FakeAssetLoader(), out _host);
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
            UnityEngine.Object.Destroy(_host);
        }

        [Test]
        public void SetBgmVolume_ReflectsToPropertyAndSource()
        {
            _service.SetBgmVolume(0.4f);

            Assert.That(_service.BgmVolume.CurrentValue, Is.EqualTo(0.4f));
            Assert.That(_service.BgmSource.volume, Is.EqualTo(0.4f));
        }

        [Test]
        public void SetBgmVolume_ClampsToRange()
        {
            _service.SetBgmVolume(1.5f);
            Assert.That(_service.BgmVolume.CurrentValue, Is.EqualTo(1f));

            _service.SetBgmVolume(-0.5f);
            Assert.That(_service.BgmVolume.CurrentValue, Is.EqualTo(0f));
        }

        [Test]
        public void AudioTestTone_TailDecaysTowardSilence()
        {
            var clip = AudioTestTone.Create(440f, 0.25f);
            var samples = new float[clip.samples];
            clip.GetData(samples, 0);

            var headMax = 0f;
            for (var i = 0; i < samples.Length / 10; i++)
                headMax = Mathf.Max(headMax, Mathf.Abs(samples[i]));
            var tailMax = 0f;
            for (var i = samples.Length - samples.Length / 10; i < samples.Length; i++)
                tailMax = Mathf.Max(tailMax, Mathf.Abs(samples[i]));

            Assert.That(tailMax, Is.LessThan(headMax * 0.2f));
            Assert.That(Mathf.Abs(samples[samples.Length - 1]), Is.LessThan(0.01f));
        }

        [Test]
        public void SetSeVolume_ClampsToRange()
        {
            _service.SetSeVolume(1.5f);
            Assert.That(_service.SeVolume.CurrentValue, Is.EqualTo(1f));

            _service.SetSeVolume(-0.5f);
            Assert.That(_service.SeVolume.CurrentValue, Is.EqualTo(0f));
        }

        [UnityTest]
        public IEnumerator PlayBgm_StartsReplacesAndStops() =>
            UniTask.ToCoroutine(async () =>
            {
                _service.SetBgmVolume(0.3f);

                await _service.PlayBgmAsync("bgm-a");
                Assert.That(_service.IsBgmPlaying.CurrentValue, Is.True);
                Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Not.Null);
                Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-a"));
                Assert.That(_service.BgmSource.clip, Is.SameAs(_service.CurrentBgmClip.CurrentValue));
                Assert.That(_service.BgmSource.volume, Is.EqualTo(0.3f), "再生開始時に現在の音量がソースへ反映される");

                await _service.PlayBgmAsync("bgm-b");
                Assert.That(_service.IsBgmPlaying.CurrentValue, Is.True);
                Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Not.Null);
                Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-b"));
                Assert.That(_service.BgmSource.clip, Is.SameAs(_service.CurrentBgmClip.CurrentValue));

                _service.StopBgm();
                Assert.That(_service.IsBgmPlaying.CurrentValue, Is.False);
                Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Null);
                Assert.That(_service.BgmSource.clip, Is.Null);
            });

        [UnityTest]
        public IEnumerator PlaySe_NotifiesAndAssignsPoolSource() =>
            UniTask.ToCoroutine(async () =>
            {
                AudioClip? notified = null;
                using var subscription = _service.SePlayed.Subscribe(played => notified = played);

                _service.SetSeVolume(0.6f);
                await _service.PlaySeAsync("se-tap");
                await UniTask.Yield();

                Assert.That(notified, Is.Not.Null, "SE の再生がストリームで通知される");
                Assert.That(notified!.name, Is.EqualTo("se-tap"));

                var assigned = false;
                foreach (var source in _service.SeSources)
                {
                    if (source.clip == notified && source.volume.Equals(0.6f))
                        assigned = true;
                }

                Assert.That(assigned, Is.True, "プールのソースにクリップと現在の SE 音量が設定される");
            });

        [UnityTest]
        public IEnumerator PlayBgm_NotifiesBgmPlayed() =>
            UniTask.ToCoroutine(async () =>
            {
                AudioClip? notified = null;
                using var subscription = _service.BgmPlayed.Subscribe(played => notified = played);

                await _service.PlayBgmAsync("bgm-a");

                Assert.That(notified, Is.Not.Null);
                Assert.That(notified!.name, Is.EqualTo("bgm-a"));
            });

        [UnityTest]
        public IEnumerator PlaySe_IsSePlayingFollowsPlayback() =>
            UniTask.ToCoroutine(async () =>
            {
                Assert.That(_service.IsSePlaying.CurrentValue, Is.False);

                await _service.PlaySeAsync("se-tap");
                Assert.That(_service.IsSePlaying.CurrentValue, Is.True);

                await UniTask.Delay(1200);
                Assert.That(_service.IsSePlaying.CurrentValue, Is.False);
            });

        [Test]
        public void PlaySe_EmptyAddress_Throws()
        {
            var task = _service.PlaySeAsync("");
            Assert.That(() => task.GetAwaiter().GetResult(), Throws.TypeOf<ArgumentException>());
        }

        [Test]
        public void PlayBgm_EmptyAddress_Throws()
        {
            var task = _service.PlayBgmAsync("");
            Assert.That(() => task.GetAwaiter().GetResult(), Throws.TypeOf<ArgumentException>());
        }
    }
}
