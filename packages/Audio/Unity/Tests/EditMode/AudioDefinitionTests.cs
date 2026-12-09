using System;
using NUnit.Framework;

namespace UnityKits.Audio.Tests.EditMode
{
    public sealed class AudioDefinitionTests
    {
        private sealed class StubPositionSource : IAudioPositionSource
        {
            private readonly AudioPosition _position;

            public StubPositionSource(AudioPosition position) => _position = position;

            public bool TryGetPosition(out AudioPosition position)
            {
                position = _position;
                return true;
            }
        }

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
            Assert.That(defaultDef.Priority, Is.EqualTo(AudioDefinition.DefaultPriority));
            Assert.That(defaultDef.Position, Is.Null);
            Assert.That(defaultDef.PositionSource, Is.Null);
            Assert.That(defaultDef.SpatialSettings, Is.EqualTo(AudioSpatialSettings.TwoDimensional));

            var customDef = AudioDefinition
                .Overlapping(bgm, "bgm-battle")
                .WithVolume(0.6f)
                .WithPitch(1.25f)
                .WithLoop()
                .WithFade(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2))
                .WithPriority(10);
            Assert.That(customDef.Volume, Is.EqualTo(0.6f));
            Assert.That(customDef.Pitch, Is.EqualTo(1.25f));
            Assert.That(customDef.Loop, Is.True);
            Assert.That(customDef.FadeIn, Is.EqualTo(TimeSpan.FromSeconds(1)));
            Assert.That(customDef.FadeOut, Is.EqualTo(TimeSpan.FromSeconds(2)));
            Assert.That(customDef.Priority, Is.EqualTo(10));
        }

        [Test]
        public void SpatialAndPriorityFluentWith_ConfigureThreeDimensionalSettingsAndMutuallyExclusivePosition()
        {
            var channels = new EditModeAudioChannels();
            var se = channels.General.Bgm;
            var position = new AudioPosition(1f, 2f, 3f);
            var source = new StubPositionSource(new AudioPosition(4f, 5f, 6f));
            var customSpatial = AudioSpatialSettings
                .ThreeDimensional.WithDistance(2f, 80f)
                .WithDopplerLevel(1.5f)
                .WithSpread(45f)
                .WithRolloffMode(AudioRolloffMode.Linear);

            var positioned = AudioDefinition.Overlapping(se, "se-pos").WithPosition(position);
            Assert.That(positioned.Position, Is.EqualTo(position));
            Assert.That(positioned.PositionSource, Is.Null);
            Assert.That(positioned.SpatialSettings, Is.EqualTo(AudioSpatialSettings.ThreeDimensional));

            var withCustomSpatial = positioned.WithSpatialSettings(customSpatial).WithPositionSource(source);
            Assert.That(withCustomSpatial.Position, Is.Null);
            Assert.That(withCustomSpatial.PositionSource, Is.SameAs(source));
            Assert.That(withCustomSpatial.SpatialSettings, Is.EqualTo(customSpatial));

            var backToPosition = withCustomSpatial.WithPosition(position);
            Assert.That(backToPosition.Position, Is.EqualTo(position));
            Assert.That(backToPosition.PositionSource, Is.Null);
            Assert.That(backToPosition.SpatialSettings, Is.EqualTo(customSpatial));

            var same = AudioDefinition
                .Overlapping(se, "se-pos")
                .WithPriority(3)
                .WithPosition(position)
                .WithSpatialSettings(customSpatial);
            var differentPriority = same.WithPriority(4);
            Assert.That(same.Equals(differentPriority), Is.False);
            Assert.That(same.Equals(same.WithPriority(3)), Is.True);
            Assert.That(same.GetHashCode(), Is.EqualTo(same.WithPriority(3).GetHashCode()));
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
            Assert.That(
                () => AudioDefinition.Overlapping(bgm, "se-a").WithPositionSource(null!),
                Throws.TypeOf<ArgumentNullException>()
            );
        }
    }
}
