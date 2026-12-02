#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public class AudioOrderingTests
    {
        private ControllableAudioAssetSource _source = null!;
        private AudioService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _source = new ControllableAudioAssetSource();
            _service = new AudioService(_source);
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
        }

        [UnityTest]
        public IEnumerator ConcurrentSeAcquire_SameAddress_KeepsOneLease()
        {
            var source = new PerCallPendingSource();
            var service = new AudioService(source);
            try
            {
                var first = service.PlaySeAsync("se-x");
                var second = service.PlaySeAsync("se-x");
                source.CompleteAll();
                yield return first.ToCoroutine();
                yield return second.ToCoroutine();

                Assert.That(source.AcquireCount, Is.EqualTo(2));
                Assert.That(source.ReleasedCount, Is.EqualTo(1));

                yield return service.PlaySeAsync("se-x").ToCoroutine();
                Assert.That(source.AcquireCount, Is.EqualTo(2));
            }
            finally
            {
                service.Dispose();
            }
            Assert.That(source.ReleasedCount, Is.EqualTo(2));
        }

        private sealed class PerCallPendingSource : IAudioAssetSource
        {
            private readonly List<UniTaskCompletionSource<IAudioClipLease>> _pending = new List<UniTaskCompletionSource<IAudioClipLease>>();

            public int AcquireCount { get; private set; }
            public int ReleasedCount { get; private set; }

            public UniTask<IAudioClipLease> AcquireAsync(string address, CancellationToken cancellation = default)
            {
                AcquireCount++;
                var completion = new UniTaskCompletionSource<IAudioClipLease>();
                _pending.Add(completion);
                return completion.Task;
            }

            public void CompleteAll()
            {
                foreach (var completion in _pending)
                    completion.TrySetResult(new Lease(this));
                _pending.Clear();
            }

            private sealed class Lease : IAudioClipLease
            {
                private readonly PerCallPendingSource _owner;
                private AudioClip? _clip;

                public Lease(PerCallPendingSource owner)
                {
                    _owner = owner;
                    _clip = AudioTestTone.Create(440f, 0.5f, "se-x");
                }

                public AudioClip Clip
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
            yield return _service.PlayBgmAsync("bgm-main").ToCoroutine();
            _source.FailOn("bgm-next");

            Exception? caught = null;
            _service.PlayBgmAsync("bgm-next").Forget(error => caught = error);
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
            var staleTask = _service.PlayBgmAsync("bgm-a");
            yield return _service.PlayBgmAsync("bgm-b").ToCoroutine();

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
            var pendingTask = _service.PlayBgmAsync("bgm-a");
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
            var pendingTask = _service.PlayBgmAsync("bgm-a");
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
