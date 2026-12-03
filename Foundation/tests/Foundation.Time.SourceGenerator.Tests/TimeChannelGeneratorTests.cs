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
        public partial class TimeChannels
        {
            public partial class GameplayChannel
            {
                public partial class HudChannel
                {
                }

                public partial class WorldChannel
                {
                }
            }

            public partial class CutsceneChannel
            {
            }
        }
        """;

    [Test]
    public void NestedSkeleton_GeneratesNestedNodeTypes()
    {
        var (diagnostics, generatedTrees, _) = RunGenerator(ValidSource);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t => t.FilePath.EndsWith("Sample.TimeChannels.TimeChannels.g.cs", StringComparison.Ordinal));
        Assert.That(generated, Is.Not.Null);
        var text = generated!.GetText().ToString();
        Assert.That(text, Does.Contain("public partial class TimeChannels"));
        Assert.That(text, Does.Contain("public GameplayChannel Gameplay { get; } = new GameplayChannel();"));
        Assert.That(text, Does.Contain("public partial class GameplayChannel : global::UnityKits.Foundation.Time.TimeChannelNode"));
        Assert.That(text, Does.Contain("public HudChannel Hud { get; } = new HudChannel();"));
        Assert.That(text, Does.Contain("public WorldChannel World { get; } = new WorldChannel();"));
        Assert.That(text, Does.Contain("public partial class HudChannel : global::UnityKits.Foundation.Time.TimeChannelNode"));
        Assert.That(text, Does.Contain("public partial class CutsceneChannel : global::UnityKits.Foundation.Time.TimeChannelNode"));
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

        var rootType = assembly.GetType("Sample.TimeChannels")!;
        var timeType = typeof(Time<>).MakeGenericType(rootType);
        var time = Activator.CreateInstance(timeType)!;
        using var disposable = (IDisposable)time;

        var channels = timeType.GetProperty("Channels")!.GetValue(time)!;
        var gameplay = channels.GetType().GetProperty("Gameplay")!.GetValue(channels)!;
        var hud = gameplay.GetType().GetProperty("Hud")!.GetValue(gameplay)!;
        var hudNode = (TimeChannelNode)hud;
        Assert.That(hudNode.Name, Is.EqualTo("Hud"));
        Assert.That(hudNode.Path, Is.EqualTo("Gameplay.Hud"));
        Assert.That(hudNode.Parent, Is.SameAs(gameplay));

        gameplay.GetType().GetMethod("SetScale")!.Invoke(gameplay, new object[] { 0.5f });
        hud.GetType().GetMethod("SetScale")!.Invoke(hud, new object[] { 0.5f });
        timeType.GetMethod("Tick")!.Invoke(time, new object[] { 1f });

        Assert.That(hudNode.DeltaTime, Is.EqualTo(0.25f).Within(0.0001f));

        gameplay.GetType().GetMethod("Pause")!.Invoke(gameplay, null);
        timeType.GetMethod("Tick")!.Invoke(time, new object[] { 1f });

        Assert.That(hudNode.DeltaTime, Is.EqualTo(0f).Within(0.0001f));
        Assert.That(hudNode.IsPaused.CurrentValue, Is.False);
        Assert.That(hudNode.IsEffectivelyPaused.CurrentValue, Is.True);
    }

    [Test]
    public void RootNotPartial_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            [TimeChannels]
            public class TimeChannels
            {
                public partial class GameplayChannel
                {
                }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0001"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedNotPartial_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            [TimeChannels]
            public partial class TimeChannels
            {
                public class GameplayChannel
                {
                }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0002"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedStatic_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            [TimeChannels]
            public partial class TimeChannels
            {
                public static partial class GameplayChannel
                {
                }
            }
            """;

        var (diagnostics, _, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0003"));
    }

    [Test]
    public void NestedOtherBase_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            public class OtherBase
            {
            }

            [TimeChannels]
            public partial class TimeChannels
            {
                public partial class GameplayChannel : OtherBase
                {
                }
            }
            """;

        var (diagnostics, _, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0003"));
    }

    [Test]
    public void NestedNameWithoutChannelSuffix_ReportsError()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            [TimeChannels]
            public partial class TimeChannels
            {
                public partial class Gameplay
                {
                }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0004"));
        Assert.That(generatedTrees, Is.Empty);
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
