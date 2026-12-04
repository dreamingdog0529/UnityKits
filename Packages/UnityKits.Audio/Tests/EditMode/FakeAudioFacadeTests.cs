using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Audio.Tests.EditMode
{
    public sealed class FakeAudioFacadeTests
    {
        private sealed class FakeAudio : IAudio<EditModeAudioChannels>
        {
            private readonly List<AudioChannel> _allChannels = new();

            public FakeAudio()
            {
                Channels = new EditModeAudioChannels();
                Collect(Channels);
            }

            public EditModeAudioChannels Channels { get; }

            public IReadOnlyList<AudioChannel> AllChannels => _allChannels;

            public List<AudioDefinition> PlayedDefinitions { get; } = new();

            public List<AudioChannel> StoppedChannels { get; } = new();

            public int StopAllCount { get; private set; }

            public bool TryFindChannel(string path, out AudioChannel? channel)
            {
                foreach (var candidate in _allChannels)
                {
                    if (string.Equals(candidate.Path, path, StringComparison.OrdinalIgnoreCase))
                    {
                        channel = candidate;
                        return true;
                    }
                }

                channel = null;
                return false;
            }

            public UniTask PlayAsync(AudioDefinition definition, CancellationToken cancellationToken = default)
            {
                PlayedDefinitions.Add(definition);
                return UniTask.CompletedTask;
            }

            public void Stop(AudioChannel channel) => StoppedChannels.Add(channel);

            public void StopAll() => StopAllCount++;

            private void Collect(AudioChannel parent)
            {
                foreach (var child in parent.Children)
                {
                    _allChannels.Add(child);
                    Collect(child);
                }
            }
        }

        [Test]
        public void FakeAudio_SupportsCovarianceAndChannelSeamWithoutGameObject()
        {
            var fake = new FakeAudio();
            IAudio<AudioChannel> covariant = fake;

            var definition = new AudioDefinition(fake.Channels.General.Bgm.Lobby, "bgm-lobby", AudioPlaybackMode.Exclusive, loop: true);
            covariant.PlayAsync(definition).GetAwaiter().GetResult();
            covariant.Stop(fake.Channels.General.Bgm.Lobby);
            covariant.StopAll();

            Assert.That(covariant.Channels, Is.SameAs(fake.Channels));
            Assert.That(covariant.AllChannels, Has.Count.EqualTo(4));
            Assert.That(covariant.TryFindChannel("general.bgm.lobby", out var found), Is.True);
            Assert.That(found, Is.SameAs(fake.Channels.General.Bgm.Lobby));
            Assert.That(fake.PlayedDefinitions, Has.Count.EqualTo(1));
            Assert.That(fake.PlayedDefinitions[0], Is.EqualTo(definition));
            Assert.That(fake.StoppedChannels, Has.Count.EqualTo(1));
            Assert.That(fake.StopAllCount, Is.EqualTo(1));
        }
    }
}
