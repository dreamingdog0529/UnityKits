using System;
using System.Reflection;
using NUnit.Framework;

namespace UnityKits.Foundation.Tests
{
    [TestFixture]
    public class PolyfillTests
    {
        // netstandard2.0 には無い型が、UnityKits.Foundation.Base アセンブリに補完として入っていることの確認。
        // テスト側（net9.0）では BCL の同名型が優先されるため、リフレクションで引く。
        [TestCase("System.Runtime.CompilerServices.IsExternalInit")]
        [TestCase("System.Runtime.CompilerServices.CallerArgumentExpressionAttribute")]
        [TestCase("System.Runtime.CompilerServices.RequiredMemberAttribute")]
        [TestCase("System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute")]
        [TestCase("System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute")]
        public void PolyfillTypeExistsInTheBaseAssembly(string fullName)
        {
            Type? type = Assembly.Load("UnityKits.Foundation.Base").GetType(fullName);

            Assert.That(type, Is.Not.Null, fullName);
        }
    }
}
