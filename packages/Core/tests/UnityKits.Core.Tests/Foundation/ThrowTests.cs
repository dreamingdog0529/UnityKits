using System;
using System.Linq;
using NUnit.Framework;
using UnityKits.Foundation.Disposables;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;

namespace UnityKits.Foundation.Tests
{
    [TestFixture]
    public sealed class ThrowTests
    {
        [Test]
        public void IfArgumentNullPassesForNonNull()
        {
            var value = "text";

            Assert.DoesNotThrow(() => Throw.IfArgumentNull(value));
        }

        [Test]
        public void IfArgumentNullThrowsWithCallerExpressionAsParamName()
        {
            string? myValue = null;

            var ex = Assert.Throws<ArgumentNullException>(() => Throw.IfArgumentNull(myValue));

            Assert.That(ex!.ParamName, Is.EqualTo("myValue"));
        }

        [Test]
        public void IfArgumentNaNValidatesInput()
        {
            Assert.DoesNotThrow(() => Throw.IfArgumentNaN(0f));
            Assert.DoesNotThrow(() => Throw.IfArgumentNaN(-1f));
            Assert.DoesNotThrow(() => Throw.IfArgumentNaN(1f));
            Assert.DoesNotThrow(() => Throw.IfArgumentNaN(float.PositiveInfinity));
            Assert.DoesNotThrow(() => Throw.IfArgumentNaN(float.NegativeInfinity));

            var nanValue = float.NaN;
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => Throw.IfArgumentNaN(nanValue));
            Assert.That(ex!.ParamName, Is.EqualTo("nanValue"));
        }

        [Test]
        public void IfArgumentNotPositiveFiniteValidatesInput()
        {
            Assert.DoesNotThrow(() => Throw.IfArgumentNotPositiveFinite(1f));
            Assert.DoesNotThrow(() => Throw.IfArgumentNotPositiveFinite(float.Epsilon));
            Assert.Throws<ArgumentOutOfRangeException>(() => Throw.IfArgumentNotPositiveFinite(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => Throw.IfArgumentNotPositiveFinite(-0.0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => Throw.IfArgumentNotPositiveFinite(-1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => Throw.IfArgumentNotPositiveFinite(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => Throw.IfArgumentNotPositiveFinite(float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => Throw.IfArgumentNotPositiveFinite(float.NegativeInfinity));
        }

        [Test]
        public void IfObjectDisposedThrowsOnlyWhenConditionIsTrue()
        {
            Assert.DoesNotThrow(() => Throw.IfObjectDisposed(false, "TestObject"));
            var ex = Assert.Throws<ObjectDisposedException>(() => Throw.IfObjectDisposed(true, "TestObject"));
            Assert.That(ex!.ObjectName, Is.EqualTo("TestObject"));
        }

        [Test]
        public void FoundationAssemblyExposesOnlyDesignPublicTypes()
        {
            var exportedTypes = typeof(CompositeProgress)
                .Assembly.GetExportedTypes()
                .Where(t =>
                    t.Namespace is not null && t.Namespace.StartsWith("UnityKits.Foundation", StringComparison.Ordinal)
                )
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToArray();

            Assert.That(
                exportedTypes,
                Is.EqualTo(
                    new[]
                    {
                        typeof(DisposableScope),
                        typeof(DisposableScopeExtensions),
                        typeof(CompositeProgress),
                        typeof(ReusableCancellationTokenSource),
                    }
                )
            );
        }
    }
}
