using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using R3;
using UnityKits.Foundation.Time;

namespace UnityKits.Foundation.Time.Tests
{
    // 手書き経路の定義。生成経路の定義と形を揃える。型名と同名のメンバーは置けないため、型名は Channel 接尾辞とし、入口の名前は接尾辞を落とした形にする
    public sealed class HandwrittenChannels
    {
        public GameplayChannel Gameplay { get; } = new GameplayChannel();

        public CutsceneChannel Cutscene { get; } = new CutsceneChannel();

        public sealed class GameplayChannel : TimeChannelNode
        {
            public HudChannel Hud { get; } = new HudChannel();

            public WorldChannel World { get; } = new WorldChannel();

            public sealed class HudChannel : TimeChannelNode { }

            public sealed class WorldChannel : TimeChannelNode { }
        }

        public sealed class CutsceneChannel : TimeChannelNode { }
    }

    // 生成経路の定義。入れ子の骨組みだけを書き、残りはソースジェネレータが補う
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

    public sealed class StandaloneChannel : TimeChannelNode { }

    public sealed class TimeServiceTests
    {
        private const float Delta = 0.0001f;

        private interface ITree : IDisposable
        {
            TimeChannelNode Gameplay { get; }

            TimeChannelNode Hud { get; }

            TimeChannelNode World { get; }

            TimeChannelNode Cutscene { get; }

            IReadOnlyList<TimeChannelNode> AllChannels { get; }

            bool IsGloballyPaused { get; }

            bool TryFind(string path, out TimeChannelNode channel);

            void PauseAll();

            void ResumeAll();

            void Tick(float unscaledDeltaTime);

            void StepFrame(float deltaTime);
        }

        private sealed class HandwrittenTree : ITree
        {
            private readonly Time<HandwrittenChannels> _time = new Time<HandwrittenChannels>();

            public TimeChannelNode Gameplay => _time.Channels.Gameplay;

            public TimeChannelNode Hud => _time.Channels.Gameplay.Hud;

            public TimeChannelNode World => _time.Channels.Gameplay.World;

            public TimeChannelNode Cutscene => _time.Channels.Cutscene;

            public IReadOnlyList<TimeChannelNode> AllChannels => _time.AllChannels;

            public bool IsGloballyPaused => _time.IsGloballyPaused.CurrentValue;

            public bool TryFind(string path, out TimeChannelNode channel) => _time.TryFind(path, out channel);

            public void PauseAll() => _time.PauseAll();

            public void ResumeAll() => _time.ResumeAll();

            public void Tick(float unscaledDeltaTime) => _time.Tick(unscaledDeltaTime);

            public void StepFrame(float deltaTime) => _time.StepFrame(deltaTime);

            public void Dispose() => _time.Dispose();
        }

        private sealed class GeneratedTree : ITree
        {
            private readonly Time<GeneratedChannels> _time = new Time<GeneratedChannels>();

            public TimeChannelNode Gameplay => _time.Channels.Gameplay;

            public TimeChannelNode Hud => _time.Channels.Gameplay.Hud;

            public TimeChannelNode World => _time.Channels.Gameplay.World;

            public TimeChannelNode Cutscene => _time.Channels.Cutscene;

            public IReadOnlyList<TimeChannelNode> AllChannels => _time.AllChannels;

            public bool IsGloballyPaused => _time.IsGloballyPaused.CurrentValue;

            public bool TryFind(string path, out TimeChannelNode channel) => _time.TryFind(path, out channel);

            public void PauseAll() => _time.PauseAll();

            public void ResumeAll() => _time.ResumeAll();

            public void Tick(float unscaledDeltaTime) => _time.Tick(unscaledDeltaTime);

            public void StepFrame(float deltaTime) => _time.StepFrame(deltaTime);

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
        public void HandwrittenAndGenerated_HaveSameShape()
        {
            Assert.That(DescribeShape(typeof(GeneratedChannels)), Is.EqualTo(DescribeShape(typeof(HandwrittenChannels))));
        }

