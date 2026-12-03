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
        private GameObject _host = null!;

        [SetUp]
        public void SetUp()
        {
            _source = new ControllableAssetLoader();
            _service = AudioTestHost.Create(_source, out _host);
            _bgm = AudioTestHost.CreateChannel();
            _se = AudioTestHost.CreateChannel();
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
                var first = service.PlaySeAsync(_se, "se-x");
                var second = service.PlaySeAsync(_se, "se-x");
                source.CompleteAll();
                yield return first.ToCoroutine();
                yield return second.ToCoroutine();

                Assert.That(source.AcquireCount, Is.EqualTo(2));
                Assert.That(source.ReleasedCount, Is.EqualTo(1));

                yield return service.PlaySeAsync(_se, "se-x").ToCoroutine();
                Assert.That(source.AcquireCount, Is.EqualTo(2));
            }
            finally
            {
                service.Dispose();
                UnityEngine.Object.Destroy(host);
            }
            Assert.That(source.ReleasedCount, Is.EqualTo(2));
        }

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
            yield return _service.PlayBgmAsync(_bgm, "bgm-main").ToCoroutine();
            _source.FailOn("bgm-next");

            Exception? caught = null;
            _service.PlayBgmAsync(_bgm, "bgm-next").Forget(error => caught = error);
            yield return null;

            Assert.That(caught, Is.TypeOf<InvalidOperationException>());
            Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Not.Null);
            Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-main"));
            Assert.That(_service.IsBgmPlaying.CurrentValue, Is.True);
            Assert.That(_source.ReleasedCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator StaleCompletion_DoesNotOverrideNewerSwitch()
        {
            _source.PendOn("bgm-a");
            var staleTask = _service.PlayBgmAsync(_bgm, "bgm-a");
            yield return _service.PlayBgmAsync(_bgm, "bgm-b").ToCoroutine();

            _source.Complete("bgm-a");
            yield return staleTask.ToCoroutine();

            Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Not.Null);
            Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-b"));
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator StopBgm_PendingAcquire_DoesNotStartPlayback()
        {
            _source.PendOn("bgm-a");
            var pendingTask = _service.PlayBgmAsync(_bgm, "bgm-a");
            _service.StopBgm();

            _source.Complete("bgm-a");
            yield return pendingTask.ToCoroutine();

            Assert.That(_service.IsBgmPlaying.CurrentValue, Is.False);
            Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Null);
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Dispose_DuringAcquire_ReleasesLateLease()
        {
            _source.PendOn("bgm-a");
            var pendingTask = _service.PlayBgmAsync(_bgm, "bgm-a");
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
