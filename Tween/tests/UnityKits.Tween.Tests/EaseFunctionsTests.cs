using System;
using NUnit.Framework;

namespace UnityKits.Tween.Tests
{
    [TestFixture]
    public sealed class EaseFunctionsTests
    {
        [Test]
        public void AllEases_ReturnExactBoundaryValues()
        {
            foreach (var ease in Enum.GetValues<Ease>())
            {
                Assert.That(EaseFunctions.Evaluate(ease, 0f), Is.EqualTo(0f), $"{ease} at t=0");
                Assert.That(EaseFunctions.Evaluate(ease, 1f), Is.EqualTo(1f), $"{ease} at t=1");
                Assert.That(EaseFunctions.Evaluate(ease, -0.5f), Is.EqualTo(0f), $"{ease} at t<0");
                Assert.That(EaseFunctions.Evaluate(ease, 1.5f), Is.EqualTo(1f), $"{ease} at t>1");

                for (var i = 1; i < 20; i++)
                {
                    var t = i / 20f;
                    var v = EaseFunctions.Evaluate(ease, t);
                    Assert.That(float.IsNaN(v), Is.False, $"{ease} at t={t} returned NaN");
                    Assert.That(float.IsInfinity(v), Is.False, $"{ease} at t={t} returned Infinity");
                }
            }
        }

        [TestCase(Ease.Linear)]
        [TestCase(Ease.InQuad)]
        [TestCase(Ease.OutQuad)]
        [TestCase(Ease.InOutQuad)]
        [TestCase(Ease.InCubic)]
        [TestCase(Ease.OutCubic)]
        [TestCase(Ease.InOutCubic)]
        [TestCase(Ease.InQuart)]
        [TestCase(Ease.OutQuart)]
        [TestCase(Ease.InOutQuart)]
        [TestCase(Ease.InQuint)]
        [TestCase(Ease.OutQuint)]
        [TestCase(Ease.InOutQuint)]
        [TestCase(Ease.InSine)]
        [TestCase(Ease.OutSine)]
        [TestCase(Ease.InOutSine)]
        [TestCase(Ease.InExpo)]
        [TestCase(Ease.OutExpo)]
        [TestCase(Ease.InOutExpo)]
        [TestCase(Ease.InCirc)]
        [TestCase(Ease.OutCirc)]
        [TestCase(Ease.InOutCirc)]
        public void MonotonicEases_IncreaseMonotonically(Ease ease)
        {
            var prev = 0f;
            for (var i = 1; i <= 100; i++)
            {
                var t = i / 100f;
                var current = EaseFunctions.Evaluate(ease, t);
                Assert.That(current, Is.GreaterThanOrEqualTo(prev - 1e-6f), $"{ease} decreased at t={t}");
                prev = current;
            }
        }

        [Test]
        public void OvershootEases_ExceedUnitRange()
        {
            var inBackMin = 0f;
            var outBackMax = 0f;
            var inOutBackMin = 0f;
            var inOutBackMax = 0f;
            var inElasticMin = 0f;
            var outElasticMax = 0f;
            var inOutElasticMin = 0f;
            var inOutElasticMax = 0f;

            for (var i = 1; i < 100; i++)
            {
                var t = i / 100f;
                inBackMin = MathF.Min(inBackMin, EaseFunctions.Evaluate(Ease.InBack, t));
                outBackMax = MathF.Max(outBackMax, EaseFunctions.Evaluate(Ease.OutBack, t));
                inOutBackMin = MathF.Min(inOutBackMin, EaseFunctions.Evaluate(Ease.InOutBack, t));
                inOutBackMax = MathF.Max(inOutBackMax, EaseFunctions.Evaluate(Ease.InOutBack, t));
                inElasticMin = MathF.Min(inElasticMin, EaseFunctions.Evaluate(Ease.InElastic, t));
                outElasticMax = MathF.Max(outElasticMax, EaseFunctions.Evaluate(Ease.OutElastic, t));
                inOutElasticMin = MathF.Min(inOutElasticMin, EaseFunctions.Evaluate(Ease.InOutElastic, t));
                inOutElasticMax = MathF.Max(inOutElasticMax, EaseFunctions.Evaluate(Ease.InOutElastic, t));
            }

            Assert.That(inBackMin, Is.LessThan(0f));
            Assert.That(outBackMax, Is.GreaterThan(1f));
            Assert.That(inOutBackMin, Is.LessThan(0f));
            Assert.That(inOutBackMax, Is.GreaterThan(1f));
            Assert.That(inElasticMin, Is.LessThan(0f));
            Assert.That(outElasticMax, Is.GreaterThan(1f));
            Assert.That(inOutElasticMin, Is.LessThan(0f));
            Assert.That(inOutElasticMax, Is.GreaterThan(1f));
        }

        [Test]
        public void Evaluate_NaNInfinityAndOutOfRangeEnum_AreSafe()
        {
            foreach (var ease in Enum.GetValues<Ease>())
            {
                Assert.That(EaseFunctions.Evaluate(ease, float.NaN), Is.EqualTo(0f), $"{ease} NaN");
                Assert.That(EaseFunctions.Evaluate(ease, float.NegativeInfinity), Is.EqualTo(0f), $"{ease} -Inf");
                Assert.That(EaseFunctions.Evaluate(ease, float.PositiveInfinity), Is.EqualTo(1f), $"{ease} +Inf");
            }

            Assert.That(EaseFunctions.Evaluate((Ease)255, 0.35f), Is.EqualTo(0.35f).Within(1e-6f));
            Assert.That(EaseFunctions.Evaluate(Ease.Linear, 0.42f), Is.EqualTo(0.42f).Within(1e-6f));
            Assert.That(
                EaseFunctions.Evaluate(Ease.InQuad, 0.3f) + EaseFunctions.Evaluate(Ease.OutQuad, 0.7f),
                Is.EqualTo(1f).Within(1e-5f)
            );
        }

        [Test]
        public void BounceEases_StayWithinZeroToOne()
        {
            Ease[] bounces = { Ease.InBounce, Ease.OutBounce, Ease.InOutBounce };
            foreach (var ease in bounces)
            {
                for (var i = 0; i <= 100; i++)
                {
                    var v = EaseFunctions.Evaluate(ease, i / 100f);
                    Assert.That(v, Is.InRange(-1e-5f, 1f + 1e-5f), $"{ease} out of [0,1]");
                }
            }
        }
    }
}
