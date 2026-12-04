using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioPlaybackTests
    {
        private const float VolumeTolerance = 0.001f;
        private const float LongClipDurationSeconds = 2f;
        private const int NonLoopingCompletionDelayMilliseconds = 1200;

        private Audio<TestAudioChannels> _audio = null!;

        [SetUp]
        public void SetUp()
        {
            _audio = new Audio<TestAudioChannels>(new FakeAudioClipLoader(), new AudioOptions { DontDestroyOnLoad = false });
        }

        [TearDown]
        public void TearDown()
        {
            _audio.Dispose();
        }

        private AudioDefinition Exclusive(string address, float volume = 1f) => new(_audio.Channels.General.Bgm, address, AudioPlaybackMode.Exclusive, volume: volume, loop: true);

        private AudioDefinition Overlapping(string address, bool loop = false) => new(_audio.Channels.General.Se, address, AudioPlaybackMode.Overlapping, loop: loop);

        [UnityTest]
        public IEnumerator ExclusiveVolume_ReflectsToPropertyAndPlayingSource() =>
            UniTask.ToCoroutine(async () =>
            {
                var bgm = _audio.Channels.General.Bgm;
                bgm.SetVolume(0.4f);
                Assert.That(bgm.Volume.CurrentValue, Is.EqualTo(0.4f).Within(VolumeTolerance));

                await _audio.PlayAsync(Exclusive("bgm-a"));
                var source = AudioTestInspect.FindSourceWithClip(_audio.Engine.Host, bgm.CurrentClip.CurrentValue);
                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.4f).Within(VolumeTolerance));

                bgm.SetVolume(0.7f);
                Assert.That(source.volume, Is.EqualTo(0.7f).Within(VolumeTolerance));
            });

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
            UniTask.ToCoroutine(async () =>
            {
                var bgm = _audio.Channels.General.Bgm;
                bgm.SetVolume(0.3f);

                await _audio.PlayAsync(Exclusive("bgm-a"));
                Assert.That(bgm.IsPlaying.CurrentValue, Is.True);
                Assert.That(bgm.CurrentClip.CurrentValue, Is.Not.Null);
                Assert.That(bgm.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-a"));
                var source = AudioTestInspect.FindSourceWithClip(_audio.Engine.Host, bgm.CurrentClip.CurrentValue);
                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.3f).Within(VolumeTolerance));

                await _audio.PlayAsync(Exclusive("bgm-b"));
                Assert.That(bgm.IsPlaying.CurrentValue, Is.True);
                Assert.That(bgm.CurrentClip.CurrentValue, Is.Not.Null);
                Assert.That(bgm.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-b"));

                _audio.Stop(bgm);
                Assert.That(bgm.IsPlaying.CurrentValue, Is.False);
                Assert.That(bgm.CurrentClip.CurrentValue, Is.Null);
                Assert.That(_audio.Engine.TryGetDeckSources(bgm, out var sourceA, out var sourceB), Is.True);
                Assert.That(sourceA!.clip, Is.Null);
                Assert.That(sourceB!.clip, Is.Null);
            });

        [UnityTest]
        public IEnumerator PlayExclusive_AppliesDefinitionVolume() =>
            UniTask.ToCoroutine(async () =>
            {
                await _audio.PlayAsync(Exclusive("bgm-a", volume: 0.5f));
                var source = AudioTestInspect.FindSourceWithClip(_audio.Engine.Host, _audio.Channels.General.Bgm.CurrentClip.CurrentValue);

                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.5f).Within(VolumeTolerance));
            });

        [UnityTest]
        public IEnumerator PlayOverlapping_NotifiesAndAssignsPoolSource() =>
            UniTask.ToCoroutine(async () =>
            {
                var se = _audio.Channels.General.Se;
                AudioClip? notified = null;
                using var subscription = se.Played.Subscribe(played => notified = played);

                se.SetVolume(0.6f);
                await _audio.PlayAsync(Overlapping("se-tap"));
                await UniTask.Yield();

                Assert.That(notified, Is.Not.Null);
                Assert.That(notified!.name, Is.EqualTo("se-tap"));

                var assigned = false;
                foreach (var source in _audio.Engine.PooledSources)
                {
                    if (source.clip == notified && Mathf.Approximately(source.volume, 0.6f))
                    {
                        assigned = true;
                    }
                }

                Assert.That(assigned, Is.True);
            });

        [UnityTest]
        public IEnumerator PlayExclusive_NotifiesPlayed() =>
            UniTask.ToCoroutine(async () =>
            {
                AudioClip? notified = null;
                using var subscription = _audio.Channels.General.Bgm.Played.Subscribe(played => notified = played);

                await _audio.PlayAsync(Exclusive("bgm-a"));

                Assert.That(notified, Is.Not.Null);
                Assert.That(notified!.name, Is.EqualTo("bgm-a"));
            });

        [UnityTest]
        public IEnumerator PlayOverlapping_IsPlayingAndDriverFollowPlaybackLifecycle() =>
            UniTask.ToCoroutine(async () =>
            {
                var se = _audio.Channels.General.Se;
                Assert.That(se.IsPlaying.CurrentValue, Is.False);
                Assert.That(_audio.Engine.Driver.enabled, Is.False);

                await _audio.PlayAsync(Overlapping("se-tap"));
                Assert.That(se.IsPlaying.CurrentValue, Is.True);
                Assert.That(_audio.Engine.Driver.enabled, Is.True);

                await UniTask.Delay(NonLoopingCompletionDelayMilliseconds);
                Assert.That(se.IsPlaying.CurrentValue, Is.False);
                Assert.That(_audio.Engine.Driver.enabled, Is.False);
            });

        [UnityTest]
        public IEnumerator VoicePool_PrefersStealingOldestNonLoopingOverLooping_AndLogsWarning() =>
            UniTask.ToCoroutine(async () =>
            {
                var logger = new RecordingLogger<Audio<TestAudioChannels>>();
                using var audio = new Audio<TestAudioChannels>(new FakeAudioClipLoader(durationSeconds: LongClipDurationSeconds), new AudioOptions { PooledSourceCount = 2, DontDestroyOnLoad = false }, logger);
                var se = audio.Channels.General.Se;

                await audio.PlayAsync(new AudioDefinition(se, "se-loop", AudioPlaybackMode.Overlapping, loop: true));
                await audio.PlayAsync(new AudioDefinition(se, "se-oneshot", AudioPlaybackMode.Overlapping, loop: false));
                await audio.PlayAsync(new AudioDefinition(se, "se-new", AudioPlaybackMode.Overlapping, loop: false));

                var clipNames = new[] { audio.Engine.PooledSources[0].clip!.name, audio.Engine.PooledSources[1].clip!.name };
                Assert.That(clipNames, Does.Contain("se-loop"));
                Assert.That(clipNames, Does.Contain("se-new"));
                Assert.That(clipNames, Does.Not.Contain("se-oneshot"));
                Assert.That(logger.CountAt(LogLevel.Warning), Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator VoicePool_WhenAllVoicesLooping_StealsOldestOverall_AndLogsWarning() =>
            UniTask.ToCoroutine(async () =>
            {
                var logger = new RecordingLogger<Audio<TestAudioChannels>>();
                using var audio = new Audio<TestAudioChannels>(new FakeAudioClipLoader(durationSeconds: LongClipDurationSeconds), new AudioOptions { PooledSourceCount = 2, DontDestroyOnLoad = false }, logger);
                var se = audio.Channels.General.Se;

                await audio.PlayAsync(new AudioDefinition(se, "loop-1", AudioPlaybackMode.Overlapping, loop: true));
                await audio.PlayAsync(new AudioDefinition(se, "loop-2", AudioPlaybackMode.Overlapping, loop: true));
                await audio.PlayAsync(new AudioDefinition(se, "loop-3", AudioPlaybackMode.Overlapping, loop: true));

                var clipNames = new[] { audio.Engine.PooledSources[0].clip!.name, audio.Engine.PooledSources[1].clip!.name };
                Assert.That(clipNames, Does.Contain("loop-2"));
                Assert.That(clipNames, Does.Contain("loop-3"));
                Assert.That(clipNames, Does.Not.Contain("loop-1"));
                Assert.That(logger.CountAt(LogLevel.Warning), Is.EqualTo(1));
            });

        [Test]
        public void PlayAsync_NullDefinition_Throws()
        {
            Assert.That(() => _audio.PlayAsync(null!), Throws.TypeOf<ArgumentNullException>());
        }
    }
}
