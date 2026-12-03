using System;
using System.Linq;
using System.Runtime.Versioning;
using NUnit.Framework;

namespace UnityKits.SignalRouter.AdapterSdk.Tests;

public sealed class SdkAssemblyContractTests
{
    private static readonly string[] _expected2 = new[] { "INodeSource", "IExternalSideEffectExecutor", "IIngressSource", "IAdvanceHost", "IBootstrapRegistry", "INodeRegistry", "IIngressSink", "ISideEffectCompletionSink", "IAdvanceable", "IMonotonicClock" };
    private static readonly string[] _expected = new[] { "Microsoft.Extensions.Logging.Abstractions", "System.Collections.Immutable", "netstandard" };
    private static readonly System.Reflection.Assembly _sdkAssembly = typeof(IExternalSideEffectExecutor).Assembly;

    [Test]
    public void AssemblyTargetsNetStandard21()
    {
        var framework = _sdkAssembly.GetCustomAttributes(typeof(TargetFrameworkAttribute), inherit: false).Cast<TargetFrameworkAttribute>().Single();
        Assert.That(framework.FrameworkName, Is.EqualTo(".NETStandard,Version=v2.1"));
    }

    [Test]
    public void AssemblyReferencesOnlyTheStandardLibraryAndContracts()
    {
        var references = _sdkAssembly.GetReferencedAssemblies().Select(name => name.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Assert.That(references, Is.EqualTo(_expected));
    }

    [Test]
    public void PublicSurfaceHasNoSetters()
    {
        var setters = _sdkAssembly.GetExportedTypes().SelectMany(type => type.GetProperties()).Where(property => property.DeclaringType!.Assembly == _sdkAssembly && property.SetMethod != null && property.SetMethod.IsPublic).Select(property => $"{property.DeclaringType!.Name}.{property.Name}").ToArray();
        Assert.That(setters, Is.Empty);
    }

    [Test]
    public void TheSpeccedInterfacesExist()
    {
        var names = _sdkAssembly.GetExportedTypes().Select(type => type.Name).ToArray();
        Assert.That(names, Is.SupersetOf(_expected2));
        Assert.That(names, Does.Not.Contain("IReplayEnvironmentFactory"), "declared with the recording module, not in the initial SDK surface");
    }
}
