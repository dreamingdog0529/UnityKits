using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Audio.Tests.EditMode
{
    public sealed class AudioOptionsTests
    {
        private const int TestClipSampleCount = 128;
        private const int TestClipSampleRate = 44100;

        private sealed class StubClipLoader : IAudioClipLoader
        {
            public UniTask<AudioClipLease> LoadAsync(string address, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class RecordingDisposable : IDisposable
        {
            public int DisposeCount { get; private set; }

            public void Dispose() => DisposeCount++;
        }

        [Test]
        public void Defaults_MatchDesign()
        {
            var options = new AudioOptions();
            Assert.That(options.PooledSourceCount, Is.EqualTo(8));
            Assert.That(options.DontDestroyOnLoad, Is.True);
        }

        [Test]
        public void AudioConstructor_RejectsNullLoader()
        {
            Assert.That(() => new Audio<EditModeAudioChannels>(null!), Throws.TypeOf<ArgumentNullException>());
        }

        [Test]
        public void AudioConstructor_RejectsNonPositivePooledSourceCount()
        {
            var loader = new StubClipLoader();

            Assert.That(() => new Audio<EditModeAudioChannels>(loader, new AudioOptions { PooledSourceCount = 0 }), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new Audio<EditModeAudioChannels>(loader, new AudioOptions { PooledSourceCount = -2 }), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void AudioClipLease_RejectsNullClip_AndDisposesHandle()
        {
            Assert.That(() => new AudioClipLease(null!), Throws.TypeOf<ArgumentNullException>());

            var clip = AudioClip.Create("lease-test", TestClipSampleCount, 1, TestClipSampleRate, false);
            try
            {
                var handle = new RecordingDisposable();
                var lease = new AudioClipLease(clip, handle);
                Assert.That(lease.Clip, Is.SameAs(clip));

                lease.Dispose();
                Assert.That(handle.DisposeCount, Is.EqualTo(1));

                var unowned = new AudioClipLease(clip);
                Assert.That(() => unowned.Dispose(), Throws.Nothing);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clip);
            }
        }
    }
}
