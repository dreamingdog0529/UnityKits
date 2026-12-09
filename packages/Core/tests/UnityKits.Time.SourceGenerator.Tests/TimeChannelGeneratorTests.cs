using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace UnityKits.Time.SourceGenerator.Tests;

[TestFixture]
public sealed class TimeChannelGeneratorTests
{
    private const string ValidSource = """
        using UnityKits.Time;

        namespace Sample;

        [TimeChannels]
        public sealed partial class GameTimeChannels
        {
            public sealed partial class GameplayChannel
            {
                public sealed partial class HudChannel
                {
                }

                public sealed partial class WorldChannel
                {
                }
            }

            public sealed partial class CutsceneChannel
            {
            }
        }
        """;

    [Test]
    public void NestedSkeleton_GeneratesCompleteTreeWiringAndCompileTimePaths()
    {
        var (diagnostics, generatedTrees, _) = RunGenerator(ValidSource);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t =>
            t.FilePath.EndsWith("Sample.GameTimeChannels.TimeChannels.g.cs", StringComparison.Ordinal)
        );
        Assert.That(generated, Is.Not.Null);

        var text = generated!.GetText().ToString();
        Assert.That(
            text,
            Does.Contain("public partial class GameTimeChannels : global::UnityKits.Time.ITimeChannelSet")
        );
        Assert.That(text, Does.Contain("public GameplayChannel Gameplay { get; }"));
        Assert.That(text, Does.Contain("public CutsceneChannel Cutscene { get; }"));
        Assert.That(
            text,
            Does.Contain(
                "global::UnityKits.Time.TimeChannel[] global::UnityKits.Time.ITimeChannelSet.GetRootChannels()"
            )
        );
        Assert.That(text, Does.Contain("public partial class GameplayChannel : global::UnityKits.Time.TimeChannel"));
        Assert.That(text, Does.Contain("internal GameplayChannel()"));
        Assert.That(text, Does.Contain(": base(\"Gameplay\", \"Gameplay\", null)"));
        Assert.That(text, Does.Contain("InitializeChildren(new global::UnityKits.Time.TimeChannel[] { Hud, World });"));
        Assert.That(text, Does.Contain("internal HudChannel(global::UnityKits.Time.TimeChannel parent)"));
        Assert.That(text, Does.Contain(": base(\"Hud\", \"Gameplay.Hud\", parent)"));
    }

    [Test]
    public void GeneratedCode_CompilesAndPropagatesThroughTimeFacade()
    {
        var (_, _, compilation) = RunGenerator(ValidSource);

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(
            emit.Success,
            Is.True,
            string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
        );
        stream.Position = 0;
        var assembly = Assembly.Load(stream.ToArray());

        var channelsType = assembly.GetType("Sample.GameTimeChannels")!;
        var gameplayType = channelsType.GetNestedType("GameplayChannel")!;
        var hudType = gameplayType.GetNestedType("HudChannel")!;

        Assert.That(gameplayType.GetConstructors(BindingFlags.Public | BindingFlags.Instance), Is.Empty);
        Assert.That(hudType.GetConstructors(BindingFlags.Public | BindingFlags.Instance), Is.Empty);

        var timeType = typeof(Time<>).MakeGenericType(channelsType);
        var time = Activator.CreateInstance(timeType)!;
        var channels = timeType.GetProperty("Channels")!.GetValue(time)!;
        var gameplay = (TimeChannel)channelsType.GetProperty("Gameplay")!.GetValue(channels)!;
        var hud = (TimeChannel)gameplay.GetType().GetProperty("Hud")!.GetValue(gameplay)!;

        Assert.That(hud.Name, Is.EqualTo("Hud"));
        Assert.That(hud.Path, Is.EqualTo("Gameplay.Hud"));
        Assert.That(hud.Parent, Is.SameAs(gameplay));
        Assert.That(gameplay.Children.Count, Is.EqualTo(2));
        Assert.That(hud.Children, Is.Empty);

        gameplay.Scale = 0.5f;
        hud.Scale = 0.5f;
        timeType.GetMethod("Tick")!.Invoke(time, [1f]);

        Assert.That(hud.DeltaTime, Is.EqualTo(0.25f).Within(0.0001f));

        gameplay.Pause();
        timeType.GetMethod("Tick")!.Invoke(time, [1f]);

        Assert.That(hud.DeltaTime, Is.EqualTo(0f).Within(0.0001f));
        Assert.That(hud.IsPaused, Is.False);
        Assert.That(hud.IsEffectivelyPaused, Is.True);
    }

    [Test]
    public void NonTimeChannelsClass_FailsGenericConstraintAtCompileTime()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            public sealed class PlainChannels { }

            public static class Usage
            {
                public static object Create() => new Time<PlainChannels>();
            }
            """;

        var (_, _, compilation) = RunGenerator(source);
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id)
            .ToArray();

        Assert.That(errors, Does.Contain("CS0311"));
    }

    [Test]
    public void NestedInsidePartialContainingType_GeneratesCompilableCode()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            public partial class OuterContainer
            {
                [TimeChannels]
                public sealed partial class InnerChannels
                {
                    public sealed partial class GameplayChannel { }
                }
            }
            """;

        var (diagnostics, _, compilation) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(
            emit.Success,
            Is.True,
            string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
        );
    }

    [Test]
    public void RootNotPartial_ReportsTC0001()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public class GameTimeChannels
            {
                public partial class GameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0001"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void ContainingTypeNotPartial_ReportsTC0001()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            public class OuterContainer
            {
                [TimeChannels]
                public partial class InnerChannels
                {
                    public partial class GameplayChannel { }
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
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public class GameplayChannel { }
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
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public static partial class GameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0003"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedAbstract_ReportsTC0003()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public abstract partial class GameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0003"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedGeneric_ReportsTC0003()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public partial class GameplayChannel<T> { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0003"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedNonClassTypes_ReportTC0003()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public partial struct StructChannel { }
                public partial interface IInterfaceChannel { }
                public enum EnumChannel { A }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "TC0003"), Is.EqualTo(3));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedOtherBase_ReportsTC0003()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            public class OtherBase { }

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public partial class GameplayChannel : OtherBase { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0003"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedNameWithoutChannelSuffix_ReportsTC0004()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public partial class Gameplay { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0004"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedNameOnlyChannel_ReportsTC0004()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public partial class Channel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0004"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void RootStatic_ReportsTC0005()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public static partial class GameTimeChannels
            {
                public partial class GameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0005"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void RootAbstract_ReportsTC0005()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public abstract partial class GameTimeChannels
            {
                public partial class GameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0005"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void RootGeneric_ReportsTC0005()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels<T>
            {
                public partial class GameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0005"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void RootWithExplicitParameterlessConstructor_ReportsTC0005()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public GameTimeChannels() { }

                public partial class GameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0005"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [TestCase("ScaleChannel")]
    [TestCase("NameChannel")]
    [TestCase("PauseChannel")]
    [TestCase("ScaleChangedChannel")]
    [TestCase("ChildrenChannel")]
    public void NestedPropertyCollidesWithTimeChannelReservedMember_ReportsTC0006(string collidingTypeName)
    {
        var source = $$"""
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public partial class GameplayChannel
                {
                    public partial class {{collidingTypeName}} { }
                }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0006"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void PropertyCollidesWithExistingMemberOnRoot_ReportsTC0006()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public int Gameplay { get; }

                public partial class GameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0006"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void SiblingPropertyCaseInsensitiveCollision_ReportsTC0006()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public partial class GameTimeChannels
            {
                public partial class GameplayChannel { }
                public partial class gameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0006"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void EmptyChannelRoot_ReportsTC0007WarningAndEmitsValidEmptySet()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public sealed partial class EmptyTimeChannels
            {
            }
            """;

        var (diagnostics, generatedTrees, compilation) = RunGenerator(source);

        var warning = diagnostics.SingleOrDefault(d => d.Id == "TC0007");
        Assert.That(warning, Is.Not.Null);
        Assert.That(warning!.Severity, Is.EqualTo(DiagnosticSeverity.Warning));
        Assert.That(generatedTrees, Has.Length.EqualTo(1));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(
            emit.Success,
            Is.True,
            string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
        );
    }

    [Test]
    public void IncrementalPipeline_UnrelatedSourceEditHitsCache()
    {
        var tree1 = CSharpSyntaxTree.ParseText(ValidSource);
        var extraTree1 = CSharpSyntaxTree.ParseText(
            "namespace Other; public sealed class Unrelated { public int A => 1; }"
        );

        var references = CreateReferences();
        var compilation1 = CSharpCompilation.Create(
            assemblyName: "IncrementalCacheTest",
            syntaxTrees: [tree1, extraTree1],
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        var generator = new TimeChannelGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true
            )
        );

        driver = driver.RunGenerators(compilation1);

        var extraTree2 = CSharpSyntaxTree.ParseText(
            "namespace Other; public sealed class Unrelated { public int A => 2; }"
        );
        var compilation2 = compilation1.ReplaceSyntaxTree(extraTree1, extraTree2);

        driver = driver.RunGenerators(compilation2);
        var result = driver.GetRunResult().Results.Single();

        var outputReasons = result
            .TrackedOutputSteps.SelectMany(kv => kv.Value)
            .SelectMany(step => step.Outputs)
            .Select(o => o.Reason)
            .ToArray();
        Assert.That(outputReasons, Is.Not.Empty);
        Assert.That(outputReasons, Has.All.EqualTo(IncrementalStepRunReason.Cached));

        // チャネル定義を変更した場合は Modified / New として再生成されること。
        var modifiedTree = CSharpSyntaxTree.ParseText(
            ValidSource.Replace("CutsceneChannel", "CutsceneChannel { }\n    public sealed partial class AudioChannel")
        );
        var compilation3 = compilation2.ReplaceSyntaxTree(tree1, modifiedTree);
        driver = driver.RunGenerators(compilation3);
        var result3 = driver.GetRunResult().Results.Single();
        var reasons3 = result3
            .TrackedOutputSteps.SelectMany(kv => kv.Value)
            .SelectMany(step => step.Outputs)
            .Select(o => o.Reason)
            .ToArray();
        Assert.That(reasons3, Is.Not.Empty);
        Assert.That(
            reasons3.Any(r => r == IncrementalStepRunReason.Modified || r == IncrementalStepRunReason.New),
            Is.True
        );
    }

    [Test]
    public void GenericAndReadOnlyStructContainingTypes_EmitValidCodeWithoutHintNameCrash()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            public readonly partial struct Outer<T>
            {
                [TimeChannels]
                public sealed partial class InnerChannels
                {
                    public sealed partial class GameplayChannel { }
                }
            }
            """;

        var (diagnostics, generatedTrees, compilation) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(generatedTrees, Has.Length.EqualTo(1));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(
            emit.Success,
            Is.True,
            string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
        );
    }

    [Test]
    public void KeywordChannelNames_AreEscapedInGeneratedCodeAndCompileCleanly()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public sealed partial class KeywordChannels
            {
                public sealed partial class eventChannel
                {
                    public sealed partial class defaultChannel { }
                }
            }
            """;

        var (diagnostics, generatedTrees, compilation) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(generatedTrees, Has.Length.EqualTo(1));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(
            emit.Success,
            Is.True,
            string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
        );
    }

    [Test]
    public void ExternalAssembly_InternalTimeChannelMemberNames_AreNotReserved()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public sealed partial class ExternalChannels
            {
                public sealed partial class GameplayChannel
                {
                    public sealed partial class StepChannel { }
                    public sealed partial class AdvanceChannel { }
                }
            }
            """;

        var (diagnostics, generatedTrees, compilation) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(generatedTrees, Has.Length.EqualTo(1));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(
            emit.Success,
            Is.True,
            string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
        );
    }

    [Test]
    public void FileLocalRootType_ReportsTC0005()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            file sealed partial class FileLocalChannels
            {
                public sealed partial class GameplayChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0005"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedChannel_UserDefinedConflictingConstructor_ReportsTC0003()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public sealed partial class ConflictingCtorChannels
            {
                public sealed partial class GameplayChannel
                {
                    public GameplayChannel() : base("Gameplay", "Gameplay", null) { }
                }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("TC0003"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void DuplicateAttributeOnMultiplePartialDeclarations_EmitsSingleSource()
    {
        const string source = """
            using UnityKits.Time;

            namespace Sample;

            [TimeChannels]
            public sealed partial class SplitChannels
            {
                public sealed partial class GameplayChannel { }
            }

            [TimeChannels]
            public sealed partial class SplitChannels
            {
                public sealed partial class CutsceneChannel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        // ジェネレータ側で重複 AddSource (AD0001) が発生せず、1 ファイルだけ生成されること。
        Assert.That(diagnostics, Is.Empty);
        Assert.That(generatedTrees, Has.Length.EqualTo(1));
    }

    [Test]
    public void GlobalNamespaceAndExplicitTimeChannelBase_EmitValidCode()
    {
        const string source = """
            using UnityKits.Time;

            [TimeChannels]
            public sealed partial class GlobalChannels
            {
                public sealed partial class GameplayChannel : TimeChannel { }
            }
            """;

        var (diagnostics, generatedTrees, compilation) = RunGenerator(source);

        Assert.That(diagnostics, Is.Empty);
        Assert.That(generatedTrees, Has.Length.EqualTo(1));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(
            emit.Success,
            Is.True,
            string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
        );
    }

    private static (
        ImmutableArray<Diagnostic> Diagnostics,
        ImmutableArray<SyntaxTree> GeneratedTrees,
        Compilation UpdatedCompilation
    ) RunGenerator(string source)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName: "UnityKits.Time.SourceGenerator.Tests.Compilation",
            syntaxTrees: [CSharpSyntaxTree.ParseText(source)],
            references: CreateReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new TimeChannelGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updatedCompilation, out _);

        var runResult = driver.GetRunResult();
        return (runResult.Diagnostics, runResult.GeneratedTrees, updatedCompilation);
    }

    private static MetadataReference[] CreateReferences() =>
        Basic
            .Reference.Assemblies.Net90.References.All.Append(
                MetadataReference.CreateFromFile(typeof(TimeChannel).Assembly.Location)
            )
            .ToArray();
}
