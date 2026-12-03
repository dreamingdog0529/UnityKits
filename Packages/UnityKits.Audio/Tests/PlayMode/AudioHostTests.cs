using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioHostTests
    {
        private GameObject _hostObject = null!;
        private AudioHost _host = null!;

        [SetUp]
        public void SetUp()
        {
            _hostObject = new GameObject("UnityKits.Audio.Host.Tests");
            _host = _hostObject.AddComponent<AudioHost>();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.Destroy(_hostObject);
        }

        [Test]
        public void Host_PreparesSingleBgmSourceAndSePool()
        {
            Assert.That(_host.BgmSource, Is.Not.Null);
            Assert.That(_host.SeSources, Has.Count.EqualTo(AudioHost.DefaultSeSourceCount));
        }

        [UnityTest]
        public IEnumerator CreateAudio_PlaysThroughHostSources() =>
            UniTask.ToCoroutine(async () =>
            {
                using var audio = _host.CreateAudio<HandwrittenAudioChannels>(new FakeAssetLoader());

                await audio.PlayBgmAsync(audio.Channels.General.Bgm, "bgm-a");

                Assert.That(audio.IsBgmPlaying.CurrentValue, Is.True);
                Assert.That(_host.BgmSource.clip, Is.Not.Null);
                Assert.That(_host.BgmSource.isPlaying, Is.True);
            });
    }
}
