using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Time.Tests
{
    [TimeChannels]
    public sealed partial class FlatGeneratedChannels
    {
        public sealed partial class GameplayChannel { }

        public sealed partial class UiChannel { }

        public sealed partial class EffectsChannel { }
    }

    [TimeChannels]
    public sealed partial class GeneratedChannels
    {
        public sealed partial class GameplayChannel
        {
            public sealed partial class HudChannel { }

            public sealed partial class WorldChannel { }
        }

        public sealed partial class CutsceneChannel { }
    }

    internal sealed class TestChannel : TimeChannel
    {
        public TestChannel(string name, string path, TimeChannel? parent = null)
            : base(name, path, parent) { }

        public void SetChildren(TimeChannel[] children) => InitializeChildren(children);
    }

    internal sealed class NullRootArrayChannelSet : ITimeChannelSet
    {
        public TimeChannel[] GetRootChannels() => null!;
    }

    internal sealed class NullRootEntryChannelSet : ITimeChannelSet
    {
        public TimeChannel[] GetRootChannels() => [null!];
    }

    internal sealed class DuplicateInstanceChannelSet : ITimeChannelSet
    {
        private readonly TestChannel _shared = new("Shared", "Shared");

        public TimeChannel[] GetRootChannels() => [_shared, _shared];
    }

    internal sealed class DuplicatePathChannelSet : ITimeChannelSet
    {
        public TimeChannel[] GetRootChannels() =>
            [new TestChannel("Gameplay", "Gameplay"), new TestChannel("gameplay", "gameplay")];
    }

    internal sealed class NullChildChannelSet : ITimeChannelSet
    {
        public TimeChannel[] GetRootChannels()
        {
            var root = new TestChannel("Gameplay", "Gameplay");
            root.SetChildren([null!]);
            return [root];
        }
    }

    [TestFixture]
    public sealed class TimeTests
    {
        private const float Delta = 0.0001f;
        private static readonly bool[] _expectedGlobalPauseSequence = [true, false];
        private static readonly bool[] _expectedPauseSequence = [true, false];
        private static readonly bool[] _expectedDoublePauseSequence = [true, false, true, false];
        private static readonly float[] _expectedSingleTwo = [2f];
        private static readonly float[] _expectedSingleHalf = [0.5f];
        private static readonly float[] _expectedHudEffectiveScales = [0.5f, 0.4f];

        [Test]
        public void TimeAssemblyExposesOnlyDesignPublicTypes()
        {
            var exportedTypes = typeof(TimeChannel)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace == "UnityKits.Time")
                .ToArray();

            Assert.That(
                exportedTypes,
                Is.EquivalentTo(
                    new[]
                    {
                        typeof(Time<>),
                        typeof(TimeChannel),
                        typeof(TimeChannelsAttribute),
                        typeof(ITimeChannelSet),
                    }
                )
            );
        }

        [Test]
        public void TimeFacade_DoesNotImplementIDisposable_AndTimeChannelIsAbstract()
        {
            Assert.That(typeof(IDisposable).IsAssignableFrom(typeof(Time<GeneratedChannels>)), Is.False);
            Assert.That(typeof(IDisposable).IsAssignableFrom(typeof(TimeChannel)), Is.False);
            Assert.That(typeof(TimeChannel).IsAbstract, Is.True);
        }

        [Test]
        public void FlatGeneratedChannels_WorkWithoutNesting()
        {
            var time = new Time<FlatGeneratedChannels>();

            Assert.That(time.AllChannels.Count, Is.EqualTo(3));
            Assert.That(time.Channels.Gameplay.Name, Is.EqualTo("Gameplay"));
            Assert.That(time.Channels.Gameplay.Path, Is.EqualTo("Gameplay"));
            Assert.That(time.Channels.Gameplay.Parent, Is.Null);
            Assert.That(time.Channels.Gameplay.Children, Is.Empty);

            time.Channels.Gameplay.Scale = 0.5f;
            time.Channels.Ui.Pause();
            time.Tick(1f);

            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Ui.DeltaTime, Is.EqualTo(0f).Within(Delta));
            Assert.That(time.Channels.Effects.DeltaTime, Is.EqualTo(1f).Within(Delta));
        }

        [Test]
        public void Tick_AppliesUnscaledDeltaToChannels()
        {
            var time = new Time<GeneratedChannels>();

            time.Tick(0.5f);

            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Cutscene.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));
        }

        [Test]
        public void AllChannels_AreTopologicalAndReadyBeforeFirstTick()
        {
            var time = new Time<GeneratedChannels>();

            Assert.That(time.AllChannels.Count, Is.EqualTo(4));

            var indexByChannel = new Dictionary<TimeChannel, int>();
            for (var i = 0; i < time.AllChannels.Count; i++)
            {
                var channel = time.AllChannels[i];
                indexByChannel[channel] = i;
                if (channel.Parent is not null)
                {
                    Assert.That(indexByChannel.ContainsKey(channel.Parent), Is.True, "Parent must precede child");
                }
            }

            time.Tick(0.5f);

            foreach (var channel in time.AllChannels)
            {
                Assert.That(channel.ElapsedTime, Is.EqualTo(0.5d).Within(Delta), channel.Path);
            }
        }

        [Test]
        public void ChannelIdentity_ReflectsNestingAndImmutableChildrenView()
        {
            var time = new Time<GeneratedChannels>();
            var gameplay = time.Channels.Gameplay;
            var hud = gameplay.Hud;
            var world = gameplay.World;
            var cutscene = time.Channels.Cutscene;

            Assert.That(hud.Name, Is.EqualTo("Hud"));
            Assert.That(hud.Path, Is.EqualTo("Gameplay.Hud"));
            Assert.That(hud.Parent, Is.SameAs(gameplay));
            Assert.That(world.Path, Is.EqualTo("Gameplay.World"));
            Assert.That(gameplay.Path, Is.EqualTo("Gameplay"));
            Assert.That(gameplay.Parent, Is.Null);
            Assert.That(cutscene.Path, Is.EqualTo("Cutscene"));

            Assert.That(gameplay.Children, Is.EqualTo(new TimeChannel[] { hud, world }));
            Assert.That(hud.Children, Is.Empty);
            Assert.That(cutscene.Children, Is.SameAs(hud.Children));
            Assert.That(gameplay.Children is IList<TimeChannel> list && list.IsReadOnly, Is.True);
        }

        [Test]
        public void Scale_AppliesOnlyToThatChannelAndDescendants()
        {
            var time = new Time<GeneratedChannels>();
            var scaleEvents = new List<float>();
            time.Channels.Gameplay.ScaleChanged += scaleEvents.Add;

            time.Channels.Gameplay.Scale = 2f;
            time.Channels.Gameplay.Scale = 2f;

            time.Tick(0.25f);

            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Cutscene.DeltaTime, Is.EqualTo(0.25f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(2f).Within(Delta));
            Assert.That(scaleEvents, Is.EqualTo(_expectedSingleTwo).Within(Delta));
        }

        [Test]
        public void Scale_OnLeaf_AppliesOnlyToThatLeaf()
        {
            var time = new Time<GeneratedChannels>();

            time.Channels.Gameplay.Hud.Scale = 0.5f;

            time.Tick(1f);

            Assert.That(time.Channels.Gameplay.Hud.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Gameplay.World.DeltaTime, Is.EqualTo(1f).Within(Delta));
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(1f).Within(Delta));
        }

        [TestCase(-0.5f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Scale_Invalid_ThrowsAndPreservesValue(float scale)
        {
            var time = new Time<GeneratedChannels>();

            Assert.Throws<ArgumentOutOfRangeException>(() => time.Channels.Gameplay.Scale = scale);
            Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(1f).Within(Delta));
        }

        [Test]
        public void Pause_StopsOnlyThatChannelAndFreezesElapsed()
        {
            var time = new Time<GeneratedChannels>();
            var pauseEvents = new List<bool>();
            time.Channels.Cutscene.IsPausedChanged += pauseEvents.Add;

            time.Tick(0.5f);
            time.Channels.Cutscene.Pause();
            time.Channels.Cutscene.IsPaused = true;

            time.Tick(0.5f);

            Assert.That(time.Channels.Cutscene.DeltaTime, Is.EqualTo(0f).Within(Delta));
            Assert.That(time.Channels.Cutscene.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));
            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(1d).Within(Delta));
            Assert.That(time.Channels.Cutscene.IsPaused, Is.True);

            time.Channels.Cutscene.Resume();
            time.Tick(0.5f);

            Assert.That(time.Channels.Cutscene.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(pauseEvents, Is.EqualTo(_expectedPauseSequence));
        }

        [Test]
        public void PauseAll_PropagatesGlobalPauseAndResumeAll_RestoresFlow()
        {
            var time = new Time<GeneratedChannels>();
            var globalEvents = new List<bool>();
            time.IsGloballyPausedChanged += globalEvents.Add;

            time.PauseAll();
            time.IsGloballyPaused = true;
            Assert.That(time.IsGloballyPaused, Is.True);
            Assert.That(time.Channels.Gameplay.IsPaused, Is.False);
            Assert.That(time.Channels.Gameplay.IsEffectivelyPaused, Is.True);
            Assert.That(time.Channels.Gameplay.Hud.IsEffectivelyPaused, Is.True);
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0f).Within(Delta));

            time.Tick(0.5f);
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0f).Within(Delta));
            Assert.That(time.Channels.Cutscene.DeltaTime, Is.EqualTo(0f).Within(Delta));

            time.ResumeAll();
            Assert.That(time.IsGloballyPaused, Is.False);
            Assert.That(time.Channels.Gameplay.Hud.IsEffectivelyPaused, Is.False);
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(1f).Within(Delta));

            time.Tick(0.5f);
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(globalEvents, Is.EqualTo(_expectedGlobalPauseSequence));
        }

        [Test]
        public void PauseAll_DoesNotChangeIndividualChannelPauseState()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Cutscene.Pause();

            time.PauseAll();
            time.ResumeAll();
            time.Tick(0.5f);

            Assert.That(time.Channels.Cutscene.IsPaused, Is.True);
            Assert.That(time.Channels.Cutscene.IsEffectivelyPaused, Is.True);
            Assert.That(time.Channels.Cutscene.DeltaTime, Is.EqualTo(0f).Within(Delta));
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Tick_AccumulatesScaledElapsedInDoublePrecision()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Scale = 0.5f;

            // float 精度（約7桁）では 10_000_000f + 0.01f が丸められて加算が消失する。
            time.Tick(10_000_000f);
            for (var i = 0; i < 100; i++)
            {
                time.Tick(0.01f);
            }

            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(5_000_000.5d).Within(1e-4d));
            Assert.That(time.Channels.Cutscene.ElapsedTime, Is.EqualTo(10_000_001.0d).Within(1e-4d));
        }

        [Test]
        public void StepFrame_AdvancesChannel_IgnoringPauseAndGlobalPause()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Scale = 0.5f;
            time.Channels.Gameplay.Pause();
            time.Channels.Gameplay.Hud.Scale = 0.8f;
            time.PauseAll();

            time.StepFrame(1f);

            Assert.That(time.Channels.Gameplay.Hud.DeltaTime, Is.EqualTo(0.4f).Within(Delta));
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Cutscene.DeltaTime, Is.EqualTo(1f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.ElapsedTime, Is.EqualTo(0.4d).Within(Delta));
        }

        [Test]
        public void TryGetChannel_FindsByFullPathIgnoringCase_AndRejectsLeafNameAndUnknown()
        {
            var time = new Time<GeneratedChannels>();

            Assert.That(time.TryGetChannel("gameplay.hud", out var hud), Is.True);
            Assert.That(hud, Is.SameAs(time.Channels.Gameplay.Hud));
            Assert.That(time.TryGetChannel("Cutscene", out var cutscene), Is.True);
            Assert.That(cutscene, Is.SameAs(time.Channels.Cutscene));
            Assert.That(time.TryGetChannel("Hud", out _), Is.False);
            Assert.That(time.TryGetChannel("Gameplay.Missing", out _), Is.False);
            Assert.That(time.TryGetChannel(string.Empty, out _), Is.False);
            Assert.That(time.TryGetChannel(null!, out _), Is.False);
        }

        [Test]
        public void Hierarchy_EffectiveScale_MultipliesUpTheChainAndNotifiesEvents()
        {
            var time = new Time<GeneratedChannels>();
            var hudEffectiveScales = new List<float>();
            time.Channels.Gameplay.Hud.EffectiveScaleChanged += hudEffectiveScales.Add;

            time.Channels.Gameplay.Scale = 0.5f;
            time.Channels.Gameplay.Hud.Scale = 0.8f;

            Assert.That(time.Channels.Gameplay.Hud.Scale, Is.EqualTo(0.8f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0.4f).Within(Delta));
            Assert.That(hudEffectiveScales, Is.EqualTo(_expectedHudEffectiveScales).Within(Delta));

            time.Tick(1f);

            Assert.That(time.Channels.Gameplay.Hud.DeltaTime, Is.EqualTo(0.4f).Within(Delta));
            Assert.That(time.Channels.Gameplay.World.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentPause_StopsDescendantsAndSkipsAlreadyPausedSubtreeNotifications()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Hud.Pause();
            var hudPauseNotifications = 0;
            time.Channels.Gameplay.Hud.IsEffectivelyPausedChanged += _ => hudPauseNotifications++;

            time.Channels.Gameplay.Pause();
            time.Channels.Gameplay.Resume();

            Assert.That(hudPauseNotifications, Is.EqualTo(0));
            Assert.That(time.Channels.Gameplay.Hud.IsEffectivelyPaused, Is.True);
        }

        [Test]
        public void Hierarchy_ParentScaleZero_StopsDescendantsAndRestoresWithoutPrecisionLoss()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Hud.Scale = 0.5f;
            time.Channels.Gameplay.Scale = 0f;
            time.Tick(0.5f);

            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.DeltaTime, Is.EqualTo(0f).Within(Delta));
            Assert.That(time.Channels.Gameplay.World.DeltaTime, Is.EqualTo(0f).Within(Delta));

            time.Channels.Gameplay.Scale = 2f;
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(1f).Within(Delta));
            Assert.That(time.Channels.Gameplay.World.EffectiveScale, Is.EqualTo(2f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ScaleChangeWhilePaused_AppliesOnResumeWithoutPrematureEffectiveScaleEvent()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Pause();

            var effectiveScaleEvents = new List<float>();
            time.Channels.Gameplay.Hud.EffectiveScaleChanged += effectiveScaleEvents.Add;

            time.Channels.Gameplay.Scale = 0.5f;
            Assert.That(effectiveScaleEvents, Is.Empty);
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0f).Within(Delta));

            time.Channels.Gameplay.Resume();
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(effectiveScaleEvents, Is.EqualTo(_expectedSingleHalf).Within(Delta));
        }

        [Test]
        public void InvalidChannelSet_NullRootArray_ThrowsInvalidOperationException()
        {
            Assert.Throws<InvalidOperationException>(() => _ = new Time<NullRootArrayChannelSet>());
        }

        [Test]
        public void InvalidChannelSet_NullRootEntry_ThrowsInvalidOperationException()
        {
            Assert.Throws<InvalidOperationException>(() => _ = new Time<NullRootEntryChannelSet>());
        }

        [Test]
        public void InvalidChannelSet_NullChildEntry_ThrowsInvalidOperationException()
        {
            Assert.Throws<InvalidOperationException>(() => _ = new Time<NullChildChannelSet>());
        }

        [Test]
        public void InvalidChannelSet_DuplicateInstance_ThrowsInvalidOperationException()
        {
            Assert.Throws<InvalidOperationException>(() => _ = new Time<DuplicateInstanceChannelSet>());
        }

        [Test]
        public void InvalidChannelSet_DuplicatePathCaseInsensitive_ThrowsInvalidOperationException()
        {
            Assert.Throws<InvalidOperationException>(() => _ = new Time<DuplicatePathChannelSet>());
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Tick_InvalidDelta_ThrowsAndDoesNotAdvance(float deltaTime)
        {
            var time = new Time<GeneratedChannels>();
            time.Tick(0.5f);

            Assert.Throws<ArgumentOutOfRangeException>(() => time.Tick(deltaTime));
            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void StepFrame_InvalidDelta_ThrowsAndDoesNotAdvance(float deltaTime)
        {
            var time = new Time<GeneratedChannels>();
            time.StepFrame(0.5f);

            Assert.Throws<ArgumentOutOfRangeException>(() => time.StepFrame(deltaTime));
            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));
        }

        [Test]
        public void Mutators_UpdateChannelAndTimeFacadeState()
        {
            var time = new Time<GeneratedChannels>();

            time.Channels.Gameplay.Scale = 0.5f;
            time.Channels.Gameplay.Pause();
            Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Gameplay.IsPaused, Is.True);

            time.Channels.Gameplay.Resume();
            time.Channels.Gameplay.IsPaused = true;
            time.Channels.Gameplay.IsPaused = false;
            Assert.That(time.Channels.Gameplay.IsPaused, Is.False);

            time.Tick(2f);
            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(1d).Within(Delta));
            Assert.That(time.Channels.Gameplay.Elapsed, Is.EqualTo(TimeSpan.FromSeconds(1d)));

            time.Channels.Gameplay.ResetElapsed();
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0f).Within(Delta));
            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(0d).Within(Delta));

            time.PauseAll();
            time.IsGloballyPaused = false;
            time.PauseAll();
            Assert.That(time.IsGloballyPaused, Is.True);

            time.Channels.Cutscene.Scale = 2f;
            time.Channels.Cutscene.Pause();
            time.ResetAll();

            Assert.That(time.IsGloballyPaused, Is.False);
            Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(1f).Within(Delta));
            Assert.That(time.Channels.Cutscene.Scale, Is.EqualTo(1f).Within(Delta));
            Assert.That(time.Channels.Cutscene.IsPaused, Is.False);
        }

        [Test]
        public void PauseScope_IsReferenceCounted_Idempotent_AndComposesWithExplicitPause()
        {
            var time = new Time<GeneratedChannels>();
            var pauseEvents = new List<bool>();
            var hudEffectiveEvents = new List<bool>();
            time.Channels.Gameplay.IsPausedChanged += pauseEvents.Add;
            time.Channels.Gameplay.Hud.IsEffectivelyPausedChanged += hudEffectiveEvents.Add;

            var scope1 = time.Channels.Gameplay.PauseScope();
            var scope2 = time.Channels.Gameplay.PauseScope();

            Assert.That(time.Channels.Gameplay.IsPaused, Is.True);
            Assert.That(time.Channels.Gameplay.Hud.IsEffectivelyPaused, Is.True);

            scope1.Dispose();
            scope1.Dispose();
            Assert.That(time.Channels.Gameplay.IsPaused, Is.True);

            time.Channels.Gameplay.Resume();
            Assert.That(time.Channels.Gameplay.IsPaused, Is.True);

            scope2.Dispose();
            Assert.That(time.Channels.Gameplay.IsPaused, Is.False);
            Assert.That(time.Channels.Gameplay.Hud.IsEffectivelyPaused, Is.False);

            // Explicit pause survives scope disposal.
            time.Channels.Gameplay.Pause();
            using (time.Channels.Gameplay.PauseScope())
            {
                Assert.That(time.Channels.Gameplay.IsPaused, Is.True);
            }

            Assert.That(time.Channels.Gameplay.IsPaused, Is.True);
            time.Channels.Gameplay.Resume();
            Assert.That(time.Channels.Gameplay.IsPaused, Is.False);

            Assert.That(pauseEvents, Is.EqualTo(_expectedDoublePauseSequence));
            Assert.That(hudEffectiveEvents, Is.EqualTo(_expectedDoublePauseSequence));
        }

        [Test]
        public void PauseAllScope_IsReferenceCounted_AndIdempotent()
        {
            var time = new Time<GeneratedChannels>();
            var events = new List<bool>();
            time.IsGloballyPausedChanged += events.Add;

            var scope1 = time.PauseAllScope();
            var scope2 = time.PauseAllScope();

            Assert.That(time.IsGloballyPaused, Is.True);
            Assert.That(time.Channels.Gameplay.Hud.IsEffectivelyPaused, Is.True);

            scope1.Dispose();
            scope1.Dispose();
            Assert.That(time.IsGloballyPaused, Is.True);

            scope2.Dispose();
            Assert.That(time.IsGloballyPaused, Is.False);
            Assert.That(time.Channels.Gameplay.Hud.IsEffectivelyPaused, Is.False);
            Assert.That(events, Is.EqualTo(_expectedGlobalPauseSequence));
        }

        [Test]
        public void ScaleScope_StacksMultiplicatively_AndRestoresCleanlyFromZero()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Scale = 0.5f;

            var slowMo = time.Channels.Gameplay.ScaleScope(0.5f);
            Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0.25f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0.25f).Within(Delta));

            var hitstop = time.Channels.Gameplay.ScaleScope(0f);
            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0f).Within(Delta));

            hitstop.Dispose();
            hitstop.Dispose();
            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0.25f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0.25f).Within(Delta));

            slowMo.Dispose();
            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0.5f).Within(Delta));
        }

        [TestCase(-0.5f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void ScaleScope_InvalidMultiplier_Throws(float multiplier)
        {
            var time = new Time<GeneratedChannels>();

            Assert.Throws<ArgumentOutOfRangeException>(() => time.Channels.Gameplay.ScaleScope(multiplier));
        }

        [Test]
        public async Task DelayAsync_RespectsScalePauseAndStepFrame()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Scale = 0.5f;

            var delayTask = time.Channels.Gameplay.DelayAsync(1.0f);
            Assert.That(delayTask.IsCompleted, Is.False);

            time.Tick(1.0f); // +0.5s scaled
            Assert.That(delayTask.IsCompleted, Is.False);

            using (time.Channels.Gameplay.PauseScope())
            {
                time.Tick(10.0f); // paused: +0s
                Assert.That(delayTask.IsCompleted, Is.False);

                // StepFrame advances ignoring pause.
                time.StepFrame(1.0f); // +0.5s scaled -> total 1.0s
            }

            await delayTask;
            Assert.That(delayTask.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public async Task DelayAsync_TimeSpanAndZeroDelay_WorkAsExpected()
        {
            var time = new Time<GeneratedChannels>();

            var zeroFloat = time.Channels.Gameplay.DelayAsync(0f);
            var zeroSpan = time.Channels.Gameplay.DelayAsync(TimeSpan.Zero);
            Assert.That(zeroFloat.IsCompletedSuccessfully, Is.True);
            Assert.That(zeroSpan.IsCompletedSuccessfully, Is.True);

            var spanTask = time.Channels.Gameplay.DelayAsync(TimeSpan.FromMilliseconds(500));
            time.Tick(0.25f);
            Assert.That(spanTask.IsCompleted, Is.False);
            time.Tick(0.25f);
            await spanTask;
            Assert.That(spanTask.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public void DelayAsync_Cancellation_CancelsImmediatelyOrMidFlight()
        {
            var time = new Time<GeneratedChannels>();

            using var preCanceled = new CancellationTokenSource();
            preCanceled.Cancel();
            var preTask = time.Channels.Gameplay.DelayAsync(1f, preCanceled.Token);
            Assert.That(preTask.IsCanceled, Is.True);

            using var cts = new CancellationTokenSource();
            var midTask = time.Channels.Gameplay.DelayAsync(5f, cts.Token);
            Assert.That(midTask.IsCompleted, Is.False);

            cts.Cancel();
            Assert.That(midTask.IsCanceled, Is.True);

            // Ticking afterwards does not throw or resurrect the canceled waiter.
            Assert.DoesNotThrow(() => time.Tick(10f));
        }

        [Test]
        public async Task DelayAsync_ResetElapsed_PreservesRemainingDuration()
        {
            var time = new Time<GeneratedChannels>();
            time.Tick(2.0f);

            var delayTask = time.Channels.Gameplay.DelayAsync(1.0f);
            time.Tick(0.4f); // 0.6s remaining
            time.Channels.Gameplay.ResetElapsed();

            time.Tick(0.5f); // 0.1s remaining
            Assert.That(delayTask.IsCompleted, Is.False);

            time.Tick(0.2f);
            await delayTask;
            Assert.That(delayTask.IsCompletedSuccessfully, Is.True);
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void DelayAsync_InvalidSeconds_Throws(float seconds)
        {
            var time = new Time<GeneratedChannels>();

            Assert.Throws<ArgumentOutOfRangeException>(() => time.Channels.Gameplay.DelayAsync(seconds));
        }

        [Test]
        public void DelayAsync_NegativeTimeSpan_Throws()
        {
            var time = new Time<GeneratedChannels>();

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                time.Channels.Gameplay.DelayAsync(TimeSpan.FromSeconds(-1))
            );
        }

        [Test]
        public void ScaleAndScopeMultiplicationOverflow_ClampsToFloatMaxAndNeverProducesNaN()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Scale = 1e20f;
            time.Channels.Gameplay.Hud.Scale = 1e20f;

            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(float.MaxValue));
            Assert.That(float.IsInfinity(time.Channels.Gameplay.Hud.EffectiveScale), Is.False);
            Assert.That(float.IsNaN(time.Channels.Gameplay.Hud.EffectiveScale), Is.False);

            // 0 * 極大倍率 でも NaN にならないこと。
            time.Tick(0f);
            Assert.That(time.Channels.Gameplay.Hud.DeltaTime, Is.EqualTo(0f));
            Assert.That(double.IsNaN(time.Channels.Gameplay.Hud.ElapsedTime), Is.False);

            using var s1 = time.Channels.Gameplay.ScaleScope(1e20f);
            using var s2 = time.Channels.Gameplay.ScaleScope(1e20f);
            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(float.MaxValue));

            time.Channels.Gameplay.Hud.Scale = 0f;
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0f));

            time.Tick(1e20f);
            Assert.That(float.IsInfinity(time.Channels.Gameplay.DeltaTime), Is.False);
            Assert.That(double.IsInfinity(time.Channels.Gameplay.ElapsedTime), Is.False);
            Assert.DoesNotThrow(() => _ = time.Channels.Gameplay.Elapsed);
        }

        [Test]
        public void EventReentrancy_ScaleAndPause_PreserveParentChildInvariants()
        {
            var time = new Time<GeneratedChannels>();
            var triggered = false;
            time.Channels.Gameplay.EffectiveScaleChanged += v =>
            {
                if (!triggered && Math.Abs(v - 0.5f) < Delta)
                {
                    triggered = true;
                    time.Channels.Gameplay.Scale = 0.25f;
                }
            };

            time.Channels.Gameplay.Scale = 0.5f;

            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0.25f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0.25f).Within(Delta));

            var pauseTriggered = false;
            time.IsGloballyPausedChanged += paused =>
            {
                if (!pauseTriggered && paused)
                {
                    pauseTriggered = true;
                    time.ResumeAll();
                }
            };

            time.PauseAll();
            Assert.That(time.IsGloballyPaused, Is.False);
            Assert.That(time.Channels.Gameplay.IsEffectivelyPaused, Is.False);
            Assert.That(time.Channels.Gameplay.Hud.IsEffectivelyPaused, Is.False);
        }

        [Test]
        public void EventHandlerException_CompletesSubtreePropagationAndRethrows()
        {
            var time = new Time<GeneratedChannels>();
            var childNotified = false;
            time.Channels.Gameplay.EffectiveScaleChanged += _ => throw new InvalidOperationException("parent boom");
            time.Channels.Gameplay.Hud.EffectiveScaleChanged += _ => childNotified = true;

            Assert.Throws<InvalidOperationException>(() => time.Channels.Gameplay.Scale = 0.5f);

            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(childNotified, Is.True);
        }

        [Test]
        public void ScopeCreation_WhenEventHandlerThrows_RollsBackScopeWithoutLeak()
        {
            var time = new Time<GeneratedChannels>();

            Action<bool> throwGlobal = paused =>
            {
                if (paused)
                    throw new InvalidOperationException("global boom");
            };
            time.IsGloballyPausedChanged += throwGlobal;
            Assert.Throws<InvalidOperationException>(() => time.PauseAllScope());
            time.IsGloballyPausedChanged -= throwGlobal;
            Assert.That(time.IsGloballyPaused, Is.False);
            Assert.That(time.Channels.Gameplay.IsEffectivelyPaused, Is.False);

            Action<bool> throwPause = paused =>
            {
                if (paused)
                    throw new InvalidOperationException("pause boom");
            };
            time.Channels.Gameplay.IsPausedChanged += throwPause;
            Assert.Throws<InvalidOperationException>(() => time.Channels.Gameplay.PauseScope());
            time.Channels.Gameplay.IsPausedChanged -= throwPause;
            Assert.That(time.Channels.Gameplay.IsPaused, Is.False);
            Assert.That(time.Channels.Gameplay.Hud.IsEffectivelyPaused, Is.False);

            Action<float> throwScale = scale =>
            {
                if (scale < 0.9f)
                    throw new InvalidOperationException("scale boom");
            };
            time.Channels.Gameplay.EffectiveScaleChanged += throwScale;
            Assert.Throws<InvalidOperationException>(() => time.Channels.Gameplay.ScaleScope(0.5f));
            time.Channels.Gameplay.EffectiveScaleChanged -= throwScale;
            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(1f).Within(Delta));
            Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(1f).Within(Delta));
        }

        [Test]
        public void ResetAndResetAll_PreserveActiveScopesAndRestoreAfterScopeDispose()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Scale = 2f;
            time.Channels.Gameplay.Pause();
            time.PauseAll();

            using (var globalScope = time.PauseAllScope())
            using (var pauseScope = time.Channels.Gameplay.PauseScope())
            using (var scaleScope = time.Channels.Gameplay.ScaleScope(0.5f))
            {
                time.ResetAll();

                Assert.That(time.IsGloballyPaused, Is.True);
                Assert.That(time.Channels.Gameplay.IsPaused, Is.True);
                Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(1f).Within(Delta));
                Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0f).Within(Delta));

                globalScope.Dispose();
                pauseScope.Dispose();
                Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0.5f).Within(Delta));

                scaleScope.Dispose();
            }

            Assert.That(time.IsGloballyPaused, Is.False);
            Assert.That(time.Channels.Gameplay.IsPaused, Is.False);
            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(1f).Within(Delta));
        }

        [Test]
        public async Task DelayAsync_MidFlightCancellation_PreservesCancellationToken()
        {
            var time = new Time<GeneratedChannels>();
            using var cts = new CancellationTokenSource();

            var task = time.Channels.Gameplay.DelayAsync(5f, cts.Token);
            cts.Cancel();

            var ex = Assert.ThrowsAsync<TaskCanceledException>(async () => await task);
            Assert.That(ex, Is.Not.Null);
            Assert.That(ex!.CancellationToken, Is.EqualTo(cts.Token));
        }

        [Test]
        public async Task DelayAsync_MultipleWaiters_CompleteInExactDueOrder()
        {
            var time = new Time<GeneratedChannels>();

            var t1 = time.Channels.Gameplay.DelayAsync(0.2f);
            var t2 = time.Channels.Gameplay.DelayAsync(0.5f);
            var t3 = time.Channels.Gameplay.DelayAsync(0.5f);
            var t4 = time.Channels.Gameplay.DelayAsync(1.0f);

            time.Tick(0.6f);

            await Task.WhenAll(t1, t2, t3);
            Assert.That(t1.IsCompletedSuccessfully, Is.True);
            Assert.That(t2.IsCompletedSuccessfully, Is.True);
            Assert.That(t3.IsCompletedSuccessfully, Is.True);
            Assert.That(t4.IsCompleted, Is.False);

            time.Tick(0.4f);
            await t4;
            Assert.That(t4.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public void DelayAsync_ConcurrentCancelAndTick_AlwaysSettlesCleanly()
        {
            var time = new Time<GeneratedChannels>();
            for (var i = 0; i < 64; i++)
            {
                using var cts = new CancellationTokenSource();
                var delayTask = time.Channels.Gameplay.DelayAsync(0.1f, cts.Token);
                var cancelTask = Task.Run(() => cts.Cancel());
                time.Tick(0.2f);
                cancelTask.GetAwaiter().GetResult();

                Assert.That(delayTask.IsCompleted, Is.True);
                Assert.That(delayTask.IsCompletedSuccessfully || delayTask.IsCanceled, Is.True);
                Assert.That(delayTask.IsFaulted, Is.False);
            }
        }

        [Test]
        public void TickAndStepFrameZero_ResetDeltaTimeAndNegativeZeroAccepted()
        {
            var time = new Time<GeneratedChannels>();
            time.Channels.Gameplay.Scale = -0.0f;
            Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(0f));

            time.Channels.Gameplay.Scale = 1f;
            time.Tick(0.5f);
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(Delta));

            time.Tick(0f);
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0f));
            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));

            time.StepFrame(0f);
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0f));
            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(0.5d).Within(Delta));

            using var preCanceled = new CancellationTokenSource();
            preCanceled.Cancel();
            var zeroCanceled = time.Channels.Gameplay.DelayAsync(0f, preCanceled.Token);
            Assert.That(zeroCanceled.IsCanceled, Is.True);
        }

        [Test]
        public void ScaleScope_NonLifoDispose_MaintainsExactProduct()
        {
            var time = new Time<GeneratedChannels>();
            var first = time.Channels.Gameplay.ScaleScope(0.5f);
            var second = time.Channels.Gameplay.ScaleScope(0.25f);

            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0.125f).Within(Delta));

            first.Dispose();
            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(0.25f).Within(Delta));

            second.Dispose();
            Assert.That(time.Channels.Gameplay.EffectiveScale, Is.EqualTo(1f).Within(Delta));
        }
    }
}
