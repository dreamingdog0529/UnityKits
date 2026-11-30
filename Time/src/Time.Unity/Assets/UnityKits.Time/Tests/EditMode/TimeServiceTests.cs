using System;
using NUnit.Framework;
using R3;
using UnityKits.Time;

namespace UnityKits.Time.Tests
{
    public sealed class TimeServiceTests
    {
        private const float Delta = 0.0001f;

        // チャンネルはアプリ側が決めるものなので、テストでも使う側が自分で定義する
        private static readonly TimeChannel Gameplay = new("Gameplay");
        private static readonly TimeChannel Ui = new("Ui");
        private static readonly TimeChannel Cutscene = new("Cutscene");
        private static readonly TimeChannel Game = new("Game");
        private static readonly TimeChannel Hud = new("Hud");

        [Test]
        public void Tick_AppliesUnscaledDeltaToChannels()
        {
            using var service = new TimeService();
            service.GetChannel(Gameplay);
            service.GetChannel(Ui);

            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(Gameplay), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(
                service.GetChannel(Gameplay).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
        }

        [Test]
        public void SetScale_AppliesOnlyToThatChannel()
        {
            using var service = new TimeService();
            service.GetChannel(Gameplay).SetScale(2f);
            service.GetChannel(Ui);

            service.Tick(0.25f);

            Assert.That(service.GetDeltaTime(Gameplay), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0.25f).Within(Delta));
            Assert.That(
                service.GetChannel(Gameplay).Scale.CurrentValue,
                Is.EqualTo(2f).Within(Delta)
            );
        }

        [Test]
        public void SetScale_Negative_Throws()
        {
            using var service = new TimeService();

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                service.GetChannel(Gameplay).SetScale(-0.5f)
            );
        }

