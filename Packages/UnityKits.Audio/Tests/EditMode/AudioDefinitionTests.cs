using System;
using NUnit.Framework;

namespace UnityKits.Audio.Tests.EditMode
{
    public sealed class AudioDefinitionTests
    {
        [Test]
        public void Constructor_StoresPropertiesAndDefaults()
        {
            var channels = new EditModeAudioChannels();
            var bgm = channels.General.Bgm;

            var defaultDef = new AudioDefinition(bgm, "bgm-main", AudioPlaybackMode.Exclusive);
            Assert.That(defaultDef.Channel, Is.SameAs(bgm));
            Assert.That(defaultDef.Address, Is.EqualTo("bgm-main"));
            Assert.That(defaultDef.Mode, Is.EqualTo(AudioPlaybackMode.Exclusive));
            Assert.That(defaultDef.Volume, Is.EqualTo(1f));
            Assert.That(defaultDef.Loop, Is.False);
            Assert.That(defaultDef.FadeIn, Is.EqualTo(TimeSpan.Zero));
            Assert.That(defaultDef.FadeOut, Is.EqualTo(TimeSpan.Zero));

            var customDef = new AudioDefinition(bgm, "bgm-battle", AudioPlaybackMode.Overlapping, volume: 0.6f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2));
            Assert.That(customDef.Volume, Is.EqualTo(0.6f));
            Assert.That(customDef.Loop, Is.True);
            Assert.That(customDef.FadeIn, Is.EqualTo(TimeSpan.FromSeconds(1)));
            Assert.That(customDef.FadeOut, Is.EqualTo(TimeSpan.FromSeconds(2)));
        }

        [Test]
        public void Constructor_RejectsInvalidArguments()
        {
            var channels = new EditModeAudioChannels();
            var bgm = channels.General.Bgm;

            Assert.That(() => new AudioDefinition(null!, "bgm-a", AudioPlaybackMode.Exclusive), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => new AudioDefinition(bgm, null!, AudioPlaybackMode.Exclusive), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => new AudioDefinition(bgm, string.Empty, AudioPlaybackMode.Exclusive), Throws.TypeOf<ArgumentException>());
            Assert.That(() => new AudioDefinition(bgm, "   ", AudioPlaybackMode.Exclusive), Throws.TypeOf<ArgumentException>());
            Assert.That(() => new AudioDefinition(bgm, "bgm-a", (AudioPlaybackMode)99), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: -0.01f), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 1.01f), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: float.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: float.PositiveInfinity), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, fadeIn: TimeSpan.FromMilliseconds(-1)), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, fadeOut: TimeSpan.FromMilliseconds(-1)), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void ValueEquality_ComparesAllFields()
        {
            var channels = new EditModeAudioChannels();
            var bgm = channels.General.Bgm;
            var se = channels.General.Se;

            var baseline = new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.7f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2));
            var identical = new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.7f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2));

            Assert.That(baseline.Equals(identical), Is.True);
            Assert.That(baseline.Equals((object)identical), Is.True);
            Assert.That(baseline == identical, Is.True);
            Assert.That(baseline != identical, Is.False);
            Assert.That(baseline.GetHashCode(), Is.EqualTo(identical.GetHashCode()));

            Assert.That(baseline == null, Is.False);
            Assert.That(baseline != null, Is.True);
            Assert.That(baseline.Equals(null), Is.False);

            Assert.That(baseline, Is.Not.EqualTo(new AudioDefinition(se, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.7f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2))));
            Assert.That(baseline, Is.Not.EqualTo(new AudioDefinition(bgm, "bgm-b", AudioPlaybackMode.Exclusive, volume: 0.7f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2))));
            Assert.That(baseline, Is.Not.EqualTo(new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Overlapping, volume: 0.7f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2))));
            Assert.That(baseline, Is.Not.EqualTo(new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.8f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2))));
            Assert.That(baseline, Is.Not.EqualTo(new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.7f, loop: false, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(2))));
            Assert.That(baseline, Is.Not.EqualTo(new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.7f, loop: true, fadeIn: TimeSpan.FromSeconds(3), fadeOut: TimeSpan.FromSeconds(2))));
            Assert.That(baseline, Is.Not.EqualTo(new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 0.7f, loop: true, fadeIn: TimeSpan.FromSeconds(1), fadeOut: TimeSpan.FromSeconds(3))));
        }
    }
}
