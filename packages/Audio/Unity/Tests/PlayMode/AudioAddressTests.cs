using System.Collections;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    public sealed class AudioAddressTests
    {
        private FakeAudioResourceLoader _loader = null!;
        private Audio<TestAudioChannels> _audio = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeAudioResourceLoader();
            _audio = UnityAudio.Create<TestAudioChannels>(_loader).WithDontDestroyOnLoad(false).Build();
        }

        [TearDown]
        public void TearDown()
        {
            _audio.Dispose();
        }

        [UnityTest]
        public IEnumerator PlayExclusiveByAddress_LoadsLeaseFromLoader() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();

                var bgm = _audio.Channels.General.Bgm;
                Assert.That(_loader.LoadCount, Is.EqualTo(1));
                Assert.That(bgm.CurrentAddress, Is.EqualTo("bgm-main"));
                Assert.That(bgm.IsPlaying, Is.True);
            });

        [UnityTest]
        public IEnumerator PlayExclusiveByAddress_SameAddress_DoesNotReload() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();

                Assert.That(_loader.LoadCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator PlayExclusiveByAddress_Switch_ReleasesPreviousLease() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-next").Loop().StartAsync();

                Assert.That(_loader.LoadCount, Is.EqualTo(2));
                Assert.That(_loader.ReleasedCount, Is.EqualTo(1));
                Assert.That(_audio.Channels.General.Bgm.CurrentAddress, Is.EqualTo("bgm-next"));
            });

        [UnityTest]
        public IEnumerator Dispose_ReleasesHeldLeases() =>
            AudioTestInspect.ToCoroutine(async () =>
            {
                await _audio.PlayExclusive(_audio.Channels.General.Bgm, "bgm-main").Loop().StartAsync();
                await _audio.PlayOverlapping(_audio.Channels.General.Se, "se-tap").Loop().StartAsync();

                _audio.Dispose();
                Assert.That(_loader.ReleasedCount, Is.EqualTo(2));
            });
    }
}
