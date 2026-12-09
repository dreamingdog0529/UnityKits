using System.Collections;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioPlaybackTests
    {
        private const float VolumeTolerance = 0.001f;

        private FakeAudioResourceLoader _loader = null!;
        private Audio<TestAudioChannels> _audio = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeAudioResourceLoader();
            _audio = UnityAudio.Create<TestAudioChannels>(_loader).WithDontDestroyOnLoad(false).Build();
        }

        [TearDown]
        public void TearDown()
        {
            _audio.Dispose();
        }

        [Test]
        public void AudioTestTone_TailDecaysTowardSilence()
        {
            var clip = AudioTestTone.Create(440f, 0.25f);
            try
            {
                var samples = new float[clip.samples];
                clip.GetData(samples, 0);

                var headMax = 0f;
                for (var i = 0; i < samples.Length / 10; i++)
                {
                    headMax = Mathf.Max(headMax, Mathf.Abs(samples[i]));
                }

                var tailMax = 0f;
                for (var i = samples.Length - (samples.Length / 10); i < samples.Length; i++)
                {
                    tailMax = Mathf.Max(tailMax, Mathf.Abs(samples[i]));
                }

                Assert.That(tailMax, Is.LessThan(headMax * 0.2f));
                Assert.That(Mathf.Abs(samples[samples.Length - 1]), Is.LessThan(0.01f));
            }
            finally
            {
                UnityEngine.Object.Destroy(clip);
            }
        }

        [UnityTest]
        public IEnumerator PlayExclusive_StartsReplacesAndStops() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var backend = AudioTestInspect.GetBackend(_audio);
                var bgm = _audio.Channels.General.Bgm;
                bgm.SetVolume(0.3f);

                await _audio.PlayExclusive(bgm, "bgm-a").Loop().StartAsync();
                Assert.That(bgm.IsPlaying, Is.True);
                Assert.That(bgm.CurrentAddress, Is.EqualTo("bgm-a"));
                var source = AudioTestInspect.FindSourceWithClipName(backend.Host, "bgm-a");
                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.3f).Within(VolumeTolerance));

                await _audio.PlayExclusive(bgm, "bgm-b").Loop().StartAsync();
                Assert.That(bgm.IsPlaying, Is.True);
                Assert.That(bgm.CurrentAddress, Is.EqualTo("bgm-b"));

                _audio.Stop(bgm);
                Assert.That(bgm.IsPlaying, Is.False);
                Assert.That(bgm.CurrentAddress, Is.Null);
                Assert.That(backend.TryGetDeckSources(bgm, out var sourceA, out var sourceB), Is.True);
                Assert.That(sourceA!.resource, Is.Null);
                Assert.That(sourceB!.resource, Is.Null);
            });

        [UnityTest]
        public IEnumerator VoicePool_StealsOldestVoiceAndReleasesStolenLease() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var loader = new FakeAudioResourceLoader(durationSeconds: 2f);
                var logger = new RecordingLogger<Audio<TestAudioChannels>>();
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(loader)
                    .WithPooledSourceCount(2)
                    .WithDontDestroyOnLoad(false)
                    .WithLogger(logger)
                    .Build();

                await audio.PlayOverlapping(audio.Channels.General.Se, "se-1").Loop().StartAsync();
                await audio.PlayOverlapping(audio.Channels.General.Se, "se-2").Loop().StartAsync();
                await audio.PlayOverlapping(audio.Channels.General.Se, "se-3").Loop().StartAsync();

                Assert.That(logger.CountAt(LogLevel.Warning), Is.EqualTo(1));
                Assert.That(loader.ReleasedCount, Is.EqualTo(1));
            });
    }
}
