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
        private UnityEngine.GameObject _host = null!;

        [SetUp]
        public void SetUp()
        {
            _source = new FakeAssetLoader();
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
        public IEnumerator PlayBgmByAddress_AcquiresLeaseFromSource()
        {
            yield return _service.PlayBgmAsync(_bgm, "bgm-main").ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(1));
            Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Not.Null);
            Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-main"));
            Assert.That(_service.IsBgmPlaying.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator PlayBgmByAddress_SameAddress_DoesNotReacquire()
        {
            yield return _service.PlayBgmAsync(_bgm, "bgm-main").ToCoroutine();
            yield return _service.PlayBgmAsync(_bgm, "bgm-main").ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator PlayBgmByAddress_Switch_ReleasesPreviousLease()
        {
            yield return _service.PlayBgmAsync(_bgm, "bgm-main").ToCoroutine();
            yield return _service.PlayBgmAsync(_bgm, "bgm-next").ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(2));
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
            Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-next"));
        }

        [UnityTest]
        public IEnumerator PlaySeByAddress_SameAddressTwice_AcquiresOnce()
        {
            yield return _service.PlaySeAsync(_se, "se-tap").ToCoroutine();
            yield return _service.PlaySeAsync(_se, "se-tap").ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Dispose_ReleasesHeldLeases()
        {
            yield return _service.PlayBgmAsync(_bgm, "bgm-main").ToCoroutine();
            yield return _service.PlaySeAsync(_se, "se-tap").ToCoroutine();
            _service.Dispose();
            Assert.That(_source.ReleasedCount, Is.EqualTo(2));
        }
    }
}
