using System;
using NUnit.Framework;

namespace Foundation.Tests
{
    [TestFixture]
    public class ThrowTests
    {
        private enum SampleEnum
        {
            None = 0,
            One = 1,
        }

        [Test]
        public void IfArgumentNullClassPassesForNonNull()
        {
            string value = "text";
            Assert.DoesNotThrow(() => Throw.IfArgumentNull(value));
        }

        [Test]
        public void IfArgumentNullClassThrowsWithCallerExpressionAsParamName()
        {
            string? myValue = null;

            ArgumentNullException? ex = Assert.Throws<ArgumentNullException>(() =>
                Throw.IfArgumentNull(myValue)
            );

            Assert.That(ex!.ParamName, Is.EqualTo("myValue"));
        }

        [Test]
        public void IfArgumentNullStructPassesForValue()
        {
            int? value = 42;
            Assert.DoesNotThrow(() => Throw.IfArgumentNull(value));
        }

        [Test]
        public void IfArgumentNullStructThrowsForNull()
        {
            int? structValue = null;

            ArgumentNullException? ex = Assert.Throws<ArgumentNullException>(() =>
                Throw.IfArgumentNull(structValue)
            );

            Assert.That(ex!.ParamName, Is.EqualTo("structValue"));
        }

        [Test]
        public void IfArgumentNullOrEmptyNullThrowsArgumentNull()
        {
            string? text = null;
            Assert.Throws<ArgumentNullException>(() => Throw.IfArgumentNullOrEmpty(text));
        }

        [Test]
        public void IfArgumentNullOrEmptyEmptyThrowsArgument()
        {
            string text = string.Empty;

            ArgumentException? ex = Assert.Throws<ArgumentException>(() =>
                Throw.IfArgumentNullOrEmpty(text)
            );

            Assert.That(ex!.GetType(), Is.EqualTo(typeof(ArgumentException)));
            Assert.That(ex.ParamName, Is.EqualTo("text"));
        }

        [Test]
        public void IfArgumentNullOrEmptyPassesForText()
        {
            Assert.DoesNotThrow(() => Throw.IfArgumentNullOrEmpty("abc"));
        }

        [Test]
        public void IfArgumentNullOrWhiteSpaceWhiteSpaceThrowsArgument()
        {
            Assert.Throws<ArgumentException>(() => Throw.IfArgumentNullOrWhiteSpace("   "));
        }

        [Test]
        public void IfArgumentNullOrWhiteSpaceNullThrowsArgumentNull()
        {
            Assert.Throws<ArgumentNullException>(() => Throw.IfArgumentNullOrWhiteSpace(null));
        }

        [Test]
        public void IfArgumentNullOrWhiteSpacePassesForText()
        {
            Assert.DoesNotThrow(() => Throw.IfArgumentNullOrWhiteSpace(" a "));
        }

        [Test]
        public void IfArgumentOutOfRangePassesInsideAndAtBounds()
        {
            Assert.DoesNotThrow(() => Throw.IfArgumentOutOfRange(0, 0, 10));
            Assert.DoesNotThrow(() => Throw.IfArgumentOutOfRange(10, 0, 10));
            Assert.DoesNotThrow(() => Throw.IfArgumentOutOfRange(5, 0, 10));
        }

        [Test]
        public void IfArgumentOutOfRangeThrowsOutsideWithParamName()
        {
            int level = 11;

            ArgumentOutOfRangeException? ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
                Throw.IfArgumentOutOfRange(level, 0, 10)
            );

            Assert.That(ex!.ParamName, Is.EqualTo("level"));
            Assert.That(ex.ActualValue, Is.EqualTo(11));
        }

        [Test]
        public void IfArgumentOutOfRangeWorksForFloat()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Throw.IfArgumentOutOfRange(1.5f, 0f, 1f)
            );
        }

        [Test]
        public void IfArgumentOutOfRangeEnumPassesForDefined()
        {
            Assert.DoesNotThrow(() => Throw.IfArgumentOutOfRange(SampleEnum.One));
        }

        [Test]
        public void IfArgumentOutOfRangeEnumThrowsForUndefined()
        {
            SampleEnum invalid = (SampleEnum)99;

            ArgumentOutOfRangeException? ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
                Throw.IfArgumentOutOfRange(invalid)
            );

            Assert.That(ex!.ParamName, Is.EqualTo("invalid"));
        }
    }
}
