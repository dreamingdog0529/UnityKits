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
        private AudioChannelNode _bgm = null!;
        private AudioChannelNode _se = null!;
        private AudioDefinitionRegistry _definitions = null!;

        [SetUp]
        public void SetUp()
        {
            _service = AudioTestHost.Create(new FakeAssetLoader(), out _host);
            _bgm = AudioTestHost.CreateChannel();
            _se = AudioTestHost.CreateChannel();
            _definitions = new AudioDefinitionRegistry();
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
            UnityEngine.Object.Destroy(_host);
        }

        private AudioDefinition Stream(string address, float volume = 1f) => _definitions.Define(_bgm, address, AudioPlaybackMode.Stream, volume: volume, loop: true);

        private AudioDefinition Pooled(string address) => _definitions.Define(_se, address, AudioPlaybackMode.Pooled);

        [UnityTest]
        public IEnumerator StreamVolume_ReflectsToPropertyAndPlayingSource() =>
            UniTask.ToCoroutine(async () =>
            {
                var state = _service.GetChannel(_bgm);
                state.SetVolume(0.4f);
                Assert.That(state.Volume.CurrentValue, Is.EqualTo(0.4f));

                await _service.PlayAsync(Stream("bgm-a"));
                var source = AudioTestHost.FindSourceWithClip(_host, _service.GetPlayback(_bgm).CurrentClip.CurrentValue);
                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.4f));

                state.SetVolume(0.7f);
                Assert.That(source.volume, Is.EqualTo(0.7f), "再生中のソースへ即時に反映される");
            });

        [Test]
        public void StreamVolume_ClampsToRange()
        {
            var state = _service.GetChannel(_bgm);

            state.SetVolume(1.5f);
            Assert.That(state.Volume.CurrentValue, Is.EqualTo(1f));

            state.SetVolume(-0.5f);
            Assert.That(state.Volume.CurrentValue, Is.EqualTo(0f));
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
        public void PooledVolume_ClampsToRange()
        {
            var state = _service.GetChannel(_se);

            state.SetVolume(1.5f);
            Assert.That(state.Volume.CurrentValue, Is.EqualTo(1f));

            state.SetVolume(-0.5f);
            Assert.That(state.Volume.CurrentValue, Is.EqualTo(0f));
        }

        [UnityTest]
        public IEnumerator PlayStream_StartsReplacesAndStops() =>
            UniTask.ToCoroutine(async () =>
            {
                var playback = _service.GetPlayback(_bgm);
                _service.GetChannel(_bgm).SetVolume(0.3f);

                await _service.PlayAsync(Stream("bgm-a"));
                Assert.That(playback.IsPlaying.CurrentValue, Is.True);
                Assert.That(playback.CurrentClip.CurrentValue, Is.Not.Null);
                Assert.That(playback.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-a"));
                var source = AudioTestHost.FindSourceWithClip(_host, playback.CurrentClip.CurrentValue);
                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.3f), "再生開始時に現在の音量がソースへ反映される");

                await _service.PlayAsync(Stream("bgm-b"));
                Assert.That(playback.IsPlaying.CurrentValue, Is.True);
                Assert.That(playback.CurrentClip.CurrentValue, Is.Not.Null);
                Assert.That(playback.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-b"));

                _service.Stop(_bgm);
                Assert.That(playback.IsPlaying.CurrentValue, Is.False);
                Assert.That(playback.CurrentClip.CurrentValue, Is.Null);
                foreach (var deckSource in _service.GetDeckSources(_bgm))
                {
                    Assert.That(deckSource.clip, Is.Null);
                }
            });

        [UnityTest]
        public IEnumerator PlayStream_AppliesDefinitionVolume() =>
            UniTask.ToCoroutine(async () =>
            {
                await _service.PlayAsync(Stream("bgm-a", volume: 0.5f));
                var source = AudioTestHost.FindSourceWithClip(_host, _service.GetPlayback(_bgm).CurrentClip.CurrentValue);

                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.5f));
            });

        [UnityTest]
        public IEnumerator PlayPooled_NotifiesAndAssignsPoolSource() =>
            UniTask.ToCoroutine(async () =>
            {
                var playback = _service.GetPlayback(_se);
                AudioClip? notified = null;
                using var subscription = playback.Played.Subscribe(played => notified = played);

                _service.GetChannel(_se).SetVolume(0.6f);
                await _service.PlayAsync(Pooled("se-tap"));
                await UniTask.Yield();

                Assert.That(notified, Is.Not.Null, "再生がチャンネルの面で通知される");
                Assert.That(notified!.name, Is.EqualTo("se-tap"));

                var assigned = false;
                foreach (var source in _service.PooledSources)
                {
                    if (source.clip == notified && source.volume.Equals(0.6f))
                        assigned = true;
                }

                Assert.That(assigned, Is.True, "プールのソースにクリップと現在の音量が設定される");
            });

        [UnityTest]
        public IEnumerator PlayStream_NotifiesPlayed() =>
            UniTask.ToCoroutine(async () =>
            {
                AudioClip? notified = null;
                using var subscription = _service.GetPlayback(_bgm).Played.Subscribe(played => notified = played);

                await _service.PlayAsync(Stream("bgm-a"));

                Assert.That(notified, Is.Not.Null);
                Assert.That(notified!.name, Is.EqualTo("bgm-a"));
            });

        [UnityTest]
        public IEnumerator PlayPooled_IsPlayingFollowsPlayback() =>
            UniTask.ToCoroutine(async () =>
            {
                var playback = _service.GetPlayback(_se);
                Assert.That(playback.IsPlaying.CurrentValue, Is.False);

                await _service.PlayAsync(Pooled("se-tap"));
                Assert.That(playback.IsPlaying.CurrentValue, Is.True);

                await UniTask.Delay(1200);
                Assert.That(playback.IsPlaying.CurrentValue, Is.False);
            });

        [Test]
        public void Define_EmptyAddress_Throws()
        {
            Assert.That(() => _definitions.Define(_se, "", AudioPlaybackMode.Pooled), Throws.TypeOf<ArgumentException>());
            Assert.That(() => _definitions.Define(_bgm, "", AudioPlaybackMode.Stream), Throws.TypeOf<ArgumentException>());
        }

        [Test]
        public void PlayAsync_NullDefinition_Throws()
        {
            Assert.That(() => _service.PlayAsync(null!), Throws.TypeOf<ArgumentNullException>());
        }
    }
}
