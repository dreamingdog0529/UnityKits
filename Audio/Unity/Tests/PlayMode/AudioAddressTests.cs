using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioAddressTests
    {
        private FakeAudioClipLoader _loader = null!;
        private Audio<TestAudioChannels> _audio = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeAudioClipLoader();
            _audio = new Audio<TestAudioChannels>(_loader, new AudioOptions { DontDestroyOnLoad = false });
        }

        [TearDown]
        public void TearDown()
        {
            _audio.Dispose();
        }

        private AudioDefinition Exclusive(string address) => new(_audio.Channels.General.Bgm, address, AudioPlaybackMode.Exclusive, loop: true);

        private AudioDefinition Overlapping(string address) => new(_audio.Channels.General.Se, address, AudioPlaybackMode.Overlapping);

        [UnityTest]
        public IEnumerator PlayExclusiveByAddress_LoadsLeaseFromLoader()
        {
            yield return _audio.PlayAsync(Exclusive("bgm-main")).ToCoroutine();

            var bgm = _audio.Channels.General.Bgm;
            Assert.That(_loader.LoadCount, Is.EqualTo(1));
            Assert.That(bgm.CurrentClip.CurrentValue, Is.Not.Null);
            Assert.That(bgm.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-main"));
            Assert.That(bgm.IsPlaying.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator PlayExclusiveByAddress_SameAddress_DoesNotReload()
        {
            yield return _audio.PlayAsync(Exclusive("bgm-main")).ToCoroutine();
            yield return _audio.PlayAsync(Exclusive("bgm-main")).ToCoroutine();

            Assert.That(_loader.LoadCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator PlayExclusiveByAddress_Switch_ReleasesPreviousLease()
        {
            yield return _audio.PlayAsync(Exclusive("bgm-main")).ToCoroutine();
            yield return _audio.PlayAsync(Exclusive("bgm-next")).ToCoroutine();

            Assert.That(_loader.LoadCount, Is.EqualTo(2));
            Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
            Assert.That(_audio.Channels.General.Bgm.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-next"));
        }

        [UnityTest]
        public IEnumerator PlayOverlappingByAddress_SameAddressTwice_LoadsOnce()
        {
            yield return _audio.PlayAsync(Overlapping("se-tap")).ToCoroutine();
            yield return _audio.PlayAsync(Overlapping("se-tap")).ToCoroutine();

            Assert.That(_loader.LoadCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Dispose_ReleasesHeldLeases()
        {
            yield return _audio.PlayAsync(Exclusive("bgm-main")).ToCoroutine();
            yield return _audio.PlayAsync(Overlapping("se-tap")).ToCoroutine();

            _audio.Dispose();
            Assert.That(_loader.ReleasedCount, Is.EqualTo(2));
        }
    }
}
