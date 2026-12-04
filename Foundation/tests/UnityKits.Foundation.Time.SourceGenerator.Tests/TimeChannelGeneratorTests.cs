using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using UnityKits.Foundation.Time.SourceGenerator;

namespace UnityKits.Foundation.Time.SourceGenerator.Tests;

[TestFixture]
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
    public void NestedSkeleton_GeneratesTimeChannelHierarchy()
    {
        var (diagnostics, generatedTrees, _) = RunGenerator(ValidSource);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t => t.FilePath.EndsWith("Sample.TimeChannels.TimeChannels.g.cs", StringComparison.Ordinal));
        Assert.That(generated, Is.Not.Null);
        var text = generated!.GetText().ToString();
        Assert.That(text, Does.Contain("public GameplayChannel Gameplay { get; } = new GameplayChannel();"));
        Assert.That(text, Does.Contain("public CutsceneChannel Cutscene { get; } = new CutsceneChannel();"));
        Assert.That(text, Does.Contain("public partial class GameplayChannel : global::UnityKits.Foundation.Time.TimeChannel"));
        Assert.That(text, Does.Contain("public HudChannel Hud { get; } = new HudChannel();"));
        Assert.That(text, Does.Contain("public WorldChannel World { get; } = new WorldChannel();"));
        Assert.That(text, Does.Contain("public partial class HudChannel : global::UnityKits.Foundation.Time.TimeChannel"));
    }

    [Test]
    public void GeneratedCode_CompilesAndPropagatesThroughTimeFacade()
    {
        var (_, _, compilation) = RunGenerator(ValidSource);

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(emit.Success, Is.True, string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        var assembly = Assembly.Load(stream.ToArray());

        var channelsType = assembly.GetType("Sample.TimeChannels")!;
        var timeType = typeof(Time<>).MakeGenericType(channelsType);
        using var time = (IDisposable)Activator.CreateInstance(timeType)!;
        var channels = timeType.GetProperty("Channels")!.GetValue(time)!;
        var gameplay = (TimeChannel)channelsType.GetProperty("Gameplay")!.GetValue(channels)!;
        var hud = (TimeChannel)gameplay.GetType().GetProperty("Hud")!.GetValue(gameplay)!;

        Assert.That(hud.Name, Is.EqualTo("Hud"));
        Assert.That(hud.Path, Is.EqualTo("Gameplay.Hud"));
        Assert.That(hud.Parent, Is.SameAs(gameplay));

        gameplay.SetScale(0.5f);
        hud.SetScale(0.5f);
        timeType.GetMethod("Tick")!.Invoke(time, [1f]);

        Assert.That(hud.DeltaTime, Is.EqualTo(0.25f).Within(0.0001f));

        gameplay.Pause();
        timeType.GetMethod("Tick")!.Invoke(time, [1f]);

        Assert.That(hud.DeltaTime, Is.EqualTo(0f).Within(0.0001f));
        Assert.That(hud.IsPaused.CurrentValue, Is.False);
        Assert.That(hud.IsEffectivelyPaused.CurrentValue, Is.True);
    }

    [Test]
    public void RootNotPartial_ReportsTC0001()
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
    public void NestedNotPartial_ReportsTC0002()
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
    public void NestedStatic_ReportsTC0003()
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
    public void NestedAbstract_ReportsTC0003()
    {
        const string source = """
            using UnityKits.Foundation.Time;

            namespace Sample;

            [TimeChannels]
            public partial class TimeChannels
            {
                public abstract partial class GameplayChannel
                {
                }
            }
            """;

        var (diagnostics, _, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0003"));
    }

    [Test]
    public void NestedOtherBase_ReportsTC0003()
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
    public void NestedNameWithoutChannelSuffix_ReportsTC0004()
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
        var references = Basic.Reference.Assemblies.Net90.References.All.Append(MetadataReference.CreateFromFile(typeof(TimeChannel).Assembly.Location)).Append(MetadataReference.CreateFromFile(typeof(R3.ReactiveProperty<>).Assembly.Location));

        var compilation = CSharpCompilation.Create(assemblyName: "UnityKits.Foundation.Time.SourceGenerator.Tests.Compilation", syntaxTrees: [CSharpSyntaxTree.ParseText(source)], references: references, options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new TimeChannelGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updatedCompilation, out _);

        var runResult = driver.GetRunResult();
        return (runResult.Diagnostics, runResult.GeneratedTrees, updatedCompilation);
    }
}
