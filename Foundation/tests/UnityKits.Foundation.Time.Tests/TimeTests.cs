using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using R3;

namespace UnityKits.Foundation.Time.Tests
{
    public sealed class HandwrittenFlatChannels
    {
        public TimeChannel Gameplay { get; } = new();

        public TimeChannel Ui { get; } = new();

        public TimeChannel Effects { get; } = new();
    }

    public sealed class HandwrittenNestedChannels
    {
        public GameplayGroup Gameplay { get; } = new();

        public TimeChannel Cutscene { get; } = new();

        public sealed class GameplayGroup : TimeChannel
        {
            public TimeChannel Hud { get; } = new();

            public TimeChannel World { get; } = new();
        }
    }

    [TimeChannels]
    public partial class GeneratedChannels
    {
        public partial class GameplayChannel
        {
            public partial class HudChannel { }

            public partial class WorldChannel { }
        }

        public partial class CutsceneChannel { }
    }

    public sealed class NullPropertyChannels
    {
        public TimeChannel Gameplay { get; } = null!;
    }

    public sealed class DuplicateInstanceChannels
    {
        public DuplicateInstanceChannels()
        {
            var shared = new TimeChannel();
            First = shared;
            Second = shared;
        }

        public TimeChannel First { get; }

        public TimeChannel Second { get; }
    }

    [TestFixture]
    public sealed class TimeTests
    {
        private const float Delta = 0.0001f;
        private static readonly bool[] _expectedGlobalPauseSequence = [false, true, false];
        private static readonly float[] _expectedHudEffectiveScales = [1f, 0.5f, 0.4f];

        private interface ITree : IDisposable
        {
            TimeChannel Gameplay { get; }

            TimeChannel Hud { get; }

            TimeChannel World { get; }

            TimeChannel Cutscene { get; }

            IReadOnlyList<TimeChannel> AllChannels { get; }

            ReadOnlyReactiveProperty<bool> IsGloballyPaused { get; }

            bool TryGetChannel(string path, out TimeChannel? channel);

            void PauseAll();

            void ResumeAll();

            void Tick(float unscaledDeltaTime);

            void StepFrame(float unscaledDeltaTime);
        }

        private sealed class HandwrittenTree : ITree
        {
            private readonly Time<HandwrittenNestedChannels> _time = new();

            public TimeChannel Gameplay => _time.Channels.Gameplay;

            public TimeChannel Hud => _time.Channels.Gameplay.Hud;

            public TimeChannel World => _time.Channels.Gameplay.World;

            public TimeChannel Cutscene => _time.Channels.Cutscene;

            public IReadOnlyList<TimeChannel> AllChannels => _time.AllChannels;

            public ReadOnlyReactiveProperty<bool> IsGloballyPaused => _time.IsGloballyPaused;

            public bool TryGetChannel(string path, out TimeChannel? channel) => _time.TryGetChannel(path, out channel);

            public void PauseAll() => _time.PauseAll();

            public void ResumeAll() => _time.ResumeAll();

            public void Tick(float unscaledDeltaTime) => _time.Tick(unscaledDeltaTime);

            public void StepFrame(float unscaledDeltaTime) => _time.StepFrame(unscaledDeltaTime);

            public void Dispose() => _time.Dispose();
        }

        private sealed class GeneratedTree : ITree
        {
            private readonly Time<GeneratedChannels> _time = new();

            public TimeChannel Gameplay => _time.Channels.Gameplay;

            public TimeChannel Hud => _time.Channels.Gameplay.Hud;

            public TimeChannel World => _time.Channels.Gameplay.World;

            public TimeChannel Cutscene => _time.Channels.Cutscene;

            public IReadOnlyList<TimeChannel> AllChannels => _time.AllChannels;

            public ReadOnlyReactiveProperty<bool> IsGloballyPaused => _time.IsGloballyPaused;

            public bool TryGetChannel(string path, out TimeChannel? channel) => _time.TryGetChannel(path, out channel);

            public void PauseAll() => _time.PauseAll();

            public void ResumeAll() => _time.ResumeAll();

            public void Tick(float unscaledDeltaTime) => _time.Tick(unscaledDeltaTime);

            public void StepFrame(float unscaledDeltaTime) => _time.StepFrame(unscaledDeltaTime);

            public void Dispose() => _time.Dispose();
        }

        private static IEnumerable<ITree> Trees()
        {
            yield return new HandwrittenTree();
            yield return new GeneratedTree();
        }

        private static void OnBothTrees(Action<ITree> test)
        {
            foreach (var tree in Trees())
            {
                using (tree)
                {
                    test(tree);
                }
            }
        }

