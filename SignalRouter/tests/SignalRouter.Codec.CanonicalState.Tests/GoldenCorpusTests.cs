using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class GoldenCorpusTests
{
    private static readonly string[] _source = new[] { "z" };
    private static readonly DeterministicStateCodec _codec = new();

    private const string Vector3Hex = "535243530101760100016404726f6f7402016101720000000001620172010161010178000301" + "0103436170010000010202733102733101000001016d0500027332027332010001055374616c" + "650001017a0002076e6f6465732f620b5669727475616c697a65640a736f75726365732f7332" + "055374616c65";

    private const string Vector3Sha256 = "bd94de8cc15c9e8b777463776b67ece1348425366caf5e25b5aafb9aa5a2ea83";

    private static ObservationSnapshot Vector3World()
    {
        var nodeB = new ObservedNode("b", new NodeRole("r"), "a", ImmutableArray.CreateRange(new[] { new ObservedAttribute("x", FieldValue.Of(true), redacted: false) }), ImmutableArray.CreateRange(new[] { new ObservedCapability(new CapabilityId("Cap"), available: false) }), visibleChildCount: 1);
        var nodeA = new ObservedNode("a", new NodeRole("r"), null, ImmutableArray<ObservedAttribute>.Empty, ImmutableArray<ObservedCapability>.Empty, visibleChildCount: 0);
        var sourceS2 = new ObservedSource("s2", "s2", ImmutableArray<NamedField>.Empty, ImmutableArray.CreateRange(_source), omission: CoverageReason.Stale);
        var sourceS1 = new ObservedSource("s1", "s1", ImmutableArray.CreateRange(new[] { new NamedField("m", FieldValue.Null) }), ImmutableArray<string>.Empty, omission: null);
        return new ObservationSnapshot(CodecFixtures.Basis(), ImmutableArray.CreateRange(new[] { nodeB, nodeA }), ImmutableArray.CreateRange(new[] { sourceS2, sourceS1 }), CoverageMap.From(new[] { new CoverageEntry(new FieldPath("sources/s2"), CoverageReason.Stale), new CoverageEntry(new FieldPath("nodes/b"), CoverageReason.Virtualized) }, maxEntries: 4));
    }

    [Test]
    public void TheMultiEntityVectorEncodesByteExactlyDespiteReversedInputOrder()
    {
        var result = _codec.Encode(Vector3World());
        Assert.That(CodecFixtures.ToHex(result.CopyPayload()), Is.EqualTo(Vector3Hex));
        Assert.That(CodecFixtures.ToHex(result.ContentDigest.ToArray()), Is.EqualTo(Vector3Sha256));
    }

    [Test]
    public void TheMultiEntityVectorDecodesAndSurvivesCanonicalReencodeEnforcement()
    {
        var decoded = _codec.Decode(CodecFixtures.FromHex(Vector3Hex), CodecFixtures.InstanceId, CodecFixtures.Revision);

        Assert.That(decoded.Nodes.Length, Is.EqualTo(2));
        Assert.That(decoded.Nodes[0].Key, Is.EqualTo("a"));
        Assert.That(decoded.Nodes[1].Key, Is.EqualTo("b"));
        Assert.That(decoded.Nodes[1].Parent, Is.EqualTo("a"));
        Assert.That(decoded.Sources.Length, Is.EqualTo(2));
        Assert.That(decoded.Sources[1].Omission, Is.EqualTo(CoverageReason.Stale));
        Assert.That(decoded.Sources[1].RedactedFieldNames[0], Is.EqualTo("z"));
        Assert.That(decoded.Coverage.Entries.Length, Is.EqualTo(2));
    }

    private const string Vector4Hex = "535243530101760100016404726f6f740204f090808001720000000003efbca1017200000000" + "000000";

    private const string Vector4Sha256 = "821c9b7fb64aba35f87b61e84852ea7e1ed55d4913071d1f85b54fc94031171d";

    [Test]
    public void CanonicalOrderFollowsUtf16CodeUnitsNotUtf8Bytes()
    {
        var nodeFullwidthA = new ObservedNode("Ａ", new NodeRole("r"), null, ImmutableArray<ObservedAttribute>.Empty, ImmutableArray<ObservedCapability>.Empty, 0);
        var nodeLinearB = new ObservedNode("\U00010000", new NodeRole("r"), null, ImmutableArray<ObservedAttribute>.Empty, ImmutableArray<ObservedCapability>.Empty, 0);
        var result = _codec.Encode(new ObservationSnapshot(CodecFixtures.Basis(), ImmutableArray.CreateRange(new[] { nodeFullwidthA, nodeLinearB }), ImmutableArray<ObservedSource>.Empty, CoverageMap.Full));

        var hex = CodecFixtures.ToHex(result.CopyPayload());
        Assert.That(hex, Is.EqualTo(Vector4Hex));
        Assert.That(CodecFixtures.ToHex(result.ContentDigest.ToArray()), Is.EqualTo(Vector4Sha256));
        Assert.That(hex.IndexOf("f0908080", StringComparison.Ordinal), Is.LessThan(hex.IndexOf("efbca1", StringComparison.Ordinal)), "the non-BMP key must precede the BMP key: UTF-16 ordinal order, not UTF-8 byte order");
    }

    [Test]
    public void TheNonBmpVectorDecodes()
    {
        var decoded = _codec.Decode(CodecFixtures.FromHex(Vector4Hex), CodecFixtures.InstanceId, CodecFixtures.Revision);

        Assert.That(decoded.Nodes[0].Key, Is.EqualTo("\U00010000"));
        Assert.That(decoded.Nodes[1].Key, Is.EqualTo("Ａ"));
    }

    private static string Vector5Hex()
    {
        var a127 = string.Concat(System.Linq.Enumerable.Repeat("61", 127));
        var a128 = string.Concat(System.Linq.Enumerable.Repeat("61", 128));
        return "535243530101760100016404726f6f74" + "00" + "01" + "0173" + "0173" + "01" + "00" + "00" + "02" + "0170" + "01" + "7f" + a127 + "0171" + "01" + "8001" + a128 + "00" + "00" + "00";
    }

    private const string Vector5Sha256 = "0a9ab9d1d1efedcf44c38dd332fede13e1d3c45a426c11fa0bb6aa070ad25069";

    [Test]
    public void VarintLengthsCrossTheOneByteBoundaryInMinimalForm()
    {
        var result = _codec.Encode(new ObservationSnapshot(CodecFixtures.Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray.CreateRange(new[] { new ObservedSource("s", "s", ImmutableArray.CreateRange(new[] { new NamedField("q", FieldValue.Of(new string('a', 128))), new NamedField("p", FieldValue.Of(new string('a', 127))) }), ImmutableArray<string>.Empty, omission: null) }), CoverageMap.Full));

        Assert.That(CodecFixtures.ToHex(result.CopyPayload()), Is.EqualTo(Vector5Hex()));
        Assert.That(CodecFixtures.ToHex(result.ContentDigest.ToArray()), Is.EqualTo(Vector5Sha256));
    }

    [Test]
    public void TheBoundaryVectorDecodes()
    {
        var decoded = _codec.Decode(CodecFixtures.FromHex(Vector5Hex()), CodecFixtures.InstanceId, CodecFixtures.Revision);

        Assert.That(decoded.Sources[0].Fields[0].Value.AsString.Length, Is.EqualTo(127));
        Assert.That(decoded.Sources[0].Fields[1].Value.AsString.Length, Is.EqualTo(128));
    }
}
