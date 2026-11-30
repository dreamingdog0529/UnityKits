using System;
using NUnit.Framework;

namespace EaseChain.Tests
{
    [TestFixture]
    public class EasingTests
    {
        private static readonly Ease[] _allEases = (Ease[])Enum.GetValues(typeof(Ease));

        [Test]
        public void ThereAre31Eases()
        {
            Assert.That(_allEases.Length, Is.EqualTo(31));
        }

        [Test]
        public void EveryEaseStartsAtZeroAndEndsAtOne()
        {
            foreach (Ease ease in _allEases)
            {
                Assert.That(
                    Easing.Evaluate(ease, 0f),
                    Is.EqualTo(0f).Within(0.001f),
                    $"{ease} at 0"
                );
                Assert.That(
                    Easing.Evaluate(ease, 1f),
                    Is.EqualTo(1f).Within(0.001f),
                    $"{ease} at 1"
                );
            }
        }

        [Test]
        public void KnownMidpointValues()
        {
            Assert.That(Easing.Evaluate(Ease.Linear, 0.37f), Is.EqualTo(0.37f).Within(1e-6f));
            Assert.That(Easing.Evaluate(Ease.InQuad, 0.5f), Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(Easing.Evaluate(Ease.OutQuad, 0.5f), Is.EqualTo(0.75f).Within(1e-6f));
            Assert.That(Easing.Evaluate(Ease.InCubic, 0.5f), Is.EqualTo(0.125f).Within(1e-6f));
            Assert.That(Easing.Evaluate(Ease.OutCubic, 0.5f), Is.EqualTo(0.875f).Within(1e-6f));
            Assert.That(Easing.Evaluate(Ease.InOutSine, 0.5f), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(Easing.Evaluate(Ease.InExpo, 0.5f), Is.EqualTo(0.03125f).Within(1e-6f));
            Assert.That(Easing.Evaluate(Ease.OutBounce, 0.5f), Is.EqualTo(0.765625f).Within(1e-6f));
        }

        [Test]
        public void OutBackOvershootsAboveOne()
        {
            Assert.That(Easing.Evaluate(Ease.OutBack, 0.5f), Is.GreaterThan(1f));
        }

        [Test]
        public void EvaluateClampsInput()
        {
            Assert.That(Easing.Evaluate(Ease.InQuad, -1f), Is.EqualTo(0f).Within(1e-6f));
            Assert.That(Easing.Evaluate(Ease.InQuad, 2f), Is.EqualTo(1f).Within(1e-6f));
        }
    }
}
