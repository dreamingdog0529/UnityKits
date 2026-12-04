using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class GoldenVectorAndDeterminismTests
{
    private const string Vector1Hex = "535243530101760100016404726f6f7400000000";

    private const string Vector1Sha256 = "a11521e8718da761ff84ca6ef5b9e8877e74f754733373cc8648a83aa878306b";

    private const string Vector2Hex = "53524353010e6167656e742d7374616e6461726401000c6167656e742d646f6d61696e04726f6f74" + "01047361766506627574746f6e010570616e656c02056c6162656c000104536176650673656372" + "6574010106496e766f6b65010001020109696e76656e746f727909696e76656e746f7279010000" + "0105636f756e7402000000000000000501067365637265740101096e6f6465732f6375740f4275" + "646765745472756e6361746564";

    private const string Vector2Sha256 = "77ca21927ef0f1ddf361a9ceddc08e6aadf2a65ea82cd964a7d032280488455a";

    private static readonly DeterministicStateCodec _codec = new();

    [Test]
    public void TheMinimalVectorEncodesByteExactly()
    {
        var result = _codec.Encode(CodecFixtures.Minimal());
        Assert.That(CodecFixtures.ToHex(result.CopyPayload()), Is.EqualTo(Vector1Hex));
        Assert.That(CodecFixtures.ToHex(result.ContentDigest.ToArray()), Is.EqualTo(Vector1Sha256));
        Assert.That(result.ContentDigest.Algorithm, Is.EqualTo("sha256"));
        Assert.That(DeterministicStateCodec.RepresentationVersion, Is.EqualTo(1));
        Assert.That(result.Length, Is.EqualTo(result.CopyPayload().Length));
    }

    [Test]
    public void TheRepresentativeVectorEncodesByteExactly()
    {
        var result = _codec.Encode(CodecFixtures.Representative());
        Assert.That(CodecFixtures.ToHex(result.CopyPayload()), Is.EqualTo(Vector2Hex));
        Assert.That(CodecFixtures.ToHex(result.ContentDigest.ToArray()), Is.EqualTo(Vector2Sha256));
    }

    [Test]
    public void EncodingIsDeterministicAcrossInstancesAndInputOrder()
    {
        var first = _codec.Encode(CodecFixtures.Representative());
        var second = _codec.Encode(CodecFixtures.Representative());
        var permuted = new DeterministicStateCodec().Encode(CodecFixtures.Representative(permuteInputOrder: true));

        Assert.That(second.CopyPayload(), Is.EqualTo(first.CopyPayload()));
        Assert.That(permuted.CopyPayload(), Is.EqualTo(first.CopyPayload()), "constructor normalization makes input order irrelevant");
        Assert.That(permuted.ContentDigest, Is.EqualTo(first.ContentDigest));
    }

    [Test]
    public void TemporalLegsNeverInfluenceTheContentDigest()
    {
        var baseline = _codec.Encode(CodecFixtures.Minimal());
        var laterRevision = _codec.Encode(CodecFixtures.Minimal(revision: 999));
        var otherInstance = _codec.Encode(CodecFixtures.Minimal(instanceId: "instance-2"));

        Assert.That(laterRevision.ContentDigest, Is.EqualTo(baseline.ContentDigest));
        Assert.That(laterRevision.CopyPayload(), Is.EqualTo(baseline.CopyPayload()));
        Assert.That(otherInstance.ContentDigest, Is.EqualTo(baseline.ContentDigest));
    }

    [Test]
    public void ProjectionIdentityLegsEachInfluenceTheContentDigest()
    {
        var baseline = _codec.Encode(CodecFixtures.Minimal()).ContentDigest;
        Assert.That(_codec.Encode(CodecFixtures.Minimal(view: "w")).ContentDigest, Is.Not.EqualTo(baseline));
        Assert.That(_codec.Encode(CodecFixtures.Minimal(domain: "e")).ContentDigest, Is.Not.EqualTo(baseline));
        Assert.That(_codec.Encode(CodecFixtures.Minimal(scope: "sub")).ContentDigest, Is.Not.EqualTo(baseline));
    }

    [Test]
    public void DistinctValueStatesProduceDistinctPayloads()
    {
        ObservationSnapshot WithAttribute(ObservedAttribute[] attributes) => new(CodecFixtures.Basis(), ImmutableArray.CreateRange(new[] { new ObservedNode("n", NodeRole.Button, null, ImmutableArray.CreateRange(attributes), ImmutableArray<ObservedCapability>.Empty, 0) }), ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);

        var absent = _codec.Encode(WithAttribute(System.Array.Empty<ObservedAttribute>()));
        var nullValue = _codec.Encode(WithAttribute(new[] { new ObservedAttribute("a", FieldValue.Null, redacted: false) }));
        var redacted = _codec.Encode(WithAttribute(new[] { new ObservedAttribute("a", default, redacted: true) }));
        var emptyString = _codec.Encode(WithAttribute(new[] { new ObservedAttribute("a", FieldValue.Of(""), redacted: false) }));

        var payloads = new[] { absent, nullValue, redacted, emptyString }.Select(result => CodecFixtures.ToHex(result.CopyPayload())).ToArray();
        Assert.That(payloads.Distinct().Count(), Is.EqualTo(4), "absent, null, redacted, and empty-string are four distinct comparator inputs");
    }

    [Test]
    public void LengthFramingSeparatesAdjacentText()
    {
        ObservationSnapshot WithSourceField(string name, string value) => new(CodecFixtures.Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray.CreateRange(new[] { new ObservedSource("s", "s", ImmutableArray.CreateRange(new[] { new NamedField(name, FieldValue.Of(value)) }), ImmutableArray<string>.Empty, omission: null) }), CoverageMap.Full);

        Assert.That(CodecFixtures.ToHex(_codec.Encode(WithSourceField("ab", "c")).CopyPayload()), Is.Not.EqualTo(CodecFixtures.ToHex(_codec.Encode(WithSourceField("a", "bc")).CopyPayload())), "framing keeps ('ab','c') and ('a','bc') apart by construction");
    }

    [Test]
    public void FloatBitPatternsAreFaithful()
    {
        ObservationSnapshot WithFloat(double value) => new(CodecFixtures.Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray.CreateRange(new[] { new ObservedSource("s", "s", ImmutableArray.CreateRange(new[] { new NamedField("f", FieldValue.Of(value)) }), ImmutableArray<string>.Empty, omission: null) }), CoverageMap.Full);

        Assert.That(_codec.Encode(WithFloat(-0.0)).ContentDigest, Is.Not.EqualTo(_codec.Encode(WithFloat(0.0)).ContentDigest));
        Assert.That(_codec.Encode(WithFloat(double.PositiveInfinity)).ContentDigest, Is.Not.EqualTo(_codec.Encode(WithFloat(double.NegativeInfinity)).ContentDigest));
    }

    [Test]
    public void RootTruncationAndAvailabilityAreDistinct()
    {
        var complete = _codec.Encode(CodecFixtures.Minimal());
        var truncated = _codec.Encode(new ObservationSnapshot(CodecFixtures.Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray<ObservedSource>.Empty, CoverageMap.From(System.Array.Empty<CoverageEntry>(), maxEntries: 1, rootTruncated: true)));
        Assert.That(truncated.ContentDigest, Is.Not.EqualTo(complete.ContentDigest));

        ObservationSnapshot WithAvailability(bool available) => new(CodecFixtures.Basis(), ImmutableArray.CreateRange(new[] { new ObservedNode("n", NodeRole.Button, null, ImmutableArray<ObservedAttribute>.Empty, ImmutableArray.CreateRange(new[] { new ObservedCapability(new CapabilityId("Invoke"), available) }), 0) }), ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);
        Assert.That(_codec.Encode(WithAvailability(true)).ContentDigest, Is.Not.EqualTo(_codec.Encode(WithAvailability(false)).ContentDigest));
    }
}
