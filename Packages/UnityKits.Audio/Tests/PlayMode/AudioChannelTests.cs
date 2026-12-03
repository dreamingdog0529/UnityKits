using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Audio.Tests
{
    // 手書き経路の定義。生成経路の定義と形を揃える。型名と同名のメンバーは置けないため、型名は Channel 接尾辞とし、入口の名前は接尾辞を落とした形にする
    public sealed class HandwrittenAudioChannels
    {
        public GeneralChannel General { get; } = new GeneralChannel();

        public sealed class GeneralChannel : AudioChannelNode
        {
            public BgmChannel Bgm { get; } = new BgmChannel();

            public SeChannel Se { get; } = new SeChannel();

            public sealed class BgmChannel : AudioChannelNode
            {
                public LobbyChannel Lobby { get; } = new LobbyChannel();

                public sealed class LobbyChannel : AudioChannelNode { }
            }

            public sealed class SeChannel : AudioChannelNode { }
        }
    }

    // 生成経路の定義。入れ子の骨組みだけを書き、残りはソースジェネレータが補う
    [AudioChannels]
    public partial class GeneratedAudioChannels
    {
        public partial class GeneralChannel
        {
            public partial class BgmChannel
            {
                public partial class LobbyChannel { }
            }

            public partial class SeChannel { }
        }
    }

    // クロスフェードの既定時間を宣言した手書き経路の定義
    public sealed class HandwrittenCrossfadeChannels
    {
        public BgmChannel Bgm { get; } = new BgmChannel();

        public sealed class BgmChannel : AudioChannelNode
        {
            public override TimeSpan DefaultCrossfadeDuration => TimeSpan.FromSeconds(0.3);
        }
    }

    public sealed class AudioChannelTests
    {
        private interface ITree : IDisposable
        {
            AudioChannelNode General { get; }

            AudioChannelNode Bgm { get; }

            AudioChannelNode Lobby { get; }

            AudioChannelNode Se { get; }

            IReadOnlyList<AudioChannelNode> AllChannels { get; }

            bool TryFind(string path, out AudioChannelNode channel);
        }

        private sealed class HandwrittenTree : ITree
        {
            private readonly Audio<HandwrittenAudioChannels> _audio;

            public HandwrittenTree(AudioService service) => _audio = new Audio<HandwrittenAudioChannels>(service);

            public AudioChannelNode General => _audio.Channels.General;

            public AudioChannelNode Bgm => _audio.Channels.General.Bgm;

            public AudioChannelNode Lobby => _audio.Channels.General.Bgm.Lobby;

            public AudioChannelNode Se => _audio.Channels.General.Se;

            public IReadOnlyList<AudioChannelNode> AllChannels => _audio.AllChannels;

            public bool TryFind(string path, out AudioChannelNode channel) => _audio.TryFind(path, out channel);

            public void Dispose() => _audio.Dispose();
        }

        private sealed class GeneratedTree : ITree
        {
            private readonly Audio<GeneratedAudioChannels> _audio;

            public GeneratedTree(AudioService service) => _audio = new Audio<GeneratedAudioChannels>(service);

            public AudioChannelNode General => _audio.Channels.General;

            public AudioChannelNode Bgm => _audio.Channels.General.Bgm;

            public AudioChannelNode Lobby => _audio.Channels.General.Bgm.Lobby;

            public AudioChannelNode Se => _audio.Channels.General.Se;

            public IReadOnlyList<AudioChannelNode> AllChannels => _audio.AllChannels;

            public bool TryFind(string path, out AudioChannelNode channel) => _audio.TryFind(path, out channel);

            public void Dispose() => _audio.Dispose();
        }

        private static IEnumerable<ITree> CreateTrees(AudioService service)
        {
            yield return new HandwrittenTree(service);
            yield return new GeneratedTree(service);
        }

        private AudioService _service = null!;
        private GameObject _host = null!;

        [SetUp]
        public void SetUp()
        {
            _service = AudioTestHost.Create(new FakeAssetLoader(), out _host);
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
            UnityEngine.Object.Destroy(_host);
        }

        [Test]
        public void HandwrittenAndGeneratedTrees_HaveSameShape()
        {
            using var handwritten = new HandwrittenTree(_service);
            using var generated = new GeneratedTree(_service);

            var handwrittenPaths = handwritten.AllChannels.Select(channel => channel.Path).ToArray();
            var generatedPaths = generated.AllChannels.Select(channel => channel.Path).ToArray();

            Assert.That(generatedPaths, Is.EqualTo(handwrittenPaths));
            Assert.That(handwrittenPaths, Is.EqualTo(new[] { "General", "General.Bgm", "General.Bgm.Lobby", "General.Se" }));
        }

        [Test]
        public void Tree_IdentityAndTryFind()
        {
            foreach (var tree in CreateTrees(_service))
            {
                using var scope = tree;

                Assert.That(tree.Lobby.Name, Is.EqualTo("Lobby"));
                Assert.That(tree.Lobby.Path, Is.EqualTo("General.Bgm.Lobby"));
                Assert.That(tree.Lobby.Parent, Is.SameAs(tree.Bgm));

                Assert.That(tree.TryFind("General.Bgm.Lobby", out var found), Is.True);
                Assert.That(found, Is.SameAs(tree.Lobby));
                Assert.That(tree.TryFind("general.bgm.lobby", out _), Is.True);
                Assert.That(tree.TryFind("Lobby", out _), Is.False);
            }
        }

        [Test]
        public void Volume_PropagatesAsProductOfAncestors()
        {
            foreach (var tree in CreateTrees(_service))
            {
                using var scope = tree;

                tree.General.SetVolume(0.5f);
                tree.Bgm.SetVolume(0.5f);

                Assert.That(tree.Lobby.Volume.CurrentValue, Is.EqualTo(1f));
                Assert.That(tree.Lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.25f));
                Assert.That(tree.Se.EffectiveVolume.CurrentValue, Is.EqualTo(0.5f));
            }
        }

        [Test]
        public void Mute_PropagatesAsLogicalOr_AndKeepsOwnVolume()
        {
            foreach (var tree in CreateTrees(_service))
            {
                using var scope = tree;

                tree.Lobby.SetVolume(0.8f);
                tree.General.Mute();

                Assert.That(tree.Lobby.IsMuted.CurrentValue, Is.False);
                Assert.That(tree.Lobby.IsEffectivelyMuted.CurrentValue, Is.True);
                Assert.That(tree.Lobby.Volume.CurrentValue, Is.EqualTo(0.8f));
                Assert.That(tree.Lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0f));

                tree.General.Unmute();
                Assert.That(tree.Lobby.IsEffectivelyMuted.CurrentValue, Is.False);
                Assert.That(tree.Lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.8f));
            }
        }

        [Test]
        public void SetVolume_ClampsToRange_AndRejectsNonFinite()
        {
            foreach (var tree in CreateTrees(_service))
            {
                using var scope = tree;

                tree.Bgm.SetVolume(1.5f);
                Assert.That(tree.Bgm.Volume.CurrentValue, Is.EqualTo(1f));

                tree.Bgm.SetVolume(-0.5f);
                Assert.That(tree.Bgm.Volume.CurrentValue, Is.EqualTo(0f));

                Assert.That(() => tree.Bgm.SetVolume(float.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
                Assert.That(() => tree.Bgm.SetVolume(float.PositiveInfinity), Throws.TypeOf<ArgumentOutOfRangeException>());
            }
        }

        [UnityTest]
        public IEnumerator PlayStream_AppliesEffectiveVolumeAtStart_AndReflectsChangesWhilePlaying() =>
            UniTask.ToCoroutine(async () =>
            {
                using var tree = new HandwrittenTree(_service);
                tree.General.SetVolume(0.5f);
                tree.Bgm.SetVolume(0.4f);

                var definitions = new AudioDefinitionRegistry();
                await _service.PlayAsync(definitions.Define(tree.Lobby, "bgm-a", AudioPlaybackMode.Stream, loop: true));
                var source = AudioTestHost.FindSourceWithClip(_host, tree.Lobby.CurrentClip.CurrentValue);
                Assert.That(source, Is.Not.Null);
                Assert.That(source!.volume, Is.EqualTo(0.2f), "再生開始時に実効音量がソースへ適用される");

                tree.General.SetVolume(0.25f);
                Assert.That(source.volume, Is.EqualTo(0.1f), "親の音量変更が再生中のソースへ即時に反映される");

                tree.Bgm.Mute();
                Assert.That(source.volume, Is.EqualTo(0f), "親のミュートが再生中のソースへ即時に反映される");

                tree.Bgm.Unmute();
                Assert.That(source.volume, Is.EqualTo(0.1f));
            });

        [UnityTest]
        public IEnumerator PlayPooled_ReflectsChannelChangesWhilePlaying() =>
            UniTask.ToCoroutine(async () =>
            {
                using var tree = new HandwrittenTree(_service);
                tree.General.SetVolume(0.5f);

                var definitions = new AudioDefinitionRegistry();
                await _service.PlayAsync(definitions.Define(tree.Se, "se-tap", AudioPlaybackMode.Pooled));
                AudioSource? assigned = null;
                foreach (var source in _service.PooledSources)
                {
                    if (source.clip != null)
                        assigned = source;
                }

                Assert.That(assigned, Is.Not.Null);
                Assert.That(assigned!.volume, Is.EqualTo(0.5f));

                tree.General.SetVolume(0.2f);
                Assert.That(assigned.volume, Is.EqualTo(0.2f), "再生中のプールソースへも実効音量が即時に反映される");

                tree.Se.Mute();
                Assert.That(assigned.volume, Is.EqualTo(0f));
            });

        [UnityTest]
        public IEnumerator Crossfade_SwitchesStreamOverDeckPair() =>
            UniTask.ToCoroutine(async () =>
            {
                var definitions = new AudioDefinitionRegistry();
                using var audio = new Audio<HandwrittenCrossfadeChannels>(_service);
                var channel = audio.Channels.Bgm;

                await _service.PlayAsync(definitions.Define(channel, "bgm-a", AudioPlaybackMode.Stream, loop: true));
                var firstClip = channel.CurrentClip.CurrentValue;
                Assert.That(firstClip, Is.Not.Null);

                await _service.PlayAsync(definitions.Define(channel, "bgm-b", AudioPlaybackMode.Stream, loop: true));
                Assert.That(channel.CurrentClip.CurrentValue, Is.Not.Null);
                Assert.That(channel.CurrentClip.CurrentValue!.name, Is.EqualTo("bgm-b"));

                var decksDuring = _service.GetDeckSources(channel);
                var outgoingSource = AudioTestHost.FindSourceWithClip(_host, firstClip);
                Assert.That(outgoingSource, Is.Not.Null, "クロスフェード中は前の音源がデッキに残る");
                Assert.That(AudioTestHost.FindSourceWithClip(_host, channel.CurrentClip.CurrentValue), Is.Not.Null);
                Assert.That(decksDuring.Count, Is.EqualTo(2));

                var fadeFinished = false;
                for (var i = 0; i < 50 && !fadeFinished; i++)
                {
                    await UniTask.Delay(100);
                    fadeFinished = outgoingSource!.clip == null;
                }

                Assert.That(fadeFinished, Is.True, "クロスフェードが終わると前の音源はデッキから外れる");
                var active = AudioTestHost.FindSourceWithClip(_host, channel.CurrentClip.CurrentValue);
                Assert.That(active, Is.Not.Null);
                Assert.That(active!.volume, Is.EqualTo(1f).Within(0.05f));
                Assert.That(channel.IsPlaying.CurrentValue, Is.True);
            });
    }
}
