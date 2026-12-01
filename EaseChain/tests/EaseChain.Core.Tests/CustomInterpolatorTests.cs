using System.Collections.Generic;
using NUnit.Framework;

namespace EaseChain.Tests
{
    [TestFixture]
    public class CustomInterpolatorTests
    {
        [SetUp]
        public void SetUp()
        {
            TweenEngine.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            TweenEngine.Clear();
        }

        [Test]
        public void CustomStructTypeTweensComponentWise()
        {
            var values = new List<Vec>();
            TweenHandle handle = Tween
                .Create<Vec, VecInterpolator>(new Vec(0f, 0f), new Vec(10f, 20f), 1f)
                .Start(values, (v, s) => s.Add(v));

            TweenEngine.Update(0.5f);
            Assert.That(values.Count, Is.EqualTo(1));
            Assert.That(values[0].X, Is.EqualTo(5f));
            Assert.That(values[0].Y, Is.EqualTo(10f));

            TweenEngine.Update(0.5f);
            Assert.That(values[1].X, Is.EqualTo(10f));
            Assert.That(values[1].Y, Is.EqualTo(20f));
            Assert.That(handle.IsAlive, Is.False);
        }
    }
}
