using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public class AudioAddressTests
    {
        private FakeAssetLoader _source = null!;
        private AudioService _service = null!;
        private AudioChannelNode _bgm = null!;
        private AudioChannelNode _se = null!;
        private AudioDefinitionRegistry _definitions = null!;
        private UnityEngine.GameObject _host = null!;

        [SetUp]
        public void SetUp()
        {
            _source = new FakeAssetLoader();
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

        private AudioDefinition Stream(string address) => _definitions.Define(_bgm, address, AudioPlaybackMode.Stream, loop: true);

        private AudioDefinition Pooled(string address) => _definitions.Define(_se, address, AudioPlaybackMode.Pooled);

        [UnityTest]
        public IEnumerator PlayStreamByAddress_AcquiresLeaseFromSource()
        {
            yield return _service.PlayAsync(Stream("bgm-main")).ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(1));
            var playback = _service.GetPlayback(_bgm);
            Assert.That(playback.CurrentClip.CurrentValue, Is.Not.Null);
            Assert.That(playback.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-main"));
            Assert.That(playback.IsPlaying.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator PlayStreamByAddress_SameAddress_DoesNotReacquire()
        {
            yield return _service.PlayAsync(Stream("bgm-main")).ToCoroutine();
            yield return _service.PlayAsync(Stream("bgm-main")).ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator PlayStreamByAddress_Switch_ReleasesPreviousLease()
        {
            yield return _service.PlayAsync(Stream("bgm-main")).ToCoroutine();
            yield return _service.PlayAsync(Stream("bgm-next")).ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(2));
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
            Assert.That(_service.GetPlayback(_bgm).CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-next"));
        }

        [UnityTest]
        public IEnumerator PlayPooledByAddress_SameAddressTwice_AcquiresOnce()
        {
            yield return _service.PlayAsync(Pooled("se-tap")).ToCoroutine();
            yield return _service.PlayAsync(Pooled("se-tap")).ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Dispose_ReleasesHeldLeases()
        {
            yield return _service.PlayAsync(Stream("bgm-main")).ToCoroutine();
            yield return _service.PlayAsync(Pooled("se-tap")).ToCoroutine();
            _service.Dispose();
            Assert.That(_source.ReleasedCount, Is.EqualTo(2));
        }
    }
}
