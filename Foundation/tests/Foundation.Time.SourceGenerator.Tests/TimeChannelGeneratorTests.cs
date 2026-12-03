using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using UnityKits.Foundation.Time;
using UnityKits.Foundation.Time.SourceGenerator;

namespace UnityKits.Foundation.Time.SourceGenerator.Tests;

public sealed class TimeChannelGeneratorTests
{
    private const string ValidSource = """
        using UnityKits.Foundation.Time;

        namespace Sample;

        [TimeChannels]
        public enum AppChannel
        {
            Gameplay,
            Ui,
            [TimeChannelParent(AppChannel.Gameplay)] Hud,
            Effects,
        }
        """;

    [Test]
    public void Enum_GeneratesDefinitionClass()
    {
        var (diagnostics, generatedTrees, _) = RunGenerator(ValidSource);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t => t.FilePath.EndsWith("Sample.AppChannel.TimeChannels.g.cs", StringComparison.Ordinal));
        Assert.That(generated, Is.Not.Null);
        var text = generated!.GetText().ToString();
        Assert.That(text, Does.Contain("public static class AppChannels"));
        Assert.That(text, Does.Contain("TimeChannel<global::Sample.AppChannel> Gameplay"));
        Assert.That(text, Does.Contain("TimeChannel<global::Sample.AppChannel> Hud"));
        Assert.That(text, Does.Contain(".Create(global::Sample.AppChannel.Hud, Gameplay)"));
        Assert.That(text, Does.Contain("IReadOnlyList<global::UnityKits.Foundation.Time.TimeChannel<global::Sample.AppChannel>> All"));
        Assert.That(text, Does.Contain("public static bool TryFind(string name, out"));
        Assert.That(text, Does.Contain("public static void RegisterAll(global::UnityKits.Foundation.Time.ITimeService time)"));
    }

    [Test]
    public void GeneratedCode_CompilesAndWorksAtRuntime()
    {
        var (_, _, compilation) = RunGenerator(ValidSource);

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(emit.Success, Is.True, string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        var assembly = Assembly.Load(stream.ToArray());

        var channelsType = assembly.GetType("Sample.AppChannels")!;
        var all = (System.Collections.IList)channelsType.GetProperty("All")!.GetValue(null)!;
        Assert.That(all.Count, Is.EqualTo(4));

        var hud = (ITimeChannel)channelsType.GetProperty("Hud")!.GetValue(null)!;
        Assert.That(hud.Name, Is.EqualTo("Hud"));
        Assert.That(hud.Parent!.Name, Is.EqualTo("Gameplay"));

        var tryFind = channelsType.GetMethod("TryFind")!;
        var args = new object[] { "hud", null };
        Assert.That((bool)tryFind.Invoke(null, args), Is.True);
        Assert.That(((ITimeChannel)args[1]).Name, Is.EqualTo("Hud"));

        var unknownArgs = new object[] { "Missing", null };
        Assert.That((bool)tryFind.Invoke(null, unknownArgs), Is.False);
    }

    [Test]
    public void Parent_FromOtherEnum_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            public enum OtherChannel
            {
                Gameplay,
            }

            [TimeChannels]
            public enum AppChannel
            {
                [TimeChannelParent(OtherChannel.Gameplay)] Hud,
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0001"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void Parent_UndeclaredValue_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            [TimeChannels]
            public enum AppChannel
            {
                [TimeChannelParent((AppChannel)42)] Hud,
            }
            """;

        var (diagnostics, _, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0001"));
    }

    [Test]
    public void Parent_Cycle_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            [TimeChannels]
            public enum AppChannel
            {
                [TimeChannelParent(AppChannel.Second)] First,
                [TimeChannelParent(AppChannel.First)] Second,
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0002"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void Parent_Self_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            [TimeChannels]
            public enum AppChannel
            {
                [TimeChannelParent(AppChannel.Only)] Only,
            }
            """;

        var (diagnostics, _, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0002"));
    }

    [Test]
    public void NestedEnum_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            public static class Holder
            {
                [TimeChannels]
                public enum AppChannel
                {
                    Gameplay,
                }
            }
            """;

        var (diagnostics, _, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0003"));
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<SyntaxTree> GeneratedTrees, Compilation UpdatedCompilation) RunGenerator(string source)
    {
        var references = Basic.Reference.Assemblies.Net90.References.All.Append(MetadataReference.CreateFromFile(typeof(ITimeChannel).Assembly.Location)).Append(MetadataReference.CreateFromFile(typeof(R3.ReactiveProperty<>).Assembly.Location));

        var compilation = CSharpCompilation.Create(assemblyName: "UnityKits.Foundation.Time.SourceGenerator.Tests.Compilation", syntaxTrees: [CSharpSyntaxTree.ParseText(source)], references: references, options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new TimeChannelGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updatedCompilation, out _);

        var runResult = driver.GetRunResult();
        return (runResult.Diagnostics, runResult.GeneratedTrees, updatedCompilation);
    }
}
