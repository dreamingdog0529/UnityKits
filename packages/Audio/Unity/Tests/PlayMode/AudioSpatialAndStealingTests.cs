using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioSpatialAndStealingTests
    {
        private const float PositionTolerance = 0.001f;
        private const float SettingTolerance = 0.001f;
        private const float ShortClipDurationSeconds = 0.25f;
        private const float CompletionTimeoutSeconds = 5f;

        private FakeAudioResourceLoader _loader = null!;
        private Audio<TestAudioChannels> _audio = null!;

        private sealed class FixedPositionSource : IAudioPositionSource
        {
            private readonly AudioPosition _position;

            public FixedPositionSource(Vector3 position) => _position = position.ToAudioPosition();

            public bool TryGetPosition(out AudioPosition position)
            {
                position = _position;
                return true;
            }
        }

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

        [UnityTest]
        public IEnumerator AudioPlaybackHandle_IndividualLoopStop_DoesNotAffectOtherVoices_AndUpdatesIsAlive() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var se = _audio.Channels.General.Se;
                var first = await _audio.PlayOverlapping(se, "se-loop-1").Loop().StartAsync();
                var second = await _audio.PlayOverlapping(se, "se-loop-2").Loop().StartAsync();

                Assert.That(first.IsValid, Is.True);
                Assert.That(first.IsAlive, Is.True);
                Assert.That(second.IsValid, Is.True);
                Assert.That(second.IsAlive, Is.True);
                Assert.That(se.IsPlaying, Is.True);

                first.Stop();

                Assert.That(first.IsAlive, Is.False);
                Assert.That(second.IsAlive, Is.True);
                Assert.That(se.IsPlaying, Is.True);

                second.Stop();

                Assert.That(second.IsAlive, Is.False);
                Assert.That(se.IsPlaying, Is.False);
            });

        [UnityTest]
        public IEnumerator AudioPlaybackHandle_StaleAfterStop_StopAndSetPositionAreNoOps() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(1)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var backend = AudioTestInspect.GetBackend(audio);
                var se = audio.Channels.General.Se;

                var first = await audio.PlayOverlapping(se, "se-first").Loop().StartAsync();
                first.Stop();
                Assert.That(first.IsAlive, Is.False);

                var expectedPosition = new Vector3(5f, 1f, -2f);
                var second = await audio
                    .PlayOverlapping(se, "se-second")
                    .Loop()
                    .AtPosition(expectedPosition)
                    .StartAsync();

                Assert.That(second.IsAlive, Is.True);

                Assert.That(() => first.Stop(), Throws.Nothing);
                Assert.That(() => first.SetPosition(new Vector3(99f, 99f, 99f)), Throws.Nothing);

                Assert.That(second.IsAlive, Is.True);
                Assert.That(se.IsPlaying, Is.True);
                AssertVectorEquals(backend.PooledSources[0].transform.position, expectedPosition);
            });

        [UnityTest]
        public IEnumerator AudioPlaybackHandle_ExclusiveStop_StopsExclusivePlayback() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var bgm = _audio.Channels.General.Bgm;
                var handle = await _audio.PlayExclusive(bgm, "bgm-main").Loop().StartAsync();

                Assert.That(handle.IsValid, Is.True);
                Assert.That(handle.IsAlive, Is.True);
                Assert.That(bgm.IsPlaying, Is.True);

                handle.Stop();

                Assert.That(handle.IsAlive, Is.False);
                Assert.That(bgm.IsPlaying, Is.False);
                Assert.That(bgm.CurrentAddress, Is.Null);
                Assert.That(() => handle.Stop(), Throws.Nothing);
                Assert.That(() => handle.SetPosition(Vector3.one), Throws.Nothing);
            });

        [UnityTest]
        public IEnumerator Spatial3D_AtPosition_ConfiguresChildSourceAndResetsTo2DOnReuse() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(1)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var backend = AudioTestInspect.GetBackend(audio);
                var se = audio.Channels.General.Se;
                var targetPosition = new Vector3(10f, 2f, -4f);

                var spatialHandle = await audio
                    .PlayOverlapping(se, "se-3d")
                    .Loop()
                    .AtPosition(targetPosition)
                    .StartAsync();

                var source = backend.PooledSources[0];
                Assert.That(source.gameObject, Is.Not.SameAs(backend.Host));
                Assert.That(source.transform.parent, Is.SameAs(backend.Host.transform));
                AssertVectorEquals(source.transform.position, targetPosition);
                Assert.That(source.spatialBlend, Is.EqualTo(1f).Within(SettingTolerance));
                Assert.That(source.dopplerLevel, Is.EqualTo(0f).Within(SettingTolerance));

                spatialHandle.Stop();

                var twoDHandle = await audio.PlayOverlapping(se, "se-2d").Loop().StartAsync();
                Assert.That(twoDHandle.IsAlive, Is.True);
                Assert.That(source.spatialBlend, Is.EqualTo(0f).Within(SettingTolerance));
            });

        [UnityTest]
        public IEnumerator Spatial3D_FollowTransform_TracksInLateUpdate_AndContinuesAtLastPositionAfterEmitterDestroyed()
        {
            var loader = new FakeAudioResourceLoader();
            using var audio = UnityAudio
                .Create<TestAudioChannels>(loader)
                .WithPooledSourceCount(1)
                .WithDontDestroyOnLoad(false)
                .Build();
            var backend = AudioTestInspect.GetBackend(audio);
            var se = audio.Channels.General.Se;
            var stoppedCount = 0;
            se.Stopped += () => stoppedCount++;

            var emitter = new GameObject("TestEmitter");
            try
            {
                var initialPosition = new Vector3(1f, 2f, 3f);
                var movedPosition = new Vector3(7f, 8f, 9f);
                emitter.transform.position = initialPosition;

                var playTask = audio
                    .PlayOverlapping(se, "se-follow")
                    .Loop()
                    .Follow(emitter.transform)
                    .StartAsync()
                    .AsTask();
                while (!playTask.IsCompleted)
                {
                    yield return null;
                }

                var handle = playTask.GetAwaiter().GetResult();
                var source = backend.PooledSources[0];

                Assert.That(handle.IsAlive, Is.True);
                AssertVectorEquals(source.transform.position, initialPosition);
                Assert.That(source.spatialBlend, Is.EqualTo(1f).Within(SettingTolerance));

                emitter.transform.position = movedPosition;
                yield return null;

                AssertVectorEquals(source.transform.position, movedPosition);

                UnityEngine.Object.Destroy(emitter);
                emitter = null;
                yield return null;
                yield return null;

                Assert.That(handle.IsAlive, Is.True);
                Assert.That(se.IsPlaying, Is.True);
                AssertVectorEquals(source.transform.position, movedPosition);

                handle.Stop();

                Assert.That(handle.IsAlive, Is.False);
                Assert.That(se.IsPlaying, Is.False);
                Assert.That(stoppedCount, Is.EqualTo(1));
                Assert.That(loader.ReleasedCount, Is.EqualTo(1));
            }
            finally
            {
                if (emitter != null)
                {
                    UnityEngine.Object.Destroy(emitter);
                }
            }
        }

        [UnityTest]
        public IEnumerator Spatial3D_FollowTransform_OneShotAfterEmitterDestroyed_CompletesAndReleasesLease()
        {
            var loader = new FakeAudioResourceLoader(durationSeconds: ShortClipDurationSeconds);
            using var audio = UnityAudio
                .Create<TestAudioChannels>(loader)
                .WithPooledSourceCount(1)
                .WithDontDestroyOnLoad(false)
                .Build();
            var se = audio.Channels.General.Se;

            var emitter = new GameObject("TestOneShotEmitter");
            try
            {
                emitter.transform.position = new Vector3(4f, 5f, 6f);
                var playTask = audio
                    .PlayOverlapping(se, "se-oneshot-follow")
                    .Follow(emitter.transform)
                    .StartAsync()
                    .AsTask();
                while (!playTask.IsCompleted)
                {
                    yield return null;
                }

                var handle = playTask.GetAwaiter().GetResult();
                UnityEngine.Object.Destroy(emitter);
                emitter = null;

                var deadline = Time.realtimeSinceStartup + CompletionTimeoutSeconds;
                while (handle.IsAlive && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }

                Assert.That(handle.IsAlive, Is.False);
                Assert.That(se.IsPlaying, Is.False);
                Assert.That(loader.ReleasedCount, Is.EqualTo(1));
            }
            finally
            {
                if (emitter != null)
                {
                    UnityEngine.Object.Destroy(emitter);
                }
            }
        }

        [UnityTest]
        public IEnumerator Spatial3D_SetPosition_UpdatesActiveVoicePosition() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(1)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var backend = AudioTestInspect.GetBackend(audio);
                var se = audio.Channels.General.Se;

                var handle = await audio
                    .PlayOverlapping(se, "se-movable")
                    .Loop()
                    .AtPosition(new Vector3(1f, 0f, 0f))
                    .StartAsync();

                var updatedPosition = new Vector3(12f, -3f, 5f);
                handle.SetPosition(updatedPosition);

                AssertVectorEquals(backend.PooledSources[0].transform.position, updatedPosition);
            });

        [UnityTest]
        public IEnumerator VoiceStealing_WhenPoolFull_StealsLowestPriorityVoice() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(2)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var se = audio.Channels.General.Se;

                var high = await audio.PlayOverlapping(se, "se-high").Loop().WithPriority(10).StartAsync();
                var low = await audio.PlayOverlapping(se, "se-low").Loop().WithPriority(1).StartAsync();

                var incoming = await audio.PlayOverlapping(se, "se-mid").Loop().WithPriority(5).StartAsync();

                Assert.That(incoming.IsValid, Is.True);
                Assert.That(incoming.IsAlive, Is.True);
                Assert.That(high.IsAlive, Is.True);
                Assert.That(low.IsAlive, Is.False);
            });

        [UnityTest]
        public IEnumerator VoiceStealing_WhenSamePriority_StealsFarthest3DVoiceFromListener() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var listener = new FixedPositionSource(Vector3.zero);
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(2)
                    .WithListenerPositionSource(listener)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var se = audio.Channels.General.Se;

                var near = await audio
                    .PlayOverlapping(se, "se-near")
                    .Loop()
                    .WithPriority(5)
                    .AtPosition(new Vector3(2f, 0f, 0f))
                    .StartAsync();
                var far = await audio
                    .PlayOverlapping(se, "se-far")
                    .Loop()
                    .WithPriority(5)
                    .AtPosition(new Vector3(50f, 0f, 0f))
                    .StartAsync();

                var incoming = await audio
                    .PlayOverlapping(se, "se-incoming")
                    .Loop()
                    .WithPriority(5)
                    .AtPosition(new Vector3(10f, 0f, 0f))
                    .StartAsync();

                Assert.That(incoming.IsValid, Is.True);
                Assert.That(incoming.IsAlive, Is.True);
                Assert.That(near.IsAlive, Is.True);
                Assert.That(far.IsAlive, Is.False);
            });

        [UnityTest]
        public IEnumerator VoiceStealing_WhenAllVoicesHaveHigherPriority_ReturnsInvalidHandleWithoutStealing() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var loader = new FakeAudioResourceLoader();
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(loader)
                    .WithPooledSourceCount(2)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var se = audio.Channels.General.Se;

                var first = await audio.PlayOverlapping(se, "se-high-1").Loop().WithPriority(10).StartAsync();
                var second = await audio.PlayOverlapping(se, "se-high-2").Loop().WithPriority(10).StartAsync();

                var rejected = await audio.PlayOverlapping(se, "se-low").Loop().WithPriority(1).StartAsync();

                Assert.That(rejected, Is.EqualTo(AudioPlaybackHandle.Invalid));
                Assert.That(rejected.IsValid, Is.False);
                Assert.That(rejected.IsAlive, Is.False);
                Assert.That(first.IsAlive, Is.True);
                Assert.That(second.IsAlive, Is.True);
                Assert.That(loader.ReleasedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator VoiceStealing_StolenVoiceHandle_BecomesDeadAndDoesNotStopNewVoice() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(1)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var backend = AudioTestInspect.GetBackend(audio);
                var se = audio.Channels.General.Se;

                var stolen = await audio
                    .PlayOverlapping(se, "se-old")
                    .Loop()
                    .WithPriority(1)
                    .AtPosition(new Vector3(1f, 0f, 0f))
                    .StartAsync();

                var replacementPosition = new Vector3(20f, 0f, 0f);
                var replacement = await audio
                    .PlayOverlapping(se, "se-new")
                    .Loop()
                    .WithPriority(10)
                    .AtPosition(replacementPosition)
                    .StartAsync();

                Assert.That(stolen.IsAlive, Is.False);
                Assert.That(replacement.IsAlive, Is.True);

                Assert.That(() => stolen.Stop(), Throws.Nothing);
                Assert.That(() => stolen.SetPosition(new Vector3(99f, 0f, 0f)), Throws.Nothing);

                Assert.That(replacement.IsAlive, Is.True);
                Assert.That(se.IsPlaying, Is.True);
                AssertVectorEquals(backend.PooledSources[0].transform.position, replacementPosition);
            });

        [UnityTest]
        public IEnumerator NullAudioBackend_PlaysStopsAndDisposesWithoutException_ReturningInvalidHandle() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = new Audio<TestAudioChannels>(new NullAudioBackend());
                var bgm = audio.Channels.General.Bgm;
                var se = audio.Channels.General.Se;

                var exclusiveHandle = await audio.PlayExclusive(bgm, "bgm-null").Loop().StartAsync();
                var overlappingHandle = await audio
                    .PlayOverlapping(se, "se-null")
                    .AtPosition(new Vector3(1f, 2f, 3f))
                    .StartAsync();

                Assert.That(exclusiveHandle, Is.EqualTo(AudioPlaybackHandle.Invalid));
                Assert.That(exclusiveHandle.IsValid, Is.False);
                Assert.That(exclusiveHandle.IsAlive, Is.False);
                Assert.That(overlappingHandle, Is.EqualTo(AudioPlaybackHandle.Invalid));
                Assert.That(overlappingHandle.IsValid, Is.False);
                Assert.That(overlappingHandle.IsAlive, Is.False);

                Assert.That(() => exclusiveHandle.Stop(), Throws.Nothing);
                Assert.That(() => overlappingHandle.SetPosition(Vector3.zero), Throws.Nothing);
                Assert.That(() => audio.Stop(bgm), Throws.Nothing);
                Assert.That(() => audio.StopAll(), Throws.Nothing);
                Assert.That(() => audio.Dispose(), Throws.Nothing);
            });

        [UnityTest]
        public IEnumerator Spatial3D_SettingsReflectionAndResetOn2DReuse() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(1)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var backend = AudioTestInspect.GetBackend(audio);
                var se = audio.Channels.General.Se;
                var settings = AudioSpatialSettings
                    .ThreeDimensional.WithDistance(2f, 40f)
                    .WithRolloffMode(AudioRolloffMode.Linear)
                    .WithSpread(90f)
                    .WithDopplerLevel(0.5f);

                var spatialHandle = await audio
                    .PlayOverlapping(se, "se-3d-full")
                    .Loop()
                    .AtPosition(new Vector3(3f, 4f, 5f))
                    .WithSpatialSettings(settings)
                    .StartAsync();

                var source = backend.PooledSources[0];
                Assert.That(source.spatialBlend, Is.EqualTo(1f).Within(SettingTolerance));
                Assert.That(source.minDistance, Is.EqualTo(2f).Within(SettingTolerance));
                Assert.That(source.maxDistance, Is.EqualTo(40f).Within(SettingTolerance));
                Assert.That(source.rolloffMode, Is.EqualTo(UnityEngine.AudioRolloffMode.Linear));
                Assert.That(source.spread, Is.EqualTo(90f).Within(SettingTolerance));
                Assert.That(source.dopplerLevel, Is.EqualTo(0.5f).Within(SettingTolerance));

                spatialHandle.Stop();

                var twoDHandle = await audio.PlayOverlapping(se, "se-2d-reset").Loop().StartAsync();
                Assert.That(twoDHandle.IsAlive, Is.True);
                AssertVectorEquals(source.transform.position, Vector3.zero);
                Assert.That(source.spatialBlend, Is.EqualTo(0f).Within(SettingTolerance));
                Assert.That(
                    source.minDistance,
                    Is.EqualTo(AudioSpatialSettings.DefaultMinDistance).Within(SettingTolerance)
                );
                Assert.That(
                    source.maxDistance,
                    Is.EqualTo(AudioSpatialSettings.DefaultMaxDistance).Within(SettingTolerance)
                );
                Assert.That(source.rolloffMode, Is.EqualTo(UnityEngine.AudioRolloffMode.Logarithmic));
                Assert.That(source.spread, Is.EqualTo(AudioSpatialSettings.DefaultSpread).Within(SettingTolerance));
                Assert.That(
                    source.dopplerLevel,
                    Is.EqualTo(AudioSpatialSettings.DefaultDopplerLevel).Within(SettingTolerance)
                );
            });

        [UnityTest]
        public IEnumerator Handle_FollowThenSetPosition_DetachesFollow()
        {
            using var audio = UnityAudio
                .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                .WithPooledSourceCount(1)
                .WithDontDestroyOnLoad(false)
                .Build();
            var backend = AudioTestInspect.GetBackend(audio);
            var se = audio.Channels.General.Se;
            var emitter = new GameObject("DetachEmitter");
            try
            {
                emitter.transform.position = new Vector3(1f, 0f, 0f);
                var playTask = audio
                    .PlayOverlapping(se, "se-detach")
                    .Loop()
                    .Follow(emitter.transform)
                    .StartAsync()
                    .AsTask();
                while (!playTask.IsCompleted)
                {
                    yield return null;
                }

                var handle = playTask.GetAwaiter().GetResult();
                var fixedPos = new Vector3(15f, 2f, -3f);
                handle.SetPosition(fixedPos);

                emitter.transform.position = new Vector3(100f, 100f, 100f);
                yield return null;

                AssertVectorEquals(backend.PooledSources[0].transform.position, fixedPos);
            }
            finally
            {
                UnityEngine.Object.Destroy(emitter);
            }
        }

        [UnityTest]
        public IEnumerator Handle_Exclusive_SameAddressReuseAndSwitchInvalidation() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var bgm = _audio.Channels.General.Bgm;
                var stoppedCount = 0;
                bgm.Stopped += () => stoppedCount++;

                var first = await _audio.PlayExclusive(bgm, "bgm-a").Loop().StartAsync();
                var reused = await _audio.PlayExclusive(bgm, "bgm-a").Loop().StartAsync();

                Assert.That(reused, Is.EqualTo(first));
                Assert.That(first.IsAlive, Is.True);

                var switched = await _audio.PlayExclusive(bgm, "bgm-b").Loop().StartAsync();
                Assert.That(first.IsAlive, Is.False);
                Assert.That(switched.IsAlive, Is.True);

                first.Stop();
                Assert.That(switched.IsAlive, Is.True);
                Assert.That(bgm.IsPlaying, Is.True);

                switched.Stop();
                Assert.That(switched.IsAlive, Is.False);
                Assert.That(bgm.IsPlaying, Is.False);
                Assert.That(stoppedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator Handle_PausedVoice_RemainsAliveUntilStopped() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var se = _audio.Channels.General.Se;
                var handle = await _audio.PlayOverlapping(se, "se-pause").Loop().StartAsync();

                using (se.PauseScope())
                {
                    Assert.That(handle.IsAlive, Is.True);
                }

                Assert.That(handle.IsAlive, Is.True);
                handle.Stop();
                Assert.That(handle.IsAlive, Is.False);
            });

        [UnityTest]
        public IEnumerator VoiceStealing_PriorityTakesPrecedenceOverLooping() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(2)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var se = audio.Channels.General.Se;

                var highNonLoop = await audio.PlayOverlapping(se, "se-high-nonloop").WithPriority(10).StartAsync();
                var lowLoop = await audio.PlayOverlapping(se, "se-low-loop").Loop().WithPriority(-5).StartAsync();

                var midIncoming = await audio.PlayOverlapping(se, "se-mid").Loop().WithPriority(0).StartAsync();

                Assert.That(midIncoming.IsValid, Is.True);
                Assert.That(midIncoming.IsAlive, Is.True);
                Assert.That(highNonLoop.IsAlive, Is.True);
                Assert.That(lowLoop.IsAlive, Is.False);
            });

        [UnityTest]
        public IEnumerator VoiceStealing_SamePriority_PrefersNonLoopingOverLooping() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(2)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var se = audio.Channels.General.Se;

                var looping = await audio.PlayOverlapping(se, "se-loop").Loop().WithPriority(5).StartAsync();
                var nonLooping = await audio.PlayOverlapping(se, "se-oneshot").WithPriority(5).StartAsync();

                var incoming = await audio.PlayOverlapping(se, "se-in").Loop().WithPriority(5).StartAsync();

                Assert.That(incoming.IsAlive, Is.True);
                Assert.That(looping.IsAlive, Is.True);
                Assert.That(nonLooping.IsAlive, Is.False);
            });

        [UnityTest]
        public IEnumerator VoiceStealing_CrossChannel_NotifiesStolenChannelStopped() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(1)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var se = audio.Channels.General.Se;
                var bgm = audio.Channels.General.Bgm;
                var seStoppedCount = 0;
                se.Stopped += () => seStoppedCount++;

                var stolen = await audio.PlayOverlapping(se, "se-low").Loop().WithPriority(0).StartAsync();
                Assert.That(se.IsPlaying, Is.True);

                var incoming = await audio.PlayOverlapping(bgm, "bgm-high").Loop().WithPriority(5).StartAsync();

                Assert.That(incoming.IsAlive, Is.True);
                Assert.That(stolen.IsAlive, Is.False);
                Assert.That(se.IsPlaying, Is.False);
                Assert.That(seStoppedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator VoiceStealing_SamePriority_2DProtectedOverFar3D() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var listener = new FixedPositionSource(Vector3.zero);
                using var audio = UnityAudio
                    .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                    .WithPooledSourceCount(2)
                    .WithListenerPositionSource(listener)
                    .WithDontDestroyOnLoad(false)
                    .Build();
                var se = audio.Channels.General.Se;

                var twoD = await audio.PlayOverlapping(se, "se-2d").Loop().WithPriority(5).StartAsync();
                var far3D = await audio
                    .PlayOverlapping(se, "se-far-3d")
                    .Loop()
                    .WithPriority(5)
                    .AtPosition(new Vector3(30f, 0f, 0f))
                    .StartAsync();

                var incoming = await audio.PlayOverlapping(se, "se-in").Loop().WithPriority(5).StartAsync();

                Assert.That(incoming.IsAlive, Is.True);
                Assert.That(twoD.IsAlive, Is.True);
                Assert.That(far3D.IsAlive, Is.False);
            });

        [UnityTest]
        public IEnumerator VoiceStealing_DefaultAudioListener_AutoDetectsListenerPosition() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var listenerGo = new GameObject("AutoDetectedAudioListener");
                listenerGo.transform.position = new Vector3(100f, 0f, 0f);
                listenerGo.AddComponent<AudioListener>();
                try
                {
                    using var audio = UnityAudio
                        .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                        .WithPooledSourceCount(2)
                        .WithDontDestroyOnLoad(false)
                        .Build();
                    var se = audio.Channels.General.Se;

                    var near = await audio
                        .PlayOverlapping(se, "se-near-listener")
                        .Loop()
                        .WithPriority(5)
                        .AtPosition(new Vector3(102f, 0f, 0f))
                        .StartAsync();
                    var far = await audio
                        .PlayOverlapping(se, "se-far-listener")
                        .Loop()
                        .WithPriority(5)
                        .AtPosition(new Vector3(0f, 0f, 0f))
                        .StartAsync();

                    var incoming = await audio.PlayOverlapping(se, "se-in").Loop().WithPriority(5).StartAsync();

                    Assert.That(incoming.IsAlive, Is.True);
                    Assert.That(near.IsAlive, Is.True);
                    Assert.That(far.IsAlive, Is.False);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(listenerGo);
                }
            });

        [UnityTest]
        public IEnumerator VoiceStealing_WithListenerTransform_StealsFarthestVoice() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                var listenerGo = new GameObject("ExplicitListenerTransform");
                listenerGo.transform.position = new Vector3(50f, 0f, 0f);
                try
                {
                    using var audio = UnityAudio
                        .Create<TestAudioChannels>(new FakeAudioResourceLoader())
                        .WithPooledSourceCount(2)
                        .WithListenerTransform(listenerGo.transform)
                        .WithDontDestroyOnLoad(false)
                        .Build();
                    var se = audio.Channels.General.Se;

                    var near = await audio
                        .PlayOverlapping(se, "se-near-tr")
                        .Loop()
                        .WithPriority(5)
                        .AtPosition(new Vector3(52f, 0f, 0f))
                        .StartAsync();
                    var far = await audio
                        .PlayOverlapping(se, "se-far-tr")
                        .Loop()
                        .WithPriority(5)
                        .AtPosition(new Vector3(0f, 0f, 0f))
                        .StartAsync();

                    var incoming = await audio.PlayOverlapping(se, "se-in").Loop().WithPriority(5).StartAsync();

                    Assert.That(incoming.IsAlive, Is.True);
                    Assert.That(near.IsAlive, Is.True);
                    Assert.That(far.IsAlive, Is.False);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(listenerGo);
                }
            });

        private static void AssertVectorEquals(Vector3 actual, Vector3 expected)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(PositionTolerance));
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(PositionTolerance));
            Assert.That(actual.z, Is.EqualTo(expected.z).Within(PositionTolerance));
        }
    }
}
