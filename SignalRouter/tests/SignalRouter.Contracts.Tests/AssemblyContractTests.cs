using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class AssemblyContractTests
{
    private static readonly string[] _expected = new[] { "Microsoft.Extensions.Logging.Abstractions", "System.Collections.Immutable", "netstandard" };
    private static readonly HashSet<string> _allowedMutableOptionTypes = new(StringComparer.Ordinal) { "SignalRouterOptions", "SecurityOptions", "RedactionOptions", "KernelLimits" };
    private static readonly System.Reflection.Assembly _contractsAssembly = typeof(SignalRouterKernel).Assembly;

    [Test]
    public void AssemblyTargetsNetStandard21()
    {
        var framework = _contractsAssembly.GetCustomAttributes(typeof(TargetFrameworkAttribute), inherit: false).Cast<TargetFrameworkAttribute>().Single();
        Assert.That(framework.FrameworkName, Is.EqualTo(".NETStandard,Version=v2.1"));
    }

    [Test]
    public void AssemblyHasExpectedIdentity()
    {
        Assert.That(_contractsAssembly.GetName().Name, Is.EqualTo("UnityKits.SignalRouter"));
    }

    [Test]
    public void AssemblyReferencesOnlyTheStandardLibrary()
    {
        var references = _contractsAssembly.GetReferencedAssemblies().Select(name => name.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Assert.That(references, Is.EqualTo(_expected));
    }

    [Test]
    public void PublicSurfaceHasNoSetters()
    {
        var setters = _contractsAssembly.GetExportedTypes().Where(type => !_allowedMutableOptionTypes.Contains(type.Name)).SelectMany(type => type.GetProperties()).Where(property => property.DeclaringType!.Assembly == _contractsAssembly && property.SetMethod != null && property.SetMethod.IsPublic).Select(property => $"{property.DeclaringType!.Name}.{property.Name}").ToArray();
        Assert.That(setters, Is.Empty);
    }

    [Test]
    public void PublicSurfaceContainsNoSerializerTypes()
    {
        var suspicious = _contractsAssembly.GetExportedTypes().Where(type => type.FullName!.Contains("Json", StringComparison.OrdinalIgnoreCase) || type.FullName.Contains("Serializ", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.That(suspicious, Is.Empty);
    }
}
