using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace UnityKits.Audio.SourceGenerator.Tests;

public sealed class AudioChannelGeneratorTests
{
    private static readonly string[] _expectedPaths = ["General", "General.Bgm", "General.Bgm.Lobby", "General.Se"];

    private const string ValidSource = """
        using UnityKits.Audio;

        namespace Sample;

        [AudioChannels]
        public partial class AudioChannels
        {
            public partial class GeneralChannel
            {
                public partial class BgmChannel
                {
                    public partial class LobbyChannel
                    {
                    }
                }

                public partial class SeChannel
                {
                }
            }
        }
        """;

    [Test]
    public void NestedSkeleton_GeneratesAudioChannelHierarchyWithConstructorChainingAndChannelSet()
    {
        var (diagnostics, generatedTrees, _) = RunGenerator(ValidSource);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t =>
            t.FilePath.EndsWith("Sample.AudioChannels.AudioChannels.g.cs", StringComparison.Ordinal)
        );
        Assert.That(generated, Is.Not.Null);
        var text = generated!.GetText().ToString();
        Assert.That(
            text,
            Does.Contain(
                "public partial class AudioChannels : global::UnityKits.Audio.AudioChannel, global::UnityKits.Audio.IAudioChannelSet"
            )
        );
        Assert.That(text, Does.Contain("public AudioChannels() : base(string.Empty, null)"));
        Assert.That(text, Does.Contain("General = new GeneralChannel(\"General\", this);"));
        Assert.That(text, Does.Contain("public GeneralChannel General { get; }"));
        Assert.That(text, Does.Contain("public partial class GeneralChannel : global::UnityKits.Audio.AudioChannel"));
        Assert.That(
            text,
            Does.Contain(
                "internal GeneralChannel(string name, global::UnityKits.Audio.AudioChannel parent) : base(name, parent)"
            )
        );
        Assert.That(text, Does.Contain("Bgm = new BgmChannel(\"Bgm\", this);"));
        Assert.That(text, Does.Contain("Se = new SeChannel(\"Se\", this);"));
        Assert.That(text, Does.Contain("Lobby = new LobbyChannel(\"Lobby\", this);"));
    }

    [Test]
    public void GeneratedCode_CompilesAndPropagatesAtRuntime()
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

        var rootType = assembly.GetType("Sample.AudioChannels")!;
        var root = (AudioChannel)Activator.CreateInstance(rootType)!;
        Assert.That(root, Is.InstanceOf<IAudioChannelSet>());

        var general = (AudioChannel)rootType.GetProperty("General")!.GetValue(root)!;
        var bgm = (AudioChannel)general.GetType().GetProperty("Bgm")!.GetValue(general)!;
        var lobby = (AudioChannel)bgm.GetType().GetProperty("Lobby")!.GetValue(bgm)!;
        var se = (AudioChannel)general.GetType().GetProperty("Se")!.GetValue(general)!;

        Assert.That(root.Name, Is.EqualTo(string.Empty));
        Assert.That(root.Path, Is.EqualTo(string.Empty));
        Assert.That(root.Parent, Is.Null);
        Assert.That(general.Parent, Is.SameAs(root));
        Assert.That(general.Path, Is.EqualTo("General"));
        Assert.That(lobby.Name, Is.EqualTo("Lobby"));
        Assert.That(lobby.Path, Is.EqualTo("General.Bgm.Lobby"));
        Assert.That(lobby.Parent, Is.SameAs(bgm));

        var all = new List<AudioChannel>();
        CollectDescendants(root, all);
        Assert.That(all.Select(c => c.Path).ToArray(), Is.EqualTo(_expectedPaths));

        general.SetVolume(0.5f);
        bgm.SetVolume(0.5f);
        Assert.That(lobby.EffectiveVolume, Is.EqualTo(0.25f).Within(0.0001f));
        Assert.That(se.EffectiveVolume, Is.EqualTo(0.5f).Within(0.0001f));

        root.SetMuted(true);
        Assert.That(lobby.IsEffectivelyMuted, Is.True);
        Assert.That(lobby.EffectiveVolume, Is.EqualTo(0f));

        root.SetMuted(false);
        Assert.That(lobby.IsEffectivelyMuted, Is.False);
        Assert.That(lobby.EffectiveVolume, Is.EqualTo(0.25f).Within(0.0001f));
    }

    [Test]
    public void SealedPartialSkeleton_CompilesAndConstructs()
    {
        const string source = """
            using UnityKits.Audio;

            namespace Sample;

            [AudioChannels]
            public sealed partial class SealedAudioChannels
            {
                public sealed partial class GeneralChannel
                {
                    public sealed partial class BgmChannel { }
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
    public void RootNotPartial_ReportsError()
    {
        const string source = """
            using UnityKits.Audio;

            namespace Sample;

            [AudioChannels]
            public class AudioChannels
            {
                public partial class GeneralChannel
                {
                }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("AC0001"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedNotPartial_ReportsError()
    {
        const string source = """
            using UnityKits.Audio;

            namespace Sample;

            [AudioChannels]
            public partial class AudioChannels
            {
                public class GeneralChannel
                {
                }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("AC0002"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedStatic_ReportsError()
    {
        const string source = """
            using UnityKits.Audio;

            namespace Sample;

            [AudioChannels]
            public partial class AudioChannels
            {
                public static partial class GeneralChannel
                {
                }
            }
            """;

        var (diagnostics, _, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("AC0003"));
    }

    [Test]
    public void NestedNameWithoutChannelSuffix_ReportsError()
    {
        const string source = """
            using UnityKits.Audio;

            namespace Sample;

            [AudioChannels]
            public partial class AudioChannels
            {
                public partial class General
                {
                }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("AC0004"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedAbstractAndInvalidBase_ReportsAC0003()
    {
        const string source = """
            using UnityKits.Audio;

            namespace Sample;

            public class OtherBase { }

            [AudioChannels]
            public partial class AudioChannels
            {
                public abstract partial class BgmChannel { }
                public partial class SeChannel : OtherBase { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "AC0003"), Is.EqualTo(2));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedNonClassAndGeneric_ReportsAC0003()
    {
        const string source = """
            using UnityKits.Audio;

            namespace Sample;

            [AudioChannels]
            public partial class AudioChannels
            {
                public enum KindChannel { A }
                public partial struct StructChannel { }
                public partial class GenericChannel<T> { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Count(d => d.Id == "AC0003"), Is.EqualTo(3));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedExactChannelName_ReportsAC0004()
    {
        const string source = """
            using UnityKits.Audio;

            namespace Sample;

            [AudioChannels]
            public partial class AudioChannels
            {
                public partial class Channel { }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("AC0004"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void RootInvalidShapeAndNonPartialContainer_ReportsErrors()
    {
        const string source = """
            using UnityKits.Audio;

            namespace Sample;

            public class OuterNotPartial
            {
                [AudioChannels]
                public abstract partial class BadRoot
                {
                    public partial class BgmChannel { }
                }
            }
            """;

        var (diagnostics, generatedTrees, _) = RunGenerator(source);

        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("AC0001"));
        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("AC0003"));
        Assert.That(generatedTrees, Is.Empty);
    }

    [Test]
    public void NestedInPartialContainerAndGlobalNamespace_CompilesAndRuns()
    {
        const string source = """
            using UnityKits.Audio;

            public partial struct ContainerStruct
            {
                [AudioChannels]
                public sealed partial class GlobalChannels
                {
                    public sealed partial class BgmChannel { }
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

    private static void CollectDescendants(AudioChannel parent, List<AudioChannel> result)
    {
        foreach (var child in parent.Children)
        {
            result.Add(child);
            CollectDescendants(child, result);
        }
    }

    private static (
        ImmutableArray<Diagnostic> Diagnostics,
        ImmutableArray<SyntaxTree> GeneratedTrees,
        Compilation UpdatedCompilation
    ) RunGenerator(string source)
    {
        var references = Basic.Reference.Assemblies.Net90.References.All.Append(
            MetadataReference.CreateFromFile(typeof(AudioChannel).Assembly.Location)
        );

        var compilation = CSharpCompilation.Create(
            assemblyName: "UnityKits.Audio.SourceGenerator.Tests.Compilation",
            syntaxTrees: [CSharpSyntaxTree.ParseText(source)],
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new AudioChannelGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updatedCompilation, out _);

        var runResult = driver.GetRunResult();
        return (runResult.Diagnostics, runResult.GeneratedTrees, updatedCompilation);
    }
}