        private static List<string> DescribeShape(Type rootType)
        {
            var shape = new List<string>();
            CollectShape(rootType, string.Empty, shape);
            return shape;
        }

        private static void CollectShape(Type type, string prefix, List<string> shape)
        {
            foreach (var nested in type.GetNestedTypes().OrderBy(t => t.Name, StringComparer.Ordinal))
            {
                Assert.That(nested.Name, Does.EndWith("Channel"));
                var accessorName = nested.Name.Substring(0, nested.Name.Length - "Channel".Length);
                var path = prefix.Length == 0 ? accessorName : prefix + "." + accessorName;
                var property = type.GetProperty(accessorName);
                Assert.That(property, Is.Not.Null, $"{type.Name} に {accessorName} プロパティがありません");
                Assert.That(property.PropertyType, Is.EqualTo(nested));
                Assert.That(typeof(TimeChannelNode).IsAssignableFrom(nested), Is.True, $"{path} が TimeChannelNode を継承していません");
                shape.Add(path);
                CollectShape(nested, path, shape);
            }
        }

        [Test]
        public void Tick_AppliesUnscaledDeltaToChannels()
        {
            OnBothTrees(tree =>
            {
                tree.Tick(0.5f);

                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void Binding_CreatesEveryChannelBeforeFirstTick()
        {
            OnBothTrees(tree =>
            {
                Assert.That(tree.AllChannels.Count, Is.EqualTo(4));

                tree.Tick(0.5f);

                foreach (var channel in tree.AllChannels)
                {
                    Assert.That(channel.ElapsedTime, Is.EqualTo(0.5f).Within(Delta), channel.Path);
                }
            });
        }

        [Test]
        public void Node_PathParentAndName_ReflectNesting()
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
        public void SetScale_AppliesOnlyToThatChannel()
        {
            OnBothTrees(tree =>
            {
                tree.Gameplay.SetScale(2f);

                tree.Tick(0.25f);

                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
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

        [Test]
        public void SetScale_Negative_Throws()
        {
            OnBothTrees(tree =>
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => tree.Gameplay.SetScale(-0.5f));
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
                Assert.That(tree.Cutscene.ElapsedTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(1f).Within(Delta));
                Assert.That(tree.Cutscene.IsPaused.CurrentValue, Is.True);

                tree.Cutscene.Resume();
                tree.Tick(0.5f);

                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void PauseAll_StopsAllChannels_ResumeAll_RestoresFlow()
        {
            OnBothTrees(tree =>
            {
                tree.PauseAll();
                Assert.That(tree.IsGloballyPaused, Is.True);
                tree.Tick(0.5f);

                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0f).Within(Delta));
                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0f).Within(Delta));

                tree.ResumeAll();
                Assert.That(tree.IsGloballyPaused, Is.False);
                tree.Tick(0.5f);

                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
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
                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0f).Within(Delta));
                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void Tick_AccumulatesScaledElapsed()
        {
            OnBothTrees(tree =>
            {
                tree.Gameplay.SetScale(0.5f);

                tree.Tick(0.4f);
                tree.Tick(0.4f);

                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(0.4f).Within(Delta));
                Assert.That(tree.Cutscene.ElapsedTime, Is.EqualTo(0.8f).Within(Delta));
            });
        }

        [Test]
        public void UnboundNode_Operations_Throw()
        {
            var node = new StandaloneChannel();

            Assert.Throws<InvalidOperationException>(() => node.Pause());
            Assert.Throws<InvalidOperationException>(() => node.SetScale(1f));
            Assert.Throws<InvalidOperationException>(() =>
            {
                var _ = node.DeltaTime;
            });
            Assert.That(node.Name, Is.EqualTo("StandaloneChannel"));
            Assert.That(node.Path, Is.EqualTo("StandaloneChannel"));
        }

        [Test]
        public void GetChannel_ReturnsSameStateForSameNode()
        {
            using var service = new TimeService();
            using var time = new Time<HandwrittenChannels>(service);
            var node = time.Channels.Gameplay;

            Assert.That(service.GetChannel(node), Is.SameAs(node.State));
            Assert.That(service.GetDeltaTime(node), Is.EqualTo(node.DeltaTime).Within(Delta));
        }

        [Test]
        public void Tick_ChannelCreatedDuringNotification_IsNotAdvancedUntilNextTick()
        {
            using var service = new TimeService();
            var first = new StandaloneChannel();
            var state = service.GetChannel(first);
            var created = new StandaloneChannel();
            ITimeChannelState createdState = null;
            var armed = false;
            using var subscription = state.DeltaTime.Subscribe(_ =>
            {
                if (armed && createdState == null)
                {
                    createdState = service.GetChannel(created);
                }
            });
            armed = true;

            service.Tick(0.5f);

            Assert.That(createdState, Is.Not.Null);
            Assert.That(createdState.ElapsedTime.CurrentValue, Is.EqualTo(0f).Within(Delta));

            service.Tick(0.5f);

            Assert.That(createdState.ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void GetChannel_Null_Throws()
        {
            using var service = new TimeService();

            Assert.Throws<ArgumentNullException>(() => service.GetChannel(null));
        }

        [Test]
        public void StepFrame_AdvancesChannel_IgnoringPause()
        {
            OnBothTrees(tree =>
            {
                tree.Cutscene.Pause();

                tree.StepFrame(0.25f);

                Assert.That(tree.Cutscene.DeltaTime, Is.EqualTo(0.25f).Within(Delta));
                Assert.That(tree.Cutscene.ElapsedTime, Is.EqualTo(0.25f).Within(Delta));
            });
        }

        [Test]
        public void TryFind_FindsByFullPathIgnoringCase_AndRejectsLeafNameAndUnknown()
        {
            OnBothTrees(tree =>
            {
                Assert.That(tree.TryFind("gameplay.hud", out var hud), Is.True);
                Assert.That(hud, Is.SameAs(tree.Hud));
                Assert.That(tree.TryFind("Cutscene", out var cutscene), Is.True);
                Assert.That(cutscene, Is.SameAs(tree.Cutscene));
                Assert.That(tree.TryFind("Hud", out _), Is.False);
                Assert.That(tree.TryFind("Gameplay.Missing", out _), Is.False);
                Assert.That(tree.TryFind("Missing", out _), Is.False);
            });
        }

        [Test]
        public void FlatChannel_EffectiveScale_IsOwnScale_AndZeroWhenPaused()
        {
            OnBothTrees(tree =>
            {
                var gameplay = tree.Gameplay;
                gameplay.SetScale(0.5f);

                Assert.That(gameplay.Parent, Is.Null);
                Assert.That(gameplay.EffectiveScale.CurrentValue, Is.EqualTo(0.5f).Within(Delta));

                gameplay.Pause();

                Assert.That(gameplay.EffectiveScale.CurrentValue, Is.EqualTo(0f).Within(Delta));
                Assert.That(gameplay.Scale.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void Hierarchy_EffectiveScale_MultipliesUpTheChain()
        {
            OnBothTrees(tree =>
            {
                tree.Gameplay.SetScale(0.5f);
                tree.Hud.SetScale(0.8f);

                Assert.That(tree.Hud.Scale.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
                Assert.That(tree.Hud.EffectiveScale.CurrentValue, Is.EqualTo(0.4f).Within(Delta));
                Assert.That(tree.Gameplay.EffectiveScale.CurrentValue, Is.EqualTo(0.5f).Within(Delta));

                tree.Tick(1f);

                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0.4f).Within(Delta));
                Assert.That(tree.World.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void Hierarchy_ParentScaleChange_PropagatesToDescendants()
        {
            OnBothTrees(tree =>
            {
                tree.Hud.SetScale(0.8f);

                tree.Gameplay.SetScale(0.25f);

                Assert.That(tree.Hud.EffectiveScale.CurrentValue, Is.EqualTo(0.2f).Within(Delta));

                tree.Tick(1f);

                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0.2f).Within(Delta));
            });
        }

        [Test]
        public void Hierarchy_ParentPause_StopsDescendants()
        {
            OnBothTrees(tree =>
            {
                tree.Gameplay.Pause();

                Assert.That(tree.Hud.IsPaused.CurrentValue, Is.False);
                Assert.That(tree.Hud.IsEffectivelyPaused.CurrentValue, Is.True);
                Assert.That(tree.Hud.EffectiveScale.CurrentValue, Is.EqualTo(0f).Within(Delta));

                tree.Tick(0.5f);

                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0f).Within(Delta));
                Assert.That(tree.Hud.ElapsedTime, Is.EqualTo(0f).Within(Delta));

                tree.Gameplay.Resume();
                Assert.That(tree.Hud.IsEffectivelyPaused.CurrentValue, Is.False);
                tree.Tick(0.5f);

                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void OwnPause_IsEffectivelyPaused_Too()
        {
            OnBothTrees(tree =>
            {
                tree.Hud.Pause();

                Assert.That(tree.Hud.IsPaused.CurrentValue, Is.True);
                Assert.That(tree.Hud.IsEffectivelyPaused.CurrentValue, Is.True);
                Assert.That(tree.World.IsEffectivelyPaused.CurrentValue, Is.False);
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
        public void Tick_ChannelCreatedFromObserver_DoesNotThrow()
        {
            using var service = new TimeService();
            using var time = new Time<HandwrittenChannels>(service);
            var gameplay = time.Channels.Gameplay;
            var created = false;
            TimeChannelNode late = null;
            using var subscription = gameplay.State.DeltaTime.Subscribe(delta =>
            {
                if (delta > 0f && !created)
                {
                    created = true;
                    late = new StandaloneChannel();
                    service.GetChannel(late);
                }
            });

            Assert.DoesNotThrow(() => service.Tick(0.5f));
            Assert.That(created, Is.True);
            Assert.That(service.GetChannel(late).ElapsedTime.CurrentValue, Is.EqualTo(0f).Within(Delta));

            service.Tick(0.5f);

            Assert.That(service.GetChannel(late).ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void StepFrame_ChannelCreatedFromObserver_DoesNotThrow()
        {
            using var service = new TimeService();
            using var time = new Time<HandwrittenChannels>(service);
            var gameplay = time.Channels.Gameplay;
            var created = false;
            TimeChannelNode late = null;
            using var subscription = gameplay.State.DeltaTime.Subscribe(delta =>
            {
                if (delta > 0f && !created)
                {
                    created = true;
                    late = new StandaloneChannel();
                    service.GetChannel(late);
                }
            });

            Assert.DoesNotThrow(() => service.StepFrame(0.5f));
            Assert.That(created, Is.True);
            Assert.That(service.GetChannel(late).ElapsedTime.CurrentValue, Is.EqualTo(0f).Within(Delta));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void SetScale_NonFinite_Throws(float scale)
        {
            OnBothTrees(tree =>
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => tree.Gameplay.SetScale(scale));
                Assert.That(tree.Gameplay.Scale.CurrentValue, Is.EqualTo(1f).Within(Delta));
            });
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
                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(0.5f).Within(Delta));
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
                Assert.That(tree.Gameplay.ElapsedTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }

        [Test]
        public void StepFrame_Hierarchy_AppliesScaleProductIgnoringPause()
        {
            OnBothTrees(tree =>
            {
                tree.Gameplay.SetScale(0.5f);
                tree.Gameplay.Pause();
                tree.Hud.SetScale(0.8f);

                tree.StepFrame(1f);

                Assert.That(tree.Hud.DeltaTime, Is.EqualTo(0.4f).Within(Delta));
                Assert.That(tree.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            });
        }
    }
}
