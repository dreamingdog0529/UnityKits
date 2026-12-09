using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.TestTools;
using UnityKits.AssetLoading;
using UnityKits.Audio.AssetLoading;

namespace UnityKits.Audio.Tests.AssetLoading
{
    [AudioChannels]
    public sealed partial class AssetLoadingAudioChannels
    {
        public sealed partial class GeneralChannel
        {
            public sealed partial class SeChannel { }
        }
    }

    public sealed class AudioAssetLoadingPlayModeTests
    {
        private const int SampleRate = 44100;
        private const int SampleCount = 22050;

        [Test]
        public void Extensions_RejectNullAssetLoader()
        {
            IAssetLoader? nullLoader = null;

            Assert.That(() => nullLoader!.AsAudioResourceLoader(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(
                () => nullLoader!.CreateAudio<AssetLoadingAudioChannels>(),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(() => new AssetLoadingAudioResourceLoader(null!), Throws.TypeOf<ArgumentNullException>());
        }

        [UnityTest]
        public IEnumerator AssetLoadingIntegration_DeduplicatesAndReleasesWhenStopped() =>
            ToCoroutine(async () =>
            {
                var backend = new FakeAudioAssetBackend();
                using var assetLoader = new AssetLoader(backend);
                using var audio = assetLoader
                    .CreateAudio<AssetLoadingAudioChannels>()
                    .WithDontDestroyOnLoad(false)
                    .Build();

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

        private static IEnumerator ToCoroutine(Func<Task> action)
        {
            var task = action();
            while (!task.IsCompleted)
            {
                yield return null;
            }

            if (task.IsFaulted && task.Exception is not null)
            {
                ExceptionDispatchInfo.Capture(task.Exception.GetBaseException()).Throw();
            }
        }

        private sealed class FakeAudioAssetBackend : IAssetBackend
        {
            private readonly Dictionary<string, TaskCompletionSource<LoadedAsset<AudioResource>>> _pending = new();

            public int BackendLoadCount { get; private set; }
            public int BackendReleaseCount { get; private set; }

            public void PendOn(string address) =>
                _pending[address] = new TaskCompletionSource<LoadedAsset<AudioResource>>(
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
                if (
                    (typeof(T) == typeof(AudioResource) || typeof(T) == typeof(AudioClip))
                    && _pending.TryGetValue(address, out var tcs)
                )
                {
                    return ConvertAsync<T>(tcs.Task);
                }

                var loaded = CreateLoaded(address);
                return new ValueTask<LoadedAsset<T>>(
                    new LoadedAsset<T>((T)(object)loaded.Asset, () => ReleaseResource(loaded.Asset))
                );
            }

            private async ValueTask<LoadedAsset<T>> ConvertAsync<T>(Task<LoadedAsset<AudioResource>> task)
                where T : class
            {
                var loaded = await task.ConfigureAwait(true);
                var resource = loaded.Asset;
                return new LoadedAsset<T>((T)(object)resource, () => ReleaseResource(resource));
            }

            private LoadedAsset<AudioResource> CreateLoaded(string address)
            {
                var clip = AudioClip.Create(address, SampleCount, 1, SampleRate, false);
                return new LoadedAsset<AudioResource>(clip, () => ReleaseResource(clip));
            }

            private void ReleaseResource(AudioResource resource)
            {
                BackendReleaseCount++;
                if (resource != null)
                {
                    UnityEngine.Object.Destroy(resource);
                }
            }
        }
    }
}
