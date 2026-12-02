#nullable enable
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

        [SetUp]
        public void SetUp()
        {
            _service = new AudioService(new FakeAudioAssetSource());
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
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
                var clipA = AudioTestTone.Create(440f, 2f, "BgmA");
                var clipB = AudioTestTone.Create(660f, 2f, "BgmB");
                try
                {
                    _service.SetBgmVolume(0.3f);

                    await _service.PlayBgmAsync(clipA);
                    Assert.That(_service.IsBgmPlaying.CurrentValue, Is.True);
                    Assert.That(_service.CurrentBgmClip.CurrentValue, Is.SameAs(clipA));
                    Assert.That(_service.BgmSource.clip, Is.SameAs(clipA));
                    Assert.That(_service.BgmSource.volume, Is.EqualTo(0.3f), "再生開始時に現在の音量がソースへ反映される");

                    await _service.PlayBgmAsync(clipB);
                    Assert.That(_service.IsBgmPlaying.CurrentValue, Is.True);
                    Assert.That(_service.CurrentBgmClip.CurrentValue, Is.SameAs(clipB));
                    Assert.That(_service.BgmSource.clip, Is.SameAs(clipB));

                    _service.StopBgm();
                    Assert.That(_service.IsBgmPlaying.CurrentValue, Is.False);
                    Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Null);
                    Assert.That(_service.BgmSource.clip, Is.Null);
                }
                finally
                {
                    UnityEngine.Object.Destroy(clipA);
                    UnityEngine.Object.Destroy(clipB);
                }
            });

        [UnityTest]
        public IEnumerator PlaySe_NotifiesAndAssignsPoolSource() =>
            UniTask.ToCoroutine(async () =>
            {
                var clip = AudioTestTone.Create(880f, 1f, "Se");
                try
                {
                    AudioClip? notified = null;
                    using var subscription = _service.SePlayed.Subscribe(played => notified = played);

                    _service.SetSeVolume(0.6f);
                    _service.PlaySe(clip);
                    await UniTask.Yield();

                    Assert.That(notified, Is.SameAs(clip), "SE の再生がストリームで通知される");

                    var assigned = false;
                    foreach (var source in _service.SeSources)
                    {
                        if (source.clip == clip && source.volume.Equals(0.6f))
                            assigned = true;
                    }

                    Assert.That(assigned, Is.True, "プールのソースにクリップと現在の SE 音量が設定される");
                }
                finally
                {
                    UnityEngine.Object.Destroy(clip);
                }
            });

        [Test]
        public void PlaySe_NullClip_Throws()
        {
            Assert.That(() => _service.PlaySe(null!), Throws.TypeOf<ArgumentNullException>());
        }
    }
}
