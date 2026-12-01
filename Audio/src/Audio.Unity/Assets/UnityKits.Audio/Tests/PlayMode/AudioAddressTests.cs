#nullable enable
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    /// <summary>
    /// アドレス経由の再生が、取得元へのリースの借り方を正しく行うことを確かめる。
    /// </summary>
    public class AudioAddressTests
    {
        private FakeAudioAssetSource _source = null!;
        private AudioService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _source = new FakeAudioAssetSource();
            _service = new AudioService(_source);
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
        }

        [UnityTest]
        public IEnumerator PlayBgmByAddress_AcquiresLeaseFromSource()
        {
            yield return _service.PlayBgmAsync("bgm-main").ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(1));
            Assert.That(_service.CurrentBgmClip.CurrentValue, Is.Not.Null);
            Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-main"));
            Assert.That(_service.IsBgmPlaying.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator PlayBgmByAddress_SameAddress_DoesNotReacquire()
        {
            yield return _service.PlayBgmAsync("bgm-main").ToCoroutine();
            yield return _service.PlayBgmAsync("bgm-main").ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator PlayBgmByAddress_Switch_ReleasesPreviousLease()
        {
            yield return _service.PlayBgmAsync("bgm-main").ToCoroutine();
            yield return _service.PlayBgmAsync("bgm-next").ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(2));
            Assert.That(_source.ReleasedCount, Is.EqualTo(1));
            Assert.That(_service.CurrentBgmClip.CurrentValue!.name, Is.EqualTo("bgm-next"));
        }

        [UnityTest]
        public IEnumerator PlaySeByAddress_SameAddressTwice_AcquiresOnce()
        {
            yield return _service.PlaySeAsync("se-tap").ToCoroutine();
            yield return _service.PlaySeAsync("se-tap").ToCoroutine();
            Assert.That(_source.AcquireCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Dispose_ReleasesHeldLeases()
        {
            yield return _service.PlayBgmAsync("bgm-main").ToCoroutine();
            yield return _service.PlaySeAsync("se-tap").ToCoroutine();
            _service.Dispose();
            Assert.That(_source.ReleasedCount, Is.EqualTo(2));
        }
    }
}