        [Test]
        public void TimeAssemblyExposesOnlyDesignPublicTypes()
        {
            var exportedTypes = typeof(TimeChannel).Assembly.GetExportedTypes();

            Assert.That(exportedTypes, Is.EquivalentTo(new[] { typeof(Time<>), typeof(TimeChannel), typeof(TimeChannelsAttribute) }));
        }

        [Test]
        public void HandwrittenFlatChannels_WorkWithoutSubclasses()
        {
            using var time = new Time<HandwrittenFlatChannels>();

            Assert.That(time.AllChannels.Count, Is.EqualTo(3));
            Assert.That(time.Channels.Gameplay.Name, Is.EqualTo("Gameplay"));
            Assert.That(time.Channels.Gameplay.Path, Is.EqualTo("Gameplay"));
            Assert.That(time.Channels.Gameplay.Parent, Is.Null);

            time.Channels.Gameplay.SetScale(0.5f);
            time.Channels.Ui.Pause();
            time.Tick(1f);

            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Ui.DeltaTime, Is.EqualTo(0f).Within(Delta));
            Assert.That(time.Channels.Effects.DeltaTime, Is.EqualTo(1f).Within(Delta));
        }

        [Test]
        public void HandwrittenAndGenerated_HaveSameChannelPaths()
        {
            using var handwritten = new Time<HandwrittenNestedChannels>();
            using var generated = new Time<GeneratedChannels>();

            var handwrittenPaths = handwritten.AllChannels.Select(c => c.Path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            var generatedPaths = generated.AllChannels.Select(c => c.Path).OrderBy(p => p, StringComparer.Ordinal).ToArray();

            Assert.That(generatedPaths, Is.EqualTo(handwrittenPaths));
        }

        [Test]
        public void Tick_AppliesUnscaledDeltaToChannels()
        {
            OnBothTrees(tree =>
            {
                tree.Tick(0.5f);

                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));
            });
        }

        [Test]
        public void AllChannels_AreTopologicalAndReadyBeforeFirstTick()
        {
            OnBothTrees(tree =>
            {
                Assert.That(tree.AllChannels.Count, Is.EqualTo(4));

                var indexByChannel = new Dictionary<TimeChannel, int>();
                for (var i = 0; i < tree.AllChannels.Count; i++)
                {
                    var channel = tree.AllChannels[i];
                    indexByChannel[channel] = i;
                    if (channel.Parent is not null)
                    {
                        Assert.That(indexByChannel.ContainsKey(channel.Parent), Is.True, "Parent must precede child");
                    }
                }

                tree.Tick(0.5f);

                foreach (var channel in tree.AllChannels)
                {
                    Assert.That(channel.ElapsedTime, Is.EqualTo(0.5d).Within(Delta), channel.Path);
                }
            });
        }

        [Test]
        public void ChannelIdentity_ReflectsNesting()
        {
            OnBothTrees(tree =>
            {
                Assert.That(tree.Hud.Name, Is.EqualTo("Hud"));
                Assert.That(tree.Hud.Path, Is.EqualTo("Gameplay.Hud"));
                Assert.That(tree.Hud.Parent, Is.SameAs(tree.Gameplay));
                Assert.That(tree.World.Path, Is.EqualTo("Gameplay.World"));
                Assert.That(tree.Gameplay.Path, Is.EqualTo("Gameplay"));
                Assert.That(tree.Gameplay.Parent, Is.Null);
                Assert.That(tree.Cutscene.Path, Is.EqualTo("Cutscene"));
            });
        }

        [Test]
        public void SetScale_AppliesOnlyToThatChannelAndDescendants()
        {
            OnBothTrees(tree =>
            {
                tree.Gameplay.SetScale(2f);

                tree.Tick(0.25f);

                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0.25f).Within(Delta));
                Assert.That(tree.Gameplay.Scale.CurrentValue, Is.EqualTo(2f).Within(Delta));
            });
        }

        [Test]
        public void SetScale_OnLeaf_AppliesOnlyToThatLeaf()
        {
            OnBothTrees(tree =>
            {
                tree.Hud.SetScale(0.5f);

                tree.Tick(1f);

                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.World.DeltaTime, Is.EqualTo(1f).Within(Delta));
                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(1f).Within(Delta));
            });
        }

        [TestCase(-0.5f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void SetScale_Invalid_ThrowsAndPreservesValue(float scale)
        {
            OnBothTrees(tree =>
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => tree.Gameplay.SetScale(scale));
                Assert.That(tree.Gameplay.Scale.CurrentValue, Is.EqualTo(1f).Within(Delta));
            });
        }

        [Test]
        public void Pause_StopsOnlyThatChannelAndFreezesElapsed()
        {
            OnBothTrees(tree =>
            {
                tree.Tick(0.5f);
                tree.Cutscene.Pause();

                tree.Tick(0.5f);

                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0f).Within(Delta));
                Assert.That(tree.Cutscene.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));
                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(1d).Within(Delta));
                Assert.That(tree.Cutscene.IsPaused.CurrentValue, Is.True);

                tree.Cutscene.Resume();
                tree.Tick(0.5f);

                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void PauseAll_PropagatesGlobalPauseAndResumeAll_RestoresFlow()
        {
            OnBothTrees(tree =>
            {
                var globalEvents = new List<bool>();
                using var sub = tree.IsGloballyPaused.Subscribe(v => globalEvents.Add(v));

                tree.PauseAll();
                Assert.That(tree.IsGloballyPaused.CurrentValue, Is.True);
                Assert.That(tree.Gameplay.IsPaused.CurrentValue, Is.False);
                Assert.That(tree.Gameplay.IsEffectivelyPaused.CurrentValue, Is.True);
                Assert.That(tree.Hud.IsEffectivelyPaused.CurrentValue, Is.True);
                Assert.That(tree.Hud.EffectiveScale.CurrentValue, Is.EqualTo(0f).Within(Delta));

                tree.Tick(0.5f);
                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0f).Within(Delta));
                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0f).Within(Delta));

                tree.ResumeAll();
                Assert.That(tree.IsGloballyPaused.CurrentValue, Is.False);
                Assert.That(tree.Hud.IsEffectivelyPaused.CurrentValue, Is.False);
                Assert.That(tree.Hud.EffectiveScale.CurrentValue, Is.EqualTo(1f).Within(Delta));

                tree.Tick(0.5f);
                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(globalEvents, Is.EqualTo(_expectedGlobalPauseSequence));
            });
        }

        [Test]
        public void PauseAll_DoesNotChangeIndividualChannelPauseState()
        {
            OnBothTrees(tree =>
            {
                tree.Cutscene.Pause();

                tree.PauseAll();
                tree.ResumeAll();
                tree.Tick(0.5f);

                Assert.That(tree.Cutscene.IsPaused.CurrentValue, Is.True);
                Assert.That(tree.Cutscene.IsEffectivelyPaused.CurrentValue, Is.True);
                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0f).Within(Delta));
                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void Tick_AccumulatesScaledElapsedInDoublePrecision()
        {
            OnBothTrees(tree =>
            {
                tree.Gameplay.SetScale(0.5f);

                tree.Tick(0.4f);
                tree.Tick(0.4f);

                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(0.4d).Within(Delta));
                Assert.That(tree.Cutscene.ElapsedTime, Is.EqualTo(0.8d).Within(Delta));
            });
        }

        [Test]
        public void StandaloneTimeChannel_OperatesWithoutThrowing()
        {
            var channel = new TimeChannel();

            Assert.That(channel.Name, Is.EqualTo(string.Empty));
            Assert.That(channel.Path, Is.EqualTo(string.Empty));
            Assert.That(channel.Parent, Is.Null);
            Assert.That(channel.Scale.CurrentValue, Is.EqualTo(1f));
            Assert.That(channel.EffectiveScale.CurrentValue, Is.EqualTo(1f));

            channel.SetScale(0.5f);
            Assert.That(channel.EffectiveScale.CurrentValue, Is.EqualTo(0.5f).Within(Delta));

            channel.Pause();
            Assert.That(channel.IsEffectivelyPaused.CurrentValue, Is.True);
            Assert.That(channel.EffectiveScale.CurrentValue, Is.EqualTo(0f).Within(Delta));
        }

        [Test]
        public void StepFrame_AdvancesChannel_IgnoringPauseAndGlobalPause()
        {
            OnBothTrees(tree =>
            {
                tree.Gameplay.SetScale(0.5f);
                tree.Gameplay.Pause();
                tree.Hud.SetScale(0.8f);
                tree.PauseAll();

                tree.StepFrame(1f);

                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0.4f).Within(Delta));
                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(1f).Within(Delta));
                Assert.That(tree.Hud.ElapsedTime, Is.EqualTo(0.4d).Within(Delta));
            });
        }

        [Test]
        public void TryGetChannel_FindsByFullPathIgnoringCase_AndRejectsLeafNameAndUnknown()
        {
            OnBothTrees(tree =>
            {
                Assert.That(tree.TryGetChannel("gameplay.hud", out var hud), Is.True);
                Assert.That(hud, Is.SameAs(tree.Hud));
                Assert.That(tree.TryGetChannel("Cutscene", out var cutscene), Is.True);
                Assert.That(cutscene, Is.SameAs(tree.Cutscene));
                Assert.That(tree.TryGetChannel("Hud", out _), Is.False);
                Assert.That(tree.TryGetChannel("Gameplay.Missing", out _), Is.False);
                Assert.That(tree.TryGetChannel(string.Empty, out _), Is.False);
                Assert.That(tree.TryGetChannel(null!, out _), Is.False);
            });
        }

        [Test]
        public void Hierarchy_EffectiveScale_MultipliesUpTheChainAndNotifiesSubscribers()
        {
            OnBothTrees(tree =>
            {
                var hudEffectiveScales = new List<float>();
                using var sub = tree.Hud.EffectiveScale.Subscribe(v => hudEffectiveScales.Add(v));

                tree.Gameplay.SetScale(0.5f);
                tree.Hud.SetScale(0.8f);

                Assert.That(tree.Hud.Scale.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
                Assert.That(tree.Hud.EffectiveScale.CurrentValue, Is.EqualTo(0.4f).Within(Delta));
                Assert.That(hudEffectiveScales, Is.EqualTo(_expectedHudEffectiveScales).Within(Delta));

                tree.Tick(1f);

                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0.4f).Within(Delta));
                Assert.That(tree.World.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void Hierarchy_ParentPause_StopsDescendantsAndSkipsAlreadyPausedSubtreeNotifications()
        {
            OnBothTrees(tree =>
            {
                tree.Hud.Pause();
                var hudPauseNotifications = 0;
                using var sub = tree.Hud.IsEffectivelyPaused.Subscribe(_ => hudPauseNotifications++);
                hudPauseNotifications = 0;

                tree.Gameplay.Pause();
                tree.Gameplay.Resume();

                Assert.That(hudPauseNotifications, Is.EqualTo(0));
                Assert.That(tree.Hud.IsEffectivelyPaused.CurrentValue, Is.True);
            });
        }

        [Test]
        public void Hierarchy_ParentScaleZero_StopsDescendants()
        {
            OnBothTrees(tree =>
            {
                tree.Gameplay.SetScale(0f);
                tree.Tick(0.5f);

                Assert.That(tree.Hud.EffectiveScale.CurrentValue, Is.EqualTo(0f).Within(Delta));
                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0f).Within(Delta));
                Assert.That(tree.World.DeltaTime, Is.EqualTo(0f).Within(Delta));
            });
        }

        [Test]
        public void NullChannelProperty_FailsFastInConstructorWithTypeAndPropertyName()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => _ = new Time<NullPropertyChannels>());

            Assert.That(ex!.Message, Does.Contain(nameof(NullPropertyChannels)));
            Assert.That(ex.Message, Does.Contain(nameof(NullPropertyChannels.Gameplay)));
        }

        [Test]
        public void DuplicateChannelInstance_FailsFastInConstructor()
        {
            Assert.Throws<InvalidOperationException>(() => _ = new Time<DuplicateInstanceChannels>());
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Tick_InvalidDelta_ThrowsAndDoesNotAdvance(float deltaTime)
        {
            OnBothTrees(tree =>
            {
                tree.Tick(0.5f);

                Assert.Throws<ArgumentOutOfRangeException>(() => tree.Tick(deltaTime));
                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));
            });
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void StepFrame_InvalidDelta_ThrowsAndDoesNotAdvance(float deltaTime)
        {
            OnBothTrees(tree =>
            {
                tree.StepFrame(0.5f);

                Assert.Throws<ArgumentOutOfRangeException>(() => tree.StepFrame(deltaTime));
                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));
            });
        }

        [Test]
        public void Dispose_IsIdempotentAndRejectsSubsequentMutations()
        {
            var time = new Time<HandwrittenNestedChannels>();
            var gameplay = time.Channels.Gameplay;

            time.Dispose();
            Assert.DoesNotThrow(() => time.Dispose());
            Assert.Throws<ObjectDisposedException>(() => time.Tick(0.1f));
            Assert.Throws<ObjectDisposedException>(() => time.StepFrame(0.1f));
            Assert.Throws<ObjectDisposedException>(() => time.PauseAll());
            Assert.Throws<ObjectDisposedException>(() => time.ResumeAll());
            Assert.Throws<ObjectDisposedException>(() => gameplay.Pause());
            Assert.Throws<ObjectDisposedException>(() => gameplay.SetScale(0.5f));
        }
    }
}
