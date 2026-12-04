using System;
using System.Buffers;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class RoundTripAndVerifyTests
{
    private static readonly string[] _source = new[] { "secret" };
    private static readonly DeterministicStateCodec _codec = new();

    private static ObservationSnapshot RoundTrip(ObservationSnapshot original)
    {
        var encoded = _codec.Encode(original);
        return _codec.Decode(encoded.CopyPayload(), original.Basis.InstanceId, original.Basis.Revision);
    }

    [Test]
    public void TheRepresentativeWorldRoundTripsStructurally()
    {
        var original = CodecFixtures.Representative();
        var decoded = RoundTrip(original);

        Assert.That(decoded.Basis, Is.EqualTo(original.Basis));
        Assert.That(decoded.Nodes, Is.EqualTo(original.Nodes));
        Assert.That(decoded.Sources, Is.EqualTo(original.Sources));
        Assert.That(decoded.Coverage, Is.EqualTo(original.Coverage));
    }

    [Test]
    public void EveryValueKindRoundTrips()
    {
        var source = new ObservedSource("s", "s", ImmutableArray.CreateRange(new[] { new NamedField("b", FieldValue.Of(true)), new NamedField("f", FieldValue.Of(-123.456)), new NamedField("i", FieldValue.Of(-9007199254740993L)), new NamedField("n", FieldValue.Null), new NamedField("s", FieldValue.Of("text-\U0001F600")) }), ImmutableArray<string>.Empty, omission: null);
        var original = new ObservationSnapshot(CodecFixtures.Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray.CreateRange(new[] { source }), CoverageMap.Full);

        Assert.That(RoundTrip(original).Sources, Is.EqualTo(original.Sources));
    }

    [Test]
    public void OmittedSourcesAndRootTruncationRoundTrip()
    {
        var original = new ObservationSnapshot(CodecFixtures.Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray.CreateRange(new[] { new ObservedSource("s", "s", ImmutableArray<NamedField>.Empty, ImmutableArray.CreateRange(_source), CoverageReason.Stale) }), CoverageMap.From(new[] { new CoverageEntry(new FieldPath("sources/s"), CoverageReason.Stale) }, maxEntries: 2, rootTruncated: true));
        var decoded = RoundTrip(original);

        Assert.That(decoded.Sources, Is.EqualTo(original.Sources));
        Assert.That(decoded.Coverage, Is.EqualTo(original.Coverage));
        Assert.That(decoded.Coverage.RootTruncated, Is.True);
    }

    [Test]
    public void DecodeReencodesToTheIdenticalBytes()
    {
        var encoded = _codec.Encode(CodecFixtures.Representative());
        var decoded = _codec.Decode(encoded.CopyPayload(), CodecFixtures.InstanceId, CodecFixtures.Revision);
        Assert.That(_codec.Encode(decoded).CopyPayload(), Is.EqualTo(encoded.CopyPayload()), "Encode(Decode(b)) == b holds by construction");
    }

    [Test]
    public void TheDecodedBasisCarriesTheSuppliedTemporalLegs()
    {
        var encoded = _codec.Encode(CodecFixtures.Minimal());
        var later = _codec.Decode(encoded.CopyPayload(), "instance-9", 42);

        Assert.That(later.Basis.InstanceId, Is.EqualTo("instance-9"));
        Assert.That(later.Basis.Revision, Is.EqualTo(42));
        Assert.That(later.Basis.Domain, Is.EqualTo("d"));
    }

    [Test]
    public void VerifyAcceptsTheGoodPairAndRejectsEveryFlippedByte()
    {
        var encoded = _codec.Encode(CodecFixtures.Minimal());
        var payload = encoded.CopyPayload();
        Assert.That(DeterministicStateCodec.Verify(encoded.ContentDigest, payload), Is.True);

        for (var offset = 0; offset < payload.Length; offset++)
        {
            var tampered = encoded.CopyPayload();
            tampered[offset] ^= 0x01;
            Assert.That(DeterministicStateCodec.Verify(encoded.ContentDigest, tampered), Is.False, $"a flip at offset {offset} must fail verification");
        }
    }

    [Test]
    public void VerifyRejectsForeignAlgorithmsAndDefaults()
    {
        var encoded = _codec.Encode(CodecFixtures.Minimal());
        var payload = encoded.CopyPayload();

        Assert.That(DeterministicStateCodec.Verify(Digest.From(encoded.ContentDigest.ToArray(), "sha512"), payload), Is.False, "a foreign algorithm never verifies, it answers false");
        Assert.That(DeterministicStateCodec.Verify(default, payload), Is.False);
        AssertEx.Throws<ArgumentNullException>(() => DeterministicStateCodec.Verify(encoded.ContentDigest, null!));
    }

    [Test]
    public void ReconstructionAtTheCapDoesNotFoldEntries()
    {
        var entries = new[] { new CoverageEntry(new FieldPath("nodes/a"), CoverageReason.BudgetTruncated), new CoverageEntry(new FieldPath("nodes/b"), CoverageReason.Stale), new CoverageEntry(new FieldPath("sources/s"), CoverageReason.SourceUnavailable) };
        var original = new ObservationSnapshot(CodecFixtures.Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray<ObservedSource>.Empty, CoverageMap.From(entries, maxEntries: entries.Length, rootTruncated: false));

        var decoded = RoundTrip(original);

        Assert.That(decoded.Coverage, Is.EqualTo(original.Coverage));
        Assert.That(decoded.Coverage.Entries.Length, Is.EqualTo(entries.Length), "at the cap the reconstruction budget equals the entry count, so no entry folds");
        Assert.That(decoded.Coverage.RootTruncated, Is.False);
    }

    [Test]
    public void ReturnedPoolBufferDoesNotLeakPreviousDomainBytes()
    {
        var encoded = _codec.Encode(CodecFixtures.Representative());
        var payloadLength = encoded.CopyPayload().Length;

        var borrowed = ArrayPool<byte>.Shared.Rent(4096);
        try
        {
            Assert.That(borrowed.Length, Is.GreaterThanOrEqualTo(payloadLength));
            for (var i = 0; i < payloadLength; i++)
            {
                Assert.That(borrowed[i], Is.EqualTo(0), $"byte {i} of a re-borrowed pool buffer must not carry the previous domain's canonical bytes");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(borrowed);
        }
    }

    [Test]
    public void TheCodecSurfaceIsStableAndReusable()
    {
        Assert.That(DeterministicStateCodec.AlgorithmId, Is.EqualTo("sha256"));
        Assert.That(DeterministicStateCodec.RepresentationVersion, Is.EqualTo(1));
        var codec = new DeterministicStateCodec();
        var first = codec.Encode(CodecFixtures.Minimal());
        var second = codec.Encode(CodecFixtures.Representative());
        var third = codec.Encode(CodecFixtures.Minimal());
        Assert.That(third.ContentDigest, Is.EqualTo(first.ContentDigest));
        Assert.That(second.ContentDigest, Is.Not.EqualTo(first.ContentDigest));
        AssertEx.Throws<ArgumentNullException>(() => codec.Encode(null!));
        AssertEx.Throws<ArgumentNullException>(() => codec.Decode(null!, CodecFixtures.InstanceId, CodecFixtures.Revision));
        AssertEx.Throws<ArgumentNullException>(() => codec.Decode(first.CopyPayload(), null!, CodecFixtures.Revision));
        AssertEx.Throws<ArgumentException>(() => codec.Decode(first.CopyPayload(), "", CodecFixtures.Revision));
    }
}
