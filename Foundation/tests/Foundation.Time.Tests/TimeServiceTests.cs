using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using R3;
using UnityKits.Foundation.Time;

namespace UnityKits.Foundation.Time.Tests
{
    [TimeChannels]
    public enum TestChannel
    {
        Gameplay,
        Cutscene,
        Game,

        [TimeChannelParent(TestChannel.Game)]
        Ui,

        [TimeChannelParent(TestChannel.Ui)]
        Hud,
    }

    public enum UnmarkedChannel
    {
        Something,
    }

    [TimeChannels]
    public enum OtherChannel
    {
        Alpha,
    }

    // 手書き経路の定義クラス。生成経路の定義クラスと All と TryFind の形を揃える
    public static class ExtraChannels
    {
        public static readonly DefinedTimeChannel Boss = new("Boss");

        public static IReadOnlyList<DefinedTimeChannel> All { get; } = new[] { Boss };

        public static bool TryFind(string name, out DefinedTimeChannel channel)
        {
            foreach (var candidate in All)
            {
                if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    channel = candidate;
                    return true;
                }
            }

            channel = null;
            return false;
        }
    }

    public sealed class TimeServiceTests
    {
        private const float Delta = 0.0001f;

        private static readonly TimeChannel<TestChannel> _gameplay = TestChannels.Gameplay;
        private static readonly TimeChannel<TestChannel> _cutscene = TestChannels.Cutscene;
        private static readonly TimeChannel<TestChannel> _game = TestChannels.Game;
        private static readonly TimeChannel<TestChannel> _ui = TestChannels.Ui;
        private static readonly TimeChannel<TestChannel> _hud = TestChannels.Hud;

        [Test]
        public void Tick_AppliesUnscaledDeltaToChannels()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay);
            service.GetChannel(_cutscene);

            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetChannel(_gameplay).ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void SetScale_AppliesOnlyToThatChannel()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay).SetScale(2f);
            service.GetChannel(_cutscene);

            service.Tick(0.25f);

            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0.25f).Within(Delta));
            Assert.That(service.GetChannel(_gameplay).Scale.CurrentValue, Is.EqualTo(2f).Within(Delta));
        }

        [Test]
        public void SetScale_Negative_Throws()
        {
            using var service = new TimeService();

            Assert.Throws<ArgumentOutOfRangeException>(() => service.GetChannel(_gameplay).SetScale(-0.5f));
        }

        [Test]
        public void SetPaused_StopsOnlyThatChannelAndFreezesElapsed()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay);
            service.GetChannel(_cutscene);
            service.Tick(0.5f);
            service.GetChannel(_cutscene).SetPaused(true);

            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetChannel(_cutscene).ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetChannel(_gameplay).ElapsedTime.CurrentValue, Is.EqualTo(1f).Within(Delta));
            Assert.That(service.GetChannel(_cutscene).IsPaused.CurrentValue, Is.True);
        }

        [Test]
        public void PauseAll_StopsAllChannels_ResumeAll_RestoresFlow()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay);
            service.GetChannel(_cutscene);

            service.PauseAll();
            Assert.That(service.IsGloballyPaused.CurrentValue, Is.True);
            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0f).Within(Delta));

            service.ResumeAll();
            Assert.That(service.IsGloballyPaused.CurrentValue, Is.False);
            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void PauseAll_DoesNotChangeIndividualChannelPauseState()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay);
            service.GetChannel(_cutscene).SetPaused(true);

            service.PauseAll();
            service.ResumeAll();
            service.Tick(0.5f);

            Assert.That(service.GetChannel(_cutscene).IsPaused.CurrentValue, Is.True);
            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Tick_AccumulatesScaledElapsed()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay).SetScale(0.5f);
            service.GetChannel(_cutscene);

            service.Tick(0.4f);
            service.Tick(0.4f);

            Assert.That(service.GetChannel(_gameplay).ElapsedTime.CurrentValue, Is.EqualTo(0.4f).Within(Delta));
            Assert.That(service.GetChannel(_cutscene).ElapsedTime.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
        }

        [Test]
        public void GetChannel_ReturnsSameInstanceForSameChannel()
        {
            using var service = new TimeService();

            var first = service.GetChannel(_cutscene);
            var second = service.GetChannel(TimeChannel<TestChannel>.Create(TestChannel.Cutscene));

            Assert.That(second, Is.SameAs(first));
        }

        [Test]
        public void GetChannel_DefinedChannel_IsCreatedOnDemand()
        {
            using var service = new TimeService();

            var state = service.GetChannel(_cutscene);
            service.Tick(0.5f);

            Assert.That(state.DeltaTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(state.ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void DefinedChannel_ScaleAndPauseAreIndependent()
        {
            using var service = new TimeService();
            service.GetChannel(_cutscene).SetScale(2f);
            service.GetChannel(_gameplay).SetPaused(true);
            service.GetChannel(ExtraChannels.Boss);

            service.Tick(0.25f);

            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(ExtraChannels.Boss), Is.EqualTo(0.25f).Within(Delta));

            service.GetChannel(_cutscene).SetPaused(true);
            service.Tick(0.25f);

            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetChannel(_cutscene).ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(ExtraChannels.Boss), Is.EqualTo(0.25f).Within(Delta));
        }

        [Test]
        public void StepFrame_AdvancesDefinedChannel_IgnoringPause()
        {
            using var service = new TimeService();
            service.GetChannel(_cutscene).SetPaused(true);

            service.StepFrame(0.25f);

            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0.25f).Within(Delta));
            Assert.That(service.GetChannel(_cutscene).ElapsedTime.CurrentValue, Is.EqualTo(0.25f).Within(Delta));
        }

        [Test]
        public void TryFind_FindsByNameIgnoringCase_AndRejectsUnknown()
        {
            Assert.That(TestChannels.TryFind("cutscene", out var channel), Is.True);
            Assert.That(channel, Is.EqualTo(_cutscene));
            Assert.That(TestChannels.TryFind("Missing", out _), Is.False);
            Assert.That(ExtraChannels.TryFind("BOSS", out var boss), Is.True);
            Assert.That(boss, Is.SameAs(ExtraChannels.Boss));
            Assert.That(ExtraChannels.TryFind("Missing", out _), Is.False);
        }

        [Test]
        public void TimeChannel_SameValue_AreEqual()
        {
            var a = TimeChannel<TestChannel>.Create(TestChannel.Cutscene);
            var b = TimeChannel<TestChannel>.Create(TestChannel.Cutscene);
            var c = TimeChannel<TestChannel>.Create(TestChannel.Gameplay);

            Assert.That(a == b, Is.True);
            Assert.That(a != c, Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a.Name, Is.EqualTo("Cutscene"));
            Assert.That(a.Value, Is.EqualTo(TestChannel.Cutscene));
        }

        [Test]
        public void Factory_UndeclaredValue_Throws()
        {
            Assert.Throws<ArgumentException>(() => TimeChannel<TestChannel>.Create((TestChannel)999));
        }

        [Test]
        public void Factory_EnumWithoutAttribute_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => TimeChannel<UnmarkedChannel>.Create(UnmarkedChannel.Something));
        }

        [Test]
        public void Factory_ParentOfOtherKind_Throws()
        {
            Assert.Throws<ArgumentException>(() => TimeChannel<TestChannel>.Create(TestChannel.Hud, ExtraChannels.Boss));
            Assert.Throws<ArgumentException>(() => TimeChannel<TestChannel>.Create(TestChannel.Hud, TimeChannel<OtherChannel>.Create(OtherChannel.Alpha)));
        }

        [Test]
        public void Factory_Cycle_Throws()
        {
            var game = TimeChannel<TestChannel>.Create(TestChannel.Game);
            var ui = TimeChannel<TestChannel>.Create(TestChannel.Ui, game);

            Assert.Throws<InvalidOperationException>(() => TimeChannel<TestChannel>.Create(TestChannel.Game, ui));
            Assert.Throws<InvalidOperationException>(() => TimeChannel<TestChannel>.Create(TestChannel.Game, game));
        }

        [Test]
        public void DefinedTimeChannel_EmptyName_Throws()
        {
            Assert.Throws<ArgumentException>(() => new DefinedTimeChannel(""));
            Assert.Throws<ArgumentException>(() => new DefinedTimeChannel(" "));
            Assert.Throws<ArgumentException>(() => new DefinedTimeChannel(null));
        }

        [Test]
        public void GetChannel_NullOrDefault_Throws()
        {
            using var service = new TimeService();

            Assert.Throws<ArgumentNullException>(() => service.GetChannel(null));
            Assert.Throws<ArgumentException>(() => service.GetChannel(default(TimeChannel<TestChannel>)));
        }

        [Test]
        public void RegisterAll_CreatesEveryGeneratedChannel()
        {
            using var service = new TimeService();

            TestChannels.RegisterAll(service);
            service.Tick(0.5f);

            Assert.That(TestChannels.All.Count, Is.EqualTo(5));
            foreach (var channel in TestChannels.All)
            {
                Assert.That(service.GetChannel(channel).ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
            }
        }

        [Test]
        public void Handwritten_AllCoversEveryDefinedChannel()
        {
            var defined = typeof(ExtraChannels).GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.FieldType == typeof(DefinedTimeChannel)).Select(field => (DefinedTimeChannel)field.GetValue(null)).ToList();

            Assert.That(ExtraChannels.All, Is.EquivalentTo(defined));
        }

        [Test]
        public void FlatChannel_EffectiveScale_IsOwnScale_AndZeroWhenPaused()
        {
            using var service = new TimeService();
            var state = service.GetChannel(_gameplay);
            state.SetScale(0.5f);

            Assert.That(state.Parent, Is.Null);
            Assert.That(state.EffectiveScale.CurrentValue, Is.EqualTo(0.5f).Within(Delta));

            state.SetPaused(true);

            Assert.That(state.EffectiveScale.CurrentValue, Is.EqualTo(0f).Within(Delta));
            Assert.That(state.Scale.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Hierarchy_EffectiveScale_MultipliesUpTheChain()
        {
            using var service = new TimeService();
            service.GetChannel(_game).SetScale(0.5f);
            service.GetChannel(_hud).SetScale(0.8f);

            var hud = service.GetChannel(_hud);
            Assert.That(hud.Parent, Is.EqualTo((ITimeChannel)_ui));
            Assert.That(hud.Scale.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
            Assert.That(hud.EffectiveScale.CurrentValue, Is.EqualTo(0.4f).Within(Delta));
            Assert.That(service.GetChannel(_ui).EffectiveScale.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetChannel(_game).EffectiveScale.CurrentValue, Is.EqualTo(0.5f).Within(Delta));

            service.Tick(1f);

            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0.4f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(_game), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentScaleChange_PropagatesToDescendants()
        {
            using var service = new TimeService();
            service.GetChannel(_hud).SetScale(0.8f);

            service.GetChannel(_game).SetScale(0.25f);

            Assert.That(service.GetChannel(_hud).EffectiveScale.CurrentValue, Is.EqualTo(0.2f).Within(Delta));

            service.Tick(1f);

            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0.2f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentPause_StopsDescendants()
        {
            using var service = new TimeService();
            service.GetChannel(_hud);

            service.GetChannel(_ui).SetPaused(true);

            var hud = service.GetChannel(_hud);
            Assert.That(hud.IsPaused.CurrentValue, Is.False);
            Assert.That(hud.EffectiveScale.CurrentValue, Is.EqualTo(0f).Within(Delta));

            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0f).Within(Delta));
            Assert.That(hud.ElapsedTime.CurrentValue, Is.EqualTo(0f).Within(Delta));

            service.GetChannel(_ui).SetPaused(false);
            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentScaleZero_StopsDescendants()
        {
            using var service = new TimeService();
            service.GetChannel(_hud);

            service.GetChannel(_game).SetScale(0f);
            service.Tick(0.5f);

            Assert.That(service.GetChannel(_hud).EffectiveScale.CurrentValue, Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentIsFixedAtFirstAccess()
        {
            using var service = new TimeService();
            var hud = service.GetChannel(_hud);

            var conflicting = TimeChannel<TestChannel>.Create(TestChannel.Hud, _game);
            Assert.That(service.GetChannel(conflicting), Is.SameAs(hud));
            Assert.That(hud.Parent, Is.EqualTo((ITimeChannel)_ui));
        }

        [Test]
        public void Tick_ChannelCreatedFromObserver_DoesNotThrow()
        {
            using var service = new TimeService();
            var gameplay = service.GetChannel(_gameplay);
            var created = false;
            using var subscription = gameplay.DeltaTime.Subscribe(delta =>
            {
                if (delta > 0f && !created)
                {
                    created = true;
                    service.GetChannel(_cutscene);
                }
            });

            Assert.DoesNotThrow(() => service.Tick(0.5f));
            Assert.That(created, Is.True);
            Assert.That(service.GetChannel(_cutscene).ElapsedTime.CurrentValue, Is.EqualTo(0f).Within(Delta));

            service.Tick(0.5f);

            Assert.That(service.GetChannel(_cutscene).ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void StepFrame_ChannelCreatedFromObserver_DoesNotThrow()
        {
            using var service = new TimeService();
            var gameplay = service.GetChannel(_gameplay);
            var created = false;
            using var subscription = gameplay.DeltaTime.Subscribe(delta =>
            {
                if (delta > 0f && !created)
                {
                    created = true;
                    service.GetChannel(_cutscene);
                }
            });

            Assert.DoesNotThrow(() => service.StepFrame(0.5f));
            Assert.That(created, Is.True);
            Assert.That(service.GetChannel(_cutscene).ElapsedTime.CurrentValue, Is.EqualTo(0f).Within(Delta));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void SetScale_NonFinite_Throws(float scale)
        {
            using var service = new TimeService();

            Assert.Throws<ArgumentOutOfRangeException>(() => service.GetChannel(_gameplay).SetScale(scale));
            Assert.That(service.GetChannel(_gameplay).Scale.CurrentValue, Is.EqualTo(1f).Within(Delta));
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Tick_InvalidDelta_ThrowsAndDoesNotAdvance(float deltaTime)
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay);
            service.Tick(0.5f);

            Assert.Throws<ArgumentOutOfRangeException>(() => service.Tick(deltaTime));
            Assert.That(service.GetChannel(_gameplay).ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void StepFrame_InvalidDelta_ThrowsAndDoesNotAdvance(float deltaTime)
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay);
            service.StepFrame(0.5f);

            Assert.Throws<ArgumentOutOfRangeException>(() => service.StepFrame(deltaTime));
            Assert.That(service.GetChannel(_gameplay).ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void StepFrame_Hierarchy_AppliesScaleProductIgnoringPause()
        {
            using var service = new TimeService();
            service.GetChannel(_game).SetScale(0.5f);
            service.GetChannel(_ui).SetPaused(true);
            service.GetChannel(_hud).SetScale(0.8f);

            service.StepFrame(1f);

            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0.4f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0.5f).Within(Delta));
        }
    }
}
