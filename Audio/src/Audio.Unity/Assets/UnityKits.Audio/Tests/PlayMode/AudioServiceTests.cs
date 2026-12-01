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
    /// <summary>
    /// オーディオサービスのテスト。実音声アセットは無いため、生成クリップで代替する。
    /// </summary>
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
