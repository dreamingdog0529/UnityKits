using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.AssetLoading;
using UnityKits.Audio.AssetLoading;
using UnityKits.Audio.Unity;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioAddressTests
    {
        private FakeAudioClipLoader _loader = null!;
        private Audio<TestAudioChannels> _audio = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeAudioClipLoader();
            _audio = UnityAudio.Create<TestAudioChannels>(_loader).WithDontDestroyOnLoad(false).Build();
        }

        [TearDown]
        public void TearDown()
        {
            _audio.Dispose();
        }

        [UnityTest]
        public IEnumerator PlayExclusiveByAddress_LoadsLeaseFromLoader() =>
            UniTask.ToCoroutine(async () =>
            {
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();

                var bgm = _audio.Channels.General.Bgm;
                Assert.That(_loader.LoadCount, Is.EqualTo(1));
                Assert.That(bgm.CurrentAddress, Is.EqualTo("bgm-main"));
                Assert.That(bgm.IsPlaying, Is.True);
            });

        [UnityTest]
        public IEnumerator PlayExclusiveByAddress_SameAddress_DoesNotReload() =>
            UniTask.ToCoroutine(async () =>
            {
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();

                Assert.That(_loader.LoadCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator PlayExclusiveByAddress_Switch_ReleasesPreviousLease() =>
            UniTask.ToCoroutine(async () =>
            {
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-next").Loop().StartAsync();

                Assert.That(_loader.LoadCount, Is.EqualTo(2));
                Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
                Assert.That(_audio.Channels.General.Bgm.CurrentAddress, Is.EqualTo("bgm-next"));
            });

        [UnityTest]
        public IEnumerator AssetLoadingIntegration_DeduplicatesAndReleasesWhenStopped() =>
            UniTask.ToCoroutine(async () =>
            {
                var backend = new FakeAudioAssetBackend();
                using var assetLoader = new AssetLoader(backend);
                using var audio = assetLoader.CreateAudio<TestAudioChannels>().WithDontDestroyOnLoad(false).Build();

                backend.PendOn("se-tap");
                var t1 = audio.PlayOverlapping(audio.Channels.General.Se, "se-tap").Loop().StartAsync().AsTask();
                var t2 = audio.PlayOverlapping(audio.Channels.General.Se, "se-tap").Loop().StartAsync().AsTask();

                Assert.That(backend.BackendLoadCount, Is.EqualTo(1));
                backend.Complete("se-tap");
                await t1;
                await t2;

                await audio.PlayOverlapping(audio.Channels.General.Se, "se-tap").Loop().StartAsync();
                Assert.That(backend.BackendLoadCount, Is.EqualTo(1));
                Assert.That(assetLoader.LoadedCount, Is.EqualTo(1));

                audio.Stop(audio.Channels.General.Se);
                Assert.That(assetLoader.LoadedCount, Is.EqualTo(0));
                Assert.That(backend.BackendReleaseCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator Dispose_ReleasesHeldLeases() =>
            UniTask.ToCoroutine(async () =>
            {
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();
                await _audio.PlayOverlapping(_audio.Channels.General.Se, "se-tap").Loop().StartAsync();

                _audio.Dispose();
                Assert.That(_loader.ReleasedCount, Is.EqualTo(2));
            });

        private sealed class FakeAudioAssetBackend : IAssetBackend
        {
            private readonly Dictionary<string, TaskCompletionSource<LoadedAsset<AudioClip>>> _pending = new();

            public int BackendLoadCount { get; private set; }
            public int BackendReleaseCount { get; private set; }

            public void PendOn(string address) =>
                _pending[address] = new TaskCompletionSource<LoadedAsset<AudioClip>>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );

            public void Complete(string address)
            {
                var tcs = _pending[address];
                _pending.Remove(address);
                tcs.TrySetResult(CreateLoaded(address));
            }

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken)
                where T : class
            {
                BackendLoadCount++;
                if (typeof(T) == typeof(AudioClip) && _pending.TryGetValue(address, out var tcs))
                {
                    return ConvertAsync<T>(tcs.Task);
                }

                var loaded = CreateLoaded(address);
                return new ValueTask<LoadedAsset<T>>(
                    new LoadedAsset<T>((T)(object)loaded.Asset, () => ReleaseClip(loaded.Asset))
                );
            }

            private async ValueTask<LoadedAsset<T>> ConvertAsync<T>(Task<LoadedAsset<AudioClip>> task)
                where T : class
            {
                var loaded = await task.ConfigureAwait(true);
                var clip = loaded.Asset;
                return new LoadedAsset<T>((T)(object)clip, () => ReleaseClip(clip));
            }

            private LoadedAsset<AudioClip> CreateLoaded(string address)
            {
                var clip = AudioTestTone.Create(440f, 0.5f, address);
                return new LoadedAsset<AudioClip>(clip, () => ReleaseClip(clip));
            }

            private void ReleaseClip(AudioClip clip)
            {
                BackendReleaseCount++;
                if (clip != null)
                {
                    UnityEngine.Object.Destroy(clip);
                }
            }
        }
    }
}
