using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Audio.Debug;
using UnityKits.Debug;

namespace UnityKits.Audio.Tests.EditMode
{
    public sealed class AudioOptionsTests
    {
        private const int TestClipSampleCount = 128;
        private const int TestClipSampleRate = 44100;

        private sealed class StubClipLoader : IAudioClipLoader
        {
            public ValueTask<AudioClipLease> LoadAsync(string address, CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();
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

            var loader = new StubClipLoader();
            Assert.That(
                () => UnityAudio.Create<EditModeAudioChannels>(loader).WithPooledSourceCount(0),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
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

        [Test]
        public void DebugAdapter_BindsSnapshotAndControlsCleanly()
        {
            using var audio = UnityAudio
                .Create<EditModeAudioChannels>(new StubClipLoader())
                .WithPooledSourceCount(4)
                .WithDontDestroyOnLoad(false)
                .Configure(a =>
                {
                    a.Channels.General.Bgm.SetVolume(0.6f);
                    a.Channels.General.Bgm.SetPitch(1.25f);
                })
                .Build();

            Assert.That(audio.Channels.General.Bgm.Volume, Is.EqualTo(0.6f).Within(0.0001f));
            Assert.That(audio.Channels.General.Bgm.Pitch, Is.EqualTo(1.25f).Within(0.0001f));

            var hub = new DebugHub();
            using var binding = audio.BindDebug(hub);
            var snapshot = hub.CaptureSnapshot();
            Assert.That(snapshot.Sections.Any(s => s.Name == "audio"), Is.True);
        }
    }
}
