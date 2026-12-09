using System;
using NUnit.Framework;

namespace UnityKits.Audio.Tests.EditMode
{
    public sealed class AudioDefinitionTests
    {
        [Test]
        public void ConstructorAndFluentWith_StorePropertiesAndDefaults()
        {
            var channels = new EditModeAudioChannels();
            var bgm = channels.General.Bgm;

            var defaultDef = AudioDefinition.Exclusive(bgm, "bgm-main");
            Assert.That(defaultDef.Channel, Is.SameAs(bgm));
            Assert.That(defaultDef.Address, Is.EqualTo("bgm-main"));
            Assert.That(defaultDef.Mode, Is.EqualTo(AudioPlaybackMode.Exclusive));
            Assert.That(defaultDef.Volume, Is.EqualTo(1f));
            Assert.That(defaultDef.Pitch, Is.EqualTo(1f));
            Assert.That(defaultDef.Loop, Is.False);
            Assert.That(defaultDef.FadeIn, Is.EqualTo(TimeSpan.Zero));
            Assert.That(defaultDef.FadeOut, Is.EqualTo(TimeSpan.Zero));

            var customDef = AudioDefinition
                .Overlapping(bgm, "bgm-battle")
                .WithVolume(0.6f)
                .WithPitch(1.25f)
                .WithLoop()
                .WithFade(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
            Assert.That(customDef.Volume, Is.EqualTo(0.6f));
            Assert.That(customDef.Pitch, Is.EqualTo(1.25f));
            Assert.That(customDef.Loop, Is.True);
            Assert.That(customDef.FadeIn, Is.EqualTo(TimeSpan.FromSeconds(1)));
            Assert.That(customDef.FadeOut, Is.EqualTo(TimeSpan.FromSeconds(2)));
        }

        [Test]
        public void Constructor_RejectsInvalidArguments()
        {
            var channels = new EditModeAudioChannels();
            var bgm = channels.General.Bgm;

            Assert.That(
                () => new AudioDefinition(null!, "bgm-a", AudioPlaybackMode.Exclusive),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(
                () => new AudioDefinition(bgm, null!, AudioPlaybackMode.Exclusive),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(
                () => new AudioDefinition(bgm, string.Empty, AudioPlaybackMode.Exclusive),
                Throws.TypeOf<ArgumentException>()
            );
            Assert.That(
                () => new AudioDefinition(bgm, "   ", AudioPlaybackMode.Exclusive),
                Throws.TypeOf<ArgumentException>()
            );
            Assert.That(
                () => new AudioDefinition(bgm, "bgm-a", (AudioPlaybackMode)99),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () => new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: -0.01f),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () => new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, volume: 1.01f),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () => new AudioDefinition(bgm, "bgm-a", AudioPlaybackMode.Exclusive, pitch: 0f),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () =>
                    new AudioDefinition(
                        bgm,
                        "bgm-a",
                        AudioPlaybackMode.Exclusive,
                        fadeIn: TimeSpan.FromMilliseconds(-1)
                    ),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () =>
                    new AudioDefinition(
                        bgm,
                        "bgm-a",
                        AudioPlaybackMode.Exclusive,
                        fadeOut: TimeSpan.FromMilliseconds(-1)
                    ),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }
    }
}
