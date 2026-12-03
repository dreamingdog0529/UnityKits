using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Assets;

namespace UnityKits.Audio.Tests
{
    public class AudioOrderingTests
    {
        private ControllableAssetLoader _source = null!;
        private AudioService _service = null!;
        private AudioChannelNode _bgm = null!;
        private AudioChannelNode _se = null!;
        private AudioDefinitionRegistry _definitions = null!;
        private GameObject _host = null!;

        [SetUp]
        public void SetUp()
        {
            _source = new ControllableAssetLoader();
            _service = AudioTestHost.Create(_source, out _host);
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

        [UnityTest]
        public IEnumerator ConcurrentSeAcquire_SameAddress_KeepsOneLease()
        {
            var source = new PerCallPendingSource();
            var service = AudioTestHost.Create(source, out var host);
            try
            {
                var pooled = _definitions.Define(_se, "se-x", AudioPlaybackMode.Pooled);
                var first = service.PlayAsync(pooled);
                var second = service.PlayAsync(pooled);
                source.CompleteAll();
                yield return first.ToCoroutine();
                yield return second.ToCoroutine();

                Assert.That(source.AcquireCount, Is.EqualTo(2));
                Assert.That(source.ReleasedCount, Is.EqualTo(1));

                yield return service.PlayAsync(pooled).ToCoroutine();
                Assert.That(source.AcquireCount, Is.EqualTo(2));
            }
            finally
            {
                service.Dispose();
                UnityEngine.Object.Destroy(host);
            }
            Assert.That(source.ReleasedCount, Is.EqualTo(2));
        }

        private AudioDefinition Stream(string address) => _definitions.Define(_bgm, address, AudioPlaybackMode.Stream, loop: true);

        private sealed class PerCallPendingSource : IAssetLoader
        {
            private readonly List<UniTaskCompletionSource<IAssetLease<AudioClip>>> _pending = new List<UniTaskCompletionSource<IAssetLease<AudioClip>>>();

            public int AcquireCount { get; private set; }
            public int ReleasedCount { get; private set; }

            public int LoadedCount => AcquireCount - ReleasedCount;

            public UniTask<IAssetLease<T>> AcquireAsync<T>(string address, CancellationToken cancellation = default)
                where T : UnityEngine.Object
            {
                if (typeof(T) != typeof(AudioClip))
                    throw new NotSupportedException("PerCallPendingSource only provides AudioClip assets");
                AcquireCount++;
                var completion = new UniTaskCompletionSource<IAssetLease<AudioClip>>();
                _pending.Add(completion);
                return AwaitCompletion<T>(completion);
            }

            private static async UniTask<IAssetLease<T>> AwaitCompletion<T>(UniTaskCompletionSource<IAssetLease<AudioClip>> completion)
                where T : UnityEngine.Object
            {
                var lease = await completion.Task;
                return (IAssetLease<T>)(object)lease;
            }

            public void Dispose() { }

            public void CompleteAll()
            {
                foreach (var completion in _pending)
                    completion.TrySetResult(new Lease(this));
                _pending.Clear();
            }

            private sealed class Lease : IAssetLease<AudioClip>
            {
                private readonly PerCallPendingSource _owner;
                private AudioClip? _clip;

                public Lease(PerCallPendingSource owner)
                {
                    _owner = owner;
                    _clip = AudioTestTone.Create(440f, 0.5f, "se-x");
                }

                public AudioClip Asset
                {
                    get
                    {
                        if (_clip is not { } clip)
                            throw new ObjectDisposedException(nameof(Lease));
                        return clip;
                    }
                }

                public void Dispose()
                {
                    if (_clip == null)
                        return;
                    _clip = null;
                    _owner.ReleasedCount++;
                }
            }
        }

        [UnityTest]
        public IEnumerator FailedSwitch_PreservesCurrentBgm()
        {
            yield return _service.PlayAsync(Stream("bgm-main")).ToCoroutine();
            _source.FailOn("bgm-next");

            Exception? caught = null;
            _service.PlayAsync(Stream("bgm-next")).Forget(error => caught = error);
            yield return null;

            Assert.That(caught, Is.TypeOf<InvalidOperationException>());
            var playback = _service.GetPlayback(_bgm);
            Assert.That(playback.CurrentClip.CurrentValue, Is.Not.Null);
            Assert.That(playback.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-main"));
            Assert.That(playback.IsPlaying.CurrentValue, Is.True);
            Assert.That(_source.ReleasedCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator StaleCompletion_DoesNotOverrideNewerSwitch()
        {
            _source.PendOn("bgm-a");
            var staleTask = _service.PlayAsync(Stream("bgm-a"));
            yield return _service.PlayAsync(Stream("bgm-b")).ToCoroutine();

            _source.Complete("bgm-a");
            yield return staleTask.ToCoroutine();

            Assert.That(_service.GetPlayback(_bgm).CurrentClip.CurrentValue, Is.Not.Null);
            Assert.That(_service.GetPlayback(_bgm).CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-b"));
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Stop_PendingAcquire_DoesNotStartPlayback()
        {
            _source.PendOn("bgm-a");
            var pendingTask = _service.PlayAsync(Stream("bgm-a"));
            _service.Stop(_bgm);

            _source.Complete("bgm-a");
            yield return pendingTask.ToCoroutine();

            Assert.That(_service.GetPlayback(_bgm).IsPlaying.CurrentValue, Is.False);
            Assert.That(_service.GetPlayback(_bgm).CurrentClip.CurrentValue, Is.Null);
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Dispose_DuringAcquire_ReleasesLateLease()
        {
            _source.PendOn("bgm-a");
            var pendingTask = _service.PlayAsync(Stream("bgm-a"));
            _service.Dispose();

            Exception? caught = null;
            pendingTask.Forget(error => caught = error);
            _source.Complete("bgm-a");
            yield return null;
            yield return null;

            Assert.That(caught, Is.TypeOf<ObjectDisposedException>());
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
        }
    }
}
