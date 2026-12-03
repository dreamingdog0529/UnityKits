using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using UnityKits.Audio.SourceGenerator;
using UnityKits.Foundation.Channels;

namespace UnityKits.Audio.SourceGenerator.Tests;

public sealed class AudioChannelGeneratorTests
{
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
    public void NestedSkeleton_GeneratesNestedNodeTypes()
    {
        var (diagnostics, generatedTrees, _) = RunGenerator(ValidSource);

        Assert.That(diagnostics, Is.Empty);
        var generated = generatedTrees.SingleOrDefault(t => t.FilePath.EndsWith("Sample.AudioChannels.AudioChannels.g.cs", StringComparison.Ordinal));
        Assert.That(generated, Is.Not.Null);
        var text = generated!.GetText().ToString();
        Assert.That(text, Does.Contain("public partial class AudioChannels"));
        Assert.That(text, Does.Contain("public GeneralChannel General { get; } = new GeneralChannel();"));
        Assert.That(text, Does.Contain("public partial class GeneralChannel : global::UnityKits.Audio.AudioChannelNode"));
        Assert.That(text, Does.Contain("public BgmChannel Bgm { get; } = new BgmChannel();"));
        Assert.That(text, Does.Contain("public LobbyChannel Lobby { get; } = new LobbyChannel();"));
        Assert.That(text, Does.Contain("public SeChannel Se { get; } = new SeChannel();"));
    }

    [Test]
    public void GeneratedCode_CompilesAndPropagatesAtRuntime()
    {
        var (_, _, compilation) = RunGenerator(ValidSource);

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.That(emit.Success, Is.True, string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        var assembly = Assembly.Load(stream.ToArray());

        var rootType = assembly.GetType("Sample.AudioChannels")!;
        var root = Activator.CreateInstance(rootType)!;

        var states = new Dictionary<IAudioChannel, AudioChannelState>();
        AudioChannelState GetOrCreate(IAudioChannel channel)
        {
            if (states.TryGetValue(channel, out var state))
            {
                return state;
            }

            var parentState = channel.Parent != null ? GetOrCreate(channel.Parent) : null;
            state = new AudioChannelState(channel, parentState);
            states.Add(channel, state);
            return state;
        }

        var all = ChannelTree.Bind<AudioChannelNode>(root, node => node.BindState(GetOrCreate(node)));
        var general = (AudioChannelNode)rootType.GetProperty("General")!.GetValue(root)!;
        var bgm = (AudioChannelNode)general.GetType().GetProperty("Bgm")!.GetValue(general)!;
        var lobby = (AudioChannelNode)bgm.GetType().GetProperty("Lobby")!.GetValue(bgm)!;

        Assert.That(lobby.Name, Is.EqualTo("Lobby"));
        Assert.That(lobby.Path, Is.EqualTo("General.Bgm.Lobby"));
        Assert.That(lobby.Parent, Is.SameAs(bgm));
        Assert.That(all.Count, Is.EqualTo(4));

        general.SetVolume(0.5f);
        bgm.SetVolume(0.5f);
        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0.25f).Within(0.0001f));

        general.Mute();
        Assert.That(lobby.IsEffectivelyMuted.CurrentValue, Is.True);
        Assert.That(lobby.EffectiveVolume.CurrentValue, Is.EqualTo(0f));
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

    private static (ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<SyntaxTree> GeneratedTrees, Compilation UpdatedCompilation) RunGenerator(string source)
    {
        var references = Basic.Reference.Assemblies.Net90.References.All.Append(MetadataReference.CreateFromFile(typeof(IAudioChannel).Assembly.Location)).Append(MetadataReference.CreateFromFile(typeof(R3.ReactiveProperty<>).Assembly.Location));

        var compilation = CSharpCompilation.Create(assemblyName: "UnityKits.Audio.SourceGenerator.Tests.Compilation", syntaxTrees: [CSharpSyntaxTree.ParseText(source)], references: references, options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new AudioChannelGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updatedCompilation, out _);

        var runResult = driver.GetRunResult();
        return (runResult.Diagnostics, runResult.GeneratedTrees, updatedCompilation);
    }
}
