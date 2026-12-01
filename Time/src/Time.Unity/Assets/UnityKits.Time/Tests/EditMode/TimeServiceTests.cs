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
        private static readonly TimeChannel _gameplay = new("Gameplay");
        private static readonly TimeChannel _ui = new("Ui");
        private static readonly TimeChannel _cutscene = new("Cutscene");
        private static readonly TimeChannel _game = new("Game");
        private static readonly TimeChannel _hud = new("Hud");

        [Test]
        public void Tick_AppliesUnscaledDeltaToChannels()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay);
            service.GetChannel(_ui);

            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(
                service.GetChannel(_gameplay).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
        }

        [Test]
        public void SetScale_AppliesOnlyToThatChannel()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay).SetScale(2f);
            service.GetChannel(_ui);

            service.Tick(0.25f);

            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0.25f).Within(Delta));
            Assert.That(
                service.GetChannel(_gameplay).Scale.CurrentValue,
                Is.EqualTo(2f).Within(Delta)
            );
        }

        [Test]
        public void SetScale_Negative_Throws()
        {
            using var service = new TimeService();

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                service.GetChannel(_gameplay).SetScale(-0.5f)
            );
        }

        [Test]
        public void SetPaused_StopsOnlyThatChannelAndFreezesElapsed()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay);
            service.GetChannel(_ui);
            service.Tick(0.5f);
            service.GetChannel(_ui).SetPaused(true);

            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0f).Within(Delta));
            Assert.That(
                service.GetChannel(_ui).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
            Assert.That(
                service.GetChannel(_gameplay).ElapsedTime.CurrentValue,
                Is.EqualTo(1f).Within(Delta)
            );
            Assert.That(service.GetChannel(_ui).IsPaused.CurrentValue, Is.True);
        }

        [Test]
        public void PauseAll_StopsAllChannels_ResumeAll_RestoresFlow()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay);
            service.GetChannel(_ui);

            service.PauseAll();
            Assert.That(service.IsGloballyPaused.CurrentValue, Is.True);
            service.Tick(0.5f);

            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0f).Within(Delta));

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
            service.GetChannel(_ui).SetPaused(true);

            service.PauseAll();
            service.ResumeAll();
            service.Tick(0.5f);

            Assert.That(service.GetChannel(_ui).IsPaused.CurrentValue, Is.True);
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Tick_AccumulatesScaledElapsed()
        {
            using var service = new TimeService();
            service.GetChannel(_gameplay).SetScale(0.5f);
            service.GetChannel(_ui);

            service.Tick(0.4f);
            service.Tick(0.4f);

            Assert.That(
                service.GetChannel(_gameplay).ElapsedTime.CurrentValue,
                Is.EqualTo(0.4f).Within(Delta)
            );
            Assert.That(
                service.GetChannel(_ui).ElapsedTime.CurrentValue,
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

            var state = service.GetChannel(_cutscene);
            service.Tick(0.5f);

            Assert.That(state.DeltaTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(state.ElapsedTime.CurrentValue, Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void CustomCategory_ScaleAndPauseAreIndependent()
        {
            using var service = new TimeService();
            service.GetChannel(_cutscene).SetScale(2f);
            service.GetChannel(_gameplay).SetPaused(true);
            service.GetChannel(_ui);

            service.Tick(0.25f);

            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(_gameplay), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0.25f).Within(Delta));

            service.GetChannel(_cutscene).SetPaused(true);
            service.Tick(0.25f);

            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0f).Within(Delta));
            Assert.That(
                service.GetChannel(_cutscene).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0.25f).Within(Delta));
        }

        [Test]
        public void StepFrame_AdvancesCustomCategory_IgnoringPause()
        {
            using var service = new TimeService();
            service.GetChannel(_cutscene).SetPaused(true);

            service.StepFrame(0.25f);

            Assert.That(service.GetDeltaTime(_cutscene), Is.EqualTo(0.25f).Within(Delta));
            Assert.That(
                service.GetChannel(_cutscene).ElapsedTime.CurrentValue,
                Is.EqualTo(0.25f).Within(Delta)
            );
        }

        [Test]
        public void GetChannel_StringLiteral_WorksAsCategory()
        {
            using var service = new TimeService();

            var byString = service.GetChannel("Cutscene");
            var byStruct = service.GetChannel(_cutscene);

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
            service.CreateChannel(_ui, _game);
            service.CreateChannel(_hud, _ui).SetScale(0.8f);

            var hud = service.GetChannel(_hud);
            Assert.That(hud.Parent, Is.EqualTo(_ui));
            Assert.That(hud.Scale.CurrentValue, Is.EqualTo(0.8f).Within(Delta));
            Assert.That(hud.EffectiveScale.CurrentValue, Is.EqualTo(0.4f).Within(Delta));
            Assert.That(
                service.GetChannel(_ui).EffectiveScale.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
            Assert.That(
                service.GetChannel(_game).EffectiveScale.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );

            service.Tick(1f);

            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0.4f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0.5f).Within(Delta));
            Assert.That(service.GetDeltaTime(_game), Is.EqualTo(0.5f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentScaleChange_PropagatesToDescendants()
        {
            using var service = new TimeService();
            service.CreateChannel(_ui, _game);
            service.CreateChannel(_hud, _ui).SetScale(0.8f);

            service.GetChannel(_game).SetScale(0.25f);

            Assert.That(
                service.GetChannel(_hud).EffectiveScale.CurrentValue,
                Is.EqualTo(0.2f).Within(Delta)
            );

            service.Tick(1f);

            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0.2f).Within(Delta));
        }

        [Test]
        public void Hierarchy_ParentPause_StopsDescendants()
        {
            using var service = new TimeService();
            service.CreateChannel(_ui, _game);
            service.CreateChannel(_hud, _ui);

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
            service.CreateChannel(_ui, _game);
            service.CreateChannel(_hud, _ui);

            service.GetChannel(_game).SetScale(0f);
            service.Tick(0.5f);

            Assert.That(
                service.GetChannel(_hud).EffectiveScale.CurrentValue,
                Is.EqualTo(0f).Within(Delta)
            );
            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0f).Within(Delta));
        }

        [Test]
        public void CreateChannel_Cycle_Throws()
        {
            using var service = new TimeService();
            service.CreateChannel(_ui, _game);
            service.CreateChannel(_hud, _ui);

            Assert.Throws<InvalidOperationException>(() => service.CreateChannel(_game, _hud));
            Assert.Throws<ArgumentException>(() => service.CreateChannel(_cutscene, _cutscene));
        }

        [Test]
        public void CreateChannel_ParentIsFixedAtCreation()
        {
            using var service = new TimeService();
            var hud = service.CreateChannel(_hud, _ui);

            Assert.That(service.CreateChannel(_hud, _ui), Is.SameAs(hud));
            Assert.That(service.GetChannel(_hud), Is.SameAs(hud));
            Assert.Throws<InvalidOperationException>(() => service.CreateChannel(_hud, _game));
            service.GetChannel(_cutscene);
            Assert.Throws<InvalidOperationException>(() => service.CreateChannel(_cutscene, _game));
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
                    service.GetChannel(_ui);
                }
            });

            Assert.DoesNotThrow(() => service.Tick(0.5f));
            Assert.That(created, Is.True);
            Assert.That(
                service.GetChannel(_ui).ElapsedTime.CurrentValue,
                Is.EqualTo(0f).Within(Delta)
            );

            service.Tick(0.5f);

            Assert.That(
                service.GetChannel(_ui).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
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
                    service.GetChannel(_ui);
                }
            });

            Assert.DoesNotThrow(() => service.StepFrame(0.5f));
            Assert.That(created, Is.True);
            Assert.That(
                service.GetChannel(_ui).ElapsedTime.CurrentValue,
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
                service.GetChannel(_gameplay).SetScale(scale)
            );
            Assert.That(
                service.GetChannel(_gameplay).Scale.CurrentValue,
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
            service.GetChannel(_gameplay);
            service.Tick(0.5f);

            Assert.Throws<ArgumentOutOfRangeException>(() => service.Tick(deltaTime));
            Assert.That(
                service.GetChannel(_gameplay).ElapsedTime.CurrentValue,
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
            service.GetChannel(_gameplay);
            service.StepFrame(0.5f);

            Assert.Throws<ArgumentOutOfRangeException>(() => service.StepFrame(deltaTime));
            Assert.That(
                service.GetChannel(_gameplay).ElapsedTime.CurrentValue,
                Is.EqualTo(0.5f).Within(Delta)
            );
        }

        [Test]
        public void StepFrame_Hierarchy_AppliesScaleProductIgnoringPause()
        {
            using var service = new TimeService();
            service.GetChannel(_game).SetScale(0.5f);
            service.CreateChannel(_ui, _game).SetPaused(true);
            service.CreateChannel(_hud, _ui).SetScale(0.8f);

            service.StepFrame(1f);

            Assert.That(service.GetDeltaTime(_hud), Is.EqualTo(0.4f).Within(Delta));
            Assert.That(service.GetDeltaTime(_ui), Is.EqualTo(0.5f).Within(Delta));
        }
    }
}