        [Test]
        public void SetPaused_StopsOnlyThatChannelAndFreezesElapsed()
        {
            using var service = new TimeService();
            service.GetChannel(Gameplay);
            service.GetChannel(Ui);
            service.Tick(0.5f);
            service.GetChannel(Ui).SetPaused(true);

            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0f).Within(Delta));
            Assert.That(
                service.GetChannel(Ui).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
            Assert.That(
                service.GetChannel(Gameplay).ElapsedTime.CurrentValue,
                Is.EqualTo(1f).Within(Delta)
            );
            Assert.That(service.GetChannel(Ui).IsPaused.CurrentValue, Is.True);
        }

        [Test]
        public void PauseAll_StopsAllChannels_ResumeAll_RestoresFlow()
        {
            using var service = new TimeService();
            service.GetChannel(Gameplay);
            service.GetChannel(Ui);

            service.PauseAll();
            Assert.That(service.IsGloballyPaused.CurrentValue, Is.True);
            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(Gameplay), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0f).Within(Delta));

            service.ResumeAll();
            Assert.That(service.IsGloballyPaused.CurrentValue, Is.False);
            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(Gameplay), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void PauseAll_DoesNotChangeIndividualChannelPauseState()
        {
            using var service = new TimeService();
            service.GetChannel(Gameplay);
            service.GetChannel(Ui).SetPaused(true);

            service.PauseAll();
            service.ResumeAll();
            service.Tick(0.5f);

            Assert.That(service.GetChannel(Ui).IsPaused.CurrentValue, Is.True);
            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(Gameplay), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Tick_AccumulatesScaledElapsed()
        {
            using var service = new TimeService();
            service.GetChannel(Gameplay).SetScale(0.5f);
            service.GetChannel(Ui);

            service.Tick(0.4f);
            service.Tick(0.4f);

            Assert.That(
                service.GetChannel(Gameplay).ElapsedTime.CurrentValue,
                Is.EqualTo(0.4f).Within(Delta)
            );
            Assert.That(
                service.GetChannel(Ui).ElapsedTime.CurrentValue,
                Is.EqualTo(0.8f).Within(Delta)
            );
        }

        [Test]
        public void GetChannel_ReturnsSameInstanceForSameName()
        {
            using var service = new TimeService();

            var first = service.GetChannel(new TimeChannel("Cutscene"));
            var second = service.GetChannel(new TimeChannel("Cutscene"));

            Assert.That(second, Is.SameAs(first));
        }

        [Test]
        public void GetChannel_CustomCategory_IsCreatedOnDemand()
        {
            using var service = new TimeService();

            var state = service.GetChannel(Cutscene);
            service.Tick(0.5f);

            Assert.That(state.DeltaTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(state.ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void CustomCategory_ScaleAndPauseAreIndependent()
        {
            using var service = new TimeService();
            service.GetChannel(Cutscene).SetScale(2f);
            service.GetChannel(Gameplay).SetPaused(true);
            service.GetChannel(Ui);

            service.Tick(0.25f);

            Assert.That(service.GetDeltaTime(Cutscene), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(Gameplay), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0.25f).Within(Delta));

            service.GetChannel(Cutscene).SetPaused(true);
            service.Tick(0.25f);

            Assert.That(service.GetDeltaTime(Cutscene), Is.EqualTo(0f).Within(Delta));
            Assert.That(
                service.GetChannel(Cutscene).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0.25f).Within(Delta));
        }

        [Test]
        public void StepFrame_AdvancesCustomCategory_IgnoringPause()
        {
            using var service = new TimeService();
            service.GetChannel(Cutscene).SetPaused(true);

            service.StepFrame(0.25f);

            Assert.That(service.GetDeltaTime(Cutscene), Is.EqualTo(0.25f).Within(Delta));
            Assert.That(
                service.GetChannel(Cutscene).ElapsedTime.CurrentValue,
                Is.EqualTo(0.25f).Within(Delta)
            );
        }

        [Test]
        public void GetChannel_StringLiteral_WorksAsCategory()
        {
            using var service = new TimeService();

            var byString = service.GetChannel("Cutscene");
            var byStruct = service.GetChannel(Cutscene);

            Assert.That(byString, Is.SameAs(byStruct));
        }

        [Test]
        public void TimeChannel_SameName_AreEqual()
        {
            var a = new TimeChannel("Cutscene");
            var b = new TimeChannel("Cutscene");
            var c = new TimeChannel("Gameplay");

            Assert.That(a == b, Is.True);
            Assert.That(a != c, Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a.Name, Is.EqualTo("Cutscene"));
        }

        [Test]
        public void TimeChannel_EmptyName_Throws()
        {
            Assert.Throws<ArgumentException>(() => new TimeChannel(""));
            Assert.Throws<ArgumentException>(() => new TimeChannel(" "));
            Assert.Throws<ArgumentException>(() => new TimeChannel(null));
        }

        [Test]
        public void FlatChannel_EffectiveScale_IsOwnScale_AndZeroWhenPaused()
        {
            using var service = new TimeService();
            var state = service.GetChannel(Gameplay);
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
            service.GetChannel(Game).SetScale(0.5f);
            service.CreateChannel(Ui, Game);
            service.CreateChannel(Hud, Ui).SetScale(0.8f);

            var hud = service.GetChannel(Hud);
            Assert.That(hud.Parent, Is.EqualTo(Ui));
            Assert.That(hud.Scale.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
            Assert.That(hud.EffectiveScale.CurrentValue, Is.EqualTo(0.4f).Within(Delta));
            Assert.That(
                service.GetChannel(Ui).EffectiveScale.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
            Assert.That(
                service.GetChannel(Game).EffectiveScale.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );

            service.Tick(1f);

            Assert.That(service.GetDeltaTime(Hud), Is.EqualTo(0.4f).Within(Delta));
            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(Game), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentScaleChange_PropagatesToDescendants()
        {
            using var service = new TimeService();
            service.CreateChannel(Ui, Game);
            service.CreateChannel(Hud, Ui).SetScale(0.8f);

            service.GetChannel(Game).SetScale(0.25f);

            Assert.That(
                service.GetChannel(Hud).EffectiveScale.CurrentValue,
                Is.EqualTo(0.2f).Within(Delta)
            );

            service.Tick(1f);

            Assert.That(service.GetDeltaTime(Hud), Is.EqualTo(0.2f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentPause_StopsDescendants()
        {
            using var service = new TimeService();
            service.CreateChannel(Ui, Game);
            service.CreateChannel(Hud, Ui);

            service.GetChannel(Ui).SetPaused(true);

            var hud = service.GetChannel(Hud);
            Assert.That(hud.IsPaused.CurrentValue, Is.False);
            Assert.That(hud.EffectiveScale.CurrentValue, Is.EqualTo(0f).Within(Delta));

            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(Hud), Is.EqualTo(0f).Within(Delta));
            Assert.That(hud.ElapsedTime.CurrentValue, Is.EqualTo(0f).Within(Delta));

            service.GetChannel(Ui).SetPaused(false);
            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(Hud), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentScaleZero_StopsDescendants()
        {
            using var service = new TimeService();
            service.CreateChannel(Ui, Game);
            service.CreateChannel(Hud, Ui);

            service.GetChannel(Game).SetScale(0f);
            service.Tick(0.5f);

            Assert.That(
                service.GetChannel(Hud).EffectiveScale.CurrentValue,
                Is.EqualTo(0f).Within(Delta)
            );
            Assert.That(service.GetDeltaTime(Hud), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0f).Within(Delta));
        }

        [Test]
        public void CreateChannel_Cycle_Throws()
        {
            using var service = new TimeService();
            service.CreateChannel(Ui, Game);
            service.CreateChannel(Hud, Ui);

            Assert.Throws<InvalidOperationException>(() => service.CreateChannel(Game, Hud));
            Assert.Throws<ArgumentException>(() => service.CreateChannel(Cutscene, Cutscene));
        }

        [Test]
        public void CreateChannel_ParentIsFixedAtCreation()
        {
            using var service = new TimeService();
            var hud = service.CreateChannel(Hud, Ui);

            Assert.That(service.CreateChannel(Hud, Ui), Is.SameAs(hud));
            Assert.That(service.GetChannel(Hud), Is.SameAs(hud));
            Assert.Throws<InvalidOperationException>(() => service.CreateChannel(Hud, Game));
            service.GetChannel(Cutscene);
            Assert.Throws<InvalidOperationException>(() => service.CreateChannel(Cutscene, Game));
        }

        [Test]
        public void Tick_ChannelCreatedFromObserver_DoesNotThrow()
        {
            using var service = new TimeService();
            var gameplay = service.GetChannel(Gameplay);
            var created = false;
            using var subscription = gameplay.DeltaTime.Subscribe(delta =>
            {
                if (delta > 0f && !created)
                {
                    created = true;
                    service.GetChannel(Ui);
                }
            });

            Assert.DoesNotThrow(() => service.Tick(0.5f));
            Assert.That(created, Is.True);
            Assert.That(
                service.GetChannel(Ui).ElapsedTime.CurrentValue,
                Is.EqualTo(0f).Within(Delta)
            );

            service.Tick(0.5f);

            Assert.That(
                service.GetChannel(Ui).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
        }

        [Test]
        public void StepFrame_ChannelCreatedFromObserver_DoesNotThrow()
        {
            using var service = new TimeService();
            var gameplay = service.GetChannel(Gameplay);
            var created = false;
            using var subscription = gameplay.DeltaTime.Subscribe(delta =>
            {
                if (delta > 0f && !created)
                {
                    created = true;
                    service.GetChannel(Ui);
                }
            });

            Assert.DoesNotThrow(() => service.StepFrame(0.5f));
            Assert.That(created, Is.True);
            Assert.That(
                service.GetChannel(Ui).ElapsedTime.CurrentValue,
                Is.EqualTo(0f).Within(Delta)
            );
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void SetScale_NonFinite_Throws(float scale)
        {
            using var service = new TimeService();

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                service.GetChannel(Gameplay).SetScale(scale)
            );
            Assert.That(
                service.GetChannel(Gameplay).Scale.CurrentValue,
                Is.EqualTo(1f).Within(Delta)
            );
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Tick_InvalidDelta_ThrowsAndDoesNotAdvance(float deltaTime)
        {
            using var service = new TimeService();
            service.GetChannel(Gameplay);
            service.Tick(0.5f);

            Assert.Throws<ArgumentOutOfRangeException>(() => service.Tick(deltaTime));
            Assert.That(
                service.GetChannel(Gameplay).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void StepFrame_InvalidDelta_ThrowsAndDoesNotAdvance(float deltaTime)
        {
            using var service = new TimeService();
            service.GetChannel(Gameplay);
            service.StepFrame(0.5f);

            Assert.Throws<ArgumentOutOfRangeException>(() => service.StepFrame(deltaTime));
            Assert.That(
                service.GetChannel(Gameplay).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
        }

        [Test]
        public void StepFrame_Hierarchy_AppliesScaleProductIgnoringPause()
        {
            using var service = new TimeService();
            service.GetChannel(Game).SetScale(0.5f);
            service.CreateChannel(Ui, Game).SetPaused(true);
            service.CreateChannel(Hud, Ui).SetScale(0.8f);

            service.StepFrame(1f);

            Assert.That(service.GetDeltaTime(Hud), Is.EqualTo(0.4f).Within(Delta));
            Assert.That(service.GetDeltaTime(Ui), Is.EqualTo(0.5f).Within(Delta));
        }
    }
}
