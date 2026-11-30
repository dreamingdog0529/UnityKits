using System;
using System.Linq;
using System.Runtime.Versioning;
using NUnit.Framework;

namespace SignalRouter.Contracts.Tests;

public sealed class AssemblyContractTests
{
    private static readonly string[] _expected = new[] { "netstandard" };
    private static readonly System.Reflection.Assembly _contractsAssembly =
        typeof(EvidenceCut).Assembly;

    [Test]
    public void AssemblyTargetsNetStandard21()
    {
        var framework = _contractsAssembly
            .GetCustomAttributes(typeof(TargetFrameworkAttribute), inherit: false)
            .Cast<TargetFrameworkAttribute>()
            .Single();
        Assert.That(framework.FrameworkName, Is.EqualTo(".NETStandard,Version=v2.1"));
    }

    [Test]
    public void AssemblyHasExpectedIdentity()
    {
        Assert.That(_contractsAssembly.GetName().Name, Is.EqualTo("SignalRouter.Contracts"));
    }

    [Test]
    public void AssemblyReferencesOnlyTheStandardLibrary()
    {
        var references = _contractsAssembly
            .GetReferencedAssemblies()
            .Select(name => name.Name)
            .ToArray();
        Assert.That(references, Is.EqualTo(_expected));
    }

    [Test]
    public void PublicSurfaceHasNoSetters()
    {
        var setters = _contractsAssembly
            .GetExportedTypes()
            .SelectMany(type => type.GetProperties())
            .Where(property => property.SetMethod != null && property.SetMethod.IsPublic)
            .Select(property => $"{property.DeclaringType!.Name}.{property.Name}")
            .ToArray();
        Assert.That(setters, Is.Empty);
    }

    [Test]
    public void PublicSurfaceContainsNoSerializerTypes()
    {
        var suspicious = _contractsAssembly
            .GetExportedTypes()
            .Where(type =>
                type.FullName!.Contains("Json", StringComparison.OrdinalIgnoreCase)
                || type.FullName.Contains("Serializ", StringComparison.OrdinalIgnoreCase)
            )
            .ToArray();
        Assert.That(suspicious, Is.Empty);
    }
}
