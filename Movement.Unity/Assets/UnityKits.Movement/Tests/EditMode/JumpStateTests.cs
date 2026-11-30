using NUnit.Framework;

namespace UnityKits.Movement.Tests
{
    public sealed class JumpStateTests
    {
        [Test]
        public void AfterResetAndGrounded_TwoConsumesSucceedThirdFails()
        {
            var state = new JumpState();
            state.Reset(2);
            state.OnGrounded();

            Assert.That(state.TryConsume(), Is.True);
            Assert.That(state.TryConsume(), Is.True);
            Assert.That(state.TryConsume(), Is.False);
            Assert.That(state.Remaining, Is.EqualTo(0));
        }

        [Test]
        public void OnGrounded_RefillsCharges()
        {
            var state = new JumpState();
            state.Reset(2);
            state.OnGrounded();
            state.TryConsume();
            state.TryConsume();

            state.OnGrounded();

            Assert.That(state.Remaining, Is.EqualTo(2));
        }

        [Test]
        public void BeforeGrounded_NoChargesAvailable()
        {
            var state = new JumpState();
            state.Reset(2);

            Assert.That(state.TryConsume(), Is.False);
        }

        [Test]
        public void Coyote_ExpiresGroundJumpAfterWindow()
        {
            var state = new JumpState();
            state.Reset(1);
            state.OnGrounded();
            state.OnLeftGround(false);

            state.TickAirborne(0.05f, 0.1f);
            Assert.That(state.Remaining, Is.EqualTo(1));

            state.TickAirborne(0.06f, 0.1f);
            Assert.That(state.Remaining, Is.EqualTo(0));
        }

        [Test]
        public void Coyote_ZeroTimeNeverExpires()
        {
            var state = new JumpState();
            state.Reset(1);
            state.OnGrounded();
            state.OnLeftGround(false);

            state.TickAirborne(10f, 0f);
            Assert.That(state.Remaining, Is.EqualTo(1));
        }

        [Test]
        public void Coyote_NotArmedAfterJumping()
        {
            var state = new JumpState();
            state.Reset(2);
            state.OnGrounded();
            state.TryConsume();
            state.OnLeftGround(true);

            state.TickAirborne(1f, 0.05f);
            Assert.That(state.Remaining, Is.EqualTo(1));
        }

        [Test]
        public void Coyote_AirJumpBeforeExpiryKeepsRest()
        {
            var state = new JumpState();
            state.Reset(2);
            state.OnGrounded();
            state.OnLeftGround(false);
            Assert.That(state.TryConsume(), Is.True);
            Assert.That(state.Remaining, Is.EqualTo(1));

            state.TickAirborne(1f, 0.05f);
            Assert.That(state.Remaining, Is.EqualTo(1));
        }
    }
}
