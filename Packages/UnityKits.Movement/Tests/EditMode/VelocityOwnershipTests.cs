using NUnit.Framework;

namespace UnityKits.Movement.Tests
{
    public sealed class VelocityOwnershipTests
    {
        [Test]
        public void None_DoesNotClaim()
        {
            Assert.That(VelocityOwnership.None.ClaimsOwnership, Is.False);
        }

        [Test]
        public void Claim_OutranksNone()
        {
            Assert.That(VelocityOwnership.Claim(0).Outranks(VelocityOwnership.None), Is.True);
            Assert.That(VelocityOwnership.None.Outranks(VelocityOwnership.Claim(0)), Is.False);
        }

        [Test]
        public void HigherPriority_OutranksLower()
        {
            Assert.That(VelocityOwnership.Claim(10).Outranks(VelocityOwnership.Claim(3)), Is.True);
            Assert.That(VelocityOwnership.Claim(3).Outranks(VelocityOwnership.Claim(10)), Is.False);
        }

        [Test]
        public void EqualPriority_DoesNotOutrank()
        {
            Assert.That(VelocityOwnership.Claim(5).Outranks(VelocityOwnership.Claim(5)), Is.False);
        }

        [Test]
        public void Fallback_ClaimsButIsOutrankedByAnyClaim()
        {
            Assert.That(VelocityOwnership.Fallback.ClaimsOwnership, Is.True);
            Assert.That(VelocityOwnership.Claim(0).Outranks(VelocityOwnership.Fallback), Is.True);
            Assert.That(VelocityOwnership.Fallback.Outranks(VelocityOwnership.Claim(0)), Is.False);
            Assert.That(VelocityOwnership.Fallback.Outranks(VelocityOwnership.None), Is.True);
        }
    }
}
