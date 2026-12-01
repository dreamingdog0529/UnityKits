#nullable enable
using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Assets;
using UnityKits.Audio.Adapters;

namespace UnityKits.Audio.Tests
{
    /// <summary>
    /// Assets 連携アダプタが、共有ローダのリースをクリップのリースへ正しく橋渡しすることを確かめる。
    /// </summary>
    public class SharedAssetLoaderAudioAssetSourceTests
    {
        [UnityTest]
        public IEnumerator AcquireAsync_ReturnsClipFromSharedLoader()
        {
            var loader = new FakeSharedAssetLoader();
            var source = new SharedAssetLoaderAudioAssetSource(loader);
            IAudioClipLease? lease = null;
            yield return source.AcquireAsync("bgm-main").ToCoroutine(result => lease = result);
            Assert.That(lease, Is.Not.Null);
            Assert.That(loader.AcquireCount, Is.EqualTo(1));
            Assert.That(lease!.Clip, Is.SameAs(loader.LastClip));
            lease.Dispose();
            loader.Dispose();
        }

        [UnityTest]
        public IEnumerator LeaseDispose_ReleasesUnderlyingLease()
        {
            var loader = new FakeSharedAssetLoader();
            var source = new SharedAssetLoaderAudioAssetSource(loader);
            IAudioClipLease? lease = null;
            yield return source.AcquireAsync("bgm-main").ToCoroutine(result => lease = result);
            lease!.Dispose();
            Assert.That(loader.LeaseDisposed, Is.True);
            Assert.Throws<ObjectDisposedException>(() => _ = lease.Clip);
            loader.Dispose();
        }

        private sealed class FakeSharedAssetLoader : ISharedAssetLoader
        {
            private readonly System.Collections.Generic.List<AudioClip> _clips = new System.Collections.Generic.List<AudioClip>();

            public int AcquireCount { get; private set; }
            public bool LeaseDisposed { get; private set; }
            public AudioClip? LastClip { get; private set; }
            public int LoadedCount => 0;

            public UniTask<T> LoadAsync<T>(string address, CancellationToken cancellation = default)
                where T : UnityEngine.Object
            {
                var clip = AudioTestTone.Create(440f, 0.5f, address);
                LastClip = clip as AudioClip;
                if (clip is AudioClip audioClip)
                    _clips.Add(audioClip);
                return UniTask.FromResult((T)(UnityEngine.Object)clip);
            }

            public async UniTask<IAssetLease<T>> AcquireAsync<T>(string address, CancellationToken cancellation = default)
                where T : UnityEngine.Object
            {
                AcquireCount++;
                var asset = await LoadAsync<T>(address, cancellation);
                return new FakeLease<T>(asset, () => LeaseDisposed = true);
            }

            public bool Release<T>(string address)
                where T : UnityEngine.Object => false;

            public void ReleaseAll() { }

            public void Dispose()
            {
                foreach (var clip in _clips)
                {
                    if (clip != null)
                        UnityEngine.Object.Destroy(clip);
                }
                _clips.Clear();
            }

            private sealed class FakeLease<T> : IAssetLease<T>
                where T : UnityEngine.Object
            {
                private readonly Action _onDispose;
                private bool _disposed;

                public FakeLease(T asset, Action onDispose)
                {
                    Asset = asset;
                    _onDispose = onDispose;
                }

                public T Asset { get; }

                public void Dispose()
                {
                    if (_disposed)
                        return;
                    _disposed = true;
                    _onDispose();
                    if (Asset is AudioClip clip)
                        UnityEngine.Object.Destroy(clip);
                }
            }
        }
    }
}
