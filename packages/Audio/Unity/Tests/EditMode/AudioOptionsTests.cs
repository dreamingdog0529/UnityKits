using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Audio.Tests.EditMode
{
    public sealed class AudioOptionsTests
    {
        private const int TestClipSampleCount = 128;
        private const int TestClipSampleRate = 44100;

        private sealed class StubResourceLoader : IAudioResourceLoader
        {
            public ValueTask<AudioResourceLease> LoadAsync(
                string address,
                CancellationToken cancellationToken = default
            ) => throw new NotSupportedException();
        }

        private sealed class RecordingDisposable : IDisposable
        {
            public int DisposeCount { get; private set; }

            public void Dispose() => DisposeCount++;
        }

        [Test]
        public void Defaults_AndProperties_MatchDesign()
        {
            var options = new AudioOptions();
            Assert.That(options.PooledSourceCount, Is.EqualTo(8));
            Assert.That(options.DontDestroyOnLoad, Is.True);

            options.PooledSourceCount = 12;
            options.DontDestroyOnLoad = false;
            Assert.That(options.PooledSourceCount, Is.EqualTo(12));
            Assert.That(options.DontDestroyOnLoad, Is.False);
            Assert.That(() => options.PooledSourceCount = 0, Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void UnityAudioBuilder_ValidatesArguments()
        {
            Assert.That(() => UnityAudio.Create<EditModeAudioChannels>(null!), Throws.TypeOf<ArgumentNullException>());

            var loader = new StubResourceLoader();
            Assert.That(
                () => UnityAudio.Create<EditModeAudioChannels>(loader).WithPooledSourceCount(0),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }

        [Test]
        public void AudioResourceLease_RejectsNullResource_AndDisposesHandle()
        {
            Assert.That(() => new AudioResourceLease(null!), Throws.TypeOf<ArgumentNullException>());

            var clip = AudioClip.Create("lease-test", TestClipSampleCount, 1, TestClipSampleRate, false);
            try
            {
                var handle = new RecordingDisposable();
                var lease = new AudioResourceLease(clip, handle);
                Assert.That(lease.Resource, Is.SameAs(clip));

                lease.Dispose();
                Assert.That(handle.DisposeCount, Is.EqualTo(1));

                var unowned = new AudioResourceLease(clip);
                Assert.That(() => unowned.Dispose(), Throws.Nothing);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void UnityAudioBuilder_WhenConfigurerThrows_DisposesHostWithoutLeak()
        {
            var beforeCount = UnityEngine.Object.FindObjectsByType<PlaybackDriver>().Length;

            Assert.That(
                () =>
                    UnityAudio
                        .Create<EditModeAudioChannels>(new StubResourceLoader())
                        .WithPooledSourceCount(2)
                        .WithDontDestroyOnLoad(false)
                        .Configure(_ => throw new InvalidOperationException("Simulated configure error."))
                        .Build(),
                Throws.TypeOf<InvalidOperationException>()
            );

            var afterCount = UnityEngine.Object.FindObjectsByType<PlaybackDriver>().Length;
            Assert.That(afterCount, Is.EqualTo(beforeCount));
        }
    }
}
