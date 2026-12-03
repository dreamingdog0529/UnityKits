using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class MalformedInputTests
{
    private static readonly DeterministicStateCodec _codec = new();

    private static byte[] Golden() => _codec.Encode(CodecFixtures.Representative()).CopyPayload();

    private static CanonicalStateFormatException DecodeFails(byte[] payload) => AssertEx.Throws<CanonicalStateFormatException>(() => _codec.Decode(payload, CodecFixtures._incarnation, CodecFixtures._revision));

    [Test]
    public void EveryStrictPrefixIsTruncated()
    {
        var payload = Golden();
        for (var length = 0; length < payload.Length; length++)
        {
            var prefix = new byte[length];
            Array.Copy(payload, prefix, length);
            DecodeFails(prefix);
        }
    }

    [Test]
    public void TrailingBytesAreRejected()
    {
        var payload = Golden();
        var extended = new byte[payload.Length + 1];
        Array.Copy(payload, extended, payload.Length);
        Assert.That(DecodeFails(extended).Code, Is.EqualTo("TrailingBytes"));
    }

    [Test]
    public void BadMagicAndUnsupportedVersionsAreRejected()
    {
        var wrongMagic = Golden();
        wrongMagic[0] = 0x54;
        Assert.That(DecodeFails(wrongMagic).Code, Is.EqualTo("BadMagic"));

        var wrongVersion = Golden();
        wrongVersion[4] = 0x02;
        Assert.That(DecodeFails(wrongVersion).Code, Is.EqualTo("UnsupportedVersion"), "readers reject an unsupported version rather than guess");
    }

    [Test]
    public void VarintsMustBeMinimalBoundedAndTerminated()
    {
        var nonMinimal = Splice(Golden(), 4, 1, new byte[] { 0x81, 0x00 });
        Assert.That(DecodeFails(nonMinimal).Code, Is.EqualTo("NonMinimalVarint"));

        var tooLong = Splice(Golden(), 4, 1, new byte[] { 0x81, 0x81, 0x81, 0x81, 0x81, 0x01 });
        Assert.That(DecodeFails(tooLong).Code, Is.EqualTo("VarintOverflow"));

        var overflow = Splice(Golden(), 4, 1, new byte[] { 0x80, 0x80, 0x80, 0x80, 0x08 });
        Assert.That(DecodeFails(overflow).Code, Is.EqualTo("VarintOverflow"));

        Assert.That(DecodeFails(new byte[] { 0x53, 0x52, 0x43, 0x53, 0x81 }).Code, Is.EqualTo("Truncated"));
    }

    [Test]
    public void VaruintBoundaryValuesRoundTripInsideStrings()
    {
        foreach (var length in new[] { 127, 128 })
        {
            var materialization = new ObservationMaterialization(CodecFixtures.Basis(scope: new string('x', length)), ImmutableArray<MaterializedNode>.Empty, ImmutableArray<MaterializedSource>.Empty, CoverageMap.Full);
            var decoded = _codec.Decode(_codec.Encode(materialization).CopyPayload(), CodecFixtures._incarnation, CodecFixtures._revision);
            Assert.That(decoded.Basis.Scope.Length, Is.EqualTo(length));
        }

        foreach (var length in new[] { 16383, 16384 })
        {
            var materialization = new ObservationMaterialization(CodecFixtures.Basis(), ImmutableArray<MaterializedNode>.Empty, ImmutableArray.CreateRange(new[] { new MaterializedSource(new StateSourceKey("s"), new StateSourceContractRef(new StateSourceContractId("s"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new NamedField("v", FieldValue.Of(new string('x', length))) }), ImmutableArray<string>.Empty, omission: null) }), CoverageMap.Full);
            var decoded = _codec.Decode(_codec.Encode(materialization).CopyPayload(), CodecFixtures._incarnation, CodecFixtures._revision);
            Assert.That(decoded.Sources[0].Fields[0].Value.AsString.Length, Is.EqualTo(length));
        }
    }

    [Test]
    public void AHostileCountCannotForceAnOversizedAllocation()
    {
        var minimal = _codec.Encode(CodecFixtures.Minimal()).CopyPayload();
        var nodeCountOffset = minimal.Length - 4;
        var bombed = Splice(minimal, nodeCountOffset, 1, new byte[] { 0x80, 0x80, 0x80, 0x80, 0x04 });
        Assert.That(DecodeFails(bombed).Code, Is.EqualTo("Truncated"));
    }

    [Test]
    public void StrictUtf8RejectsEveryLossyForm()
    {
        byte[] WithDomainBytes(params byte[] raw)
        {
            var minimal = _codec.Encode(CodecFixtures.Minimal()).CopyPayload();
            var replacement = new byte[1 + raw.Length];
            replacement[0] = (byte)raw.Length;
            Array.Copy(raw, 0, replacement, 1, raw.Length);
            return Splice(minimal, 9, 2, replacement);
        }

        Assert.That(DecodeFails(WithDomainBytes(0xC1, 0x81)).Code, Is.EqualTo("InvalidUtf8"), "overlong encoding");
        Assert.That(DecodeFails(WithDomainBytes(0x80)).Code, Is.EqualTo("InvalidUtf8"), "stray continuation byte");
        Assert.That(DecodeFails(WithDomainBytes(0xED, 0xA0, 0x80)).Code, Is.EqualTo("InvalidUtf8"), "CESU-style encoded surrogate");
        Assert.That(DecodeFails(WithDomainBytes(0xF4, 0x90, 0x80, 0x80)).Code, Is.EqualTo("InvalidUtf8"), "scalar above U+10FFFF");
        Assert.That(DecodeFails(WithDomainBytes(0xE3, 0x81)).Code, Is.EqualTo("InvalidUtf8").Or.EqualTo("Truncated"), "truncated multi-byte sequence");
        Assert.That(DecodeFails(WithDomainBytes(0xFF)).Code, Is.EqualTo("InvalidUtf8"));
    }

    [Test]
    public void DiscriminatorBytesRejectEveryForeignValue()
    {
        var payload = Golden();
        var codes = new HashSet<string> { "InvalidBoolean", "InvalidOption", "UnknownValueTag", "BadMagic", "UnsupportedVersion", "NonMinimalVarint", "VarintOverflow", "Truncated", "InvalidUtf8", "UnknownReasonCode", "NonCanonical", "InvalidStructure", "NaNFloat", "TrailingBytes" };

        for (var offset = 4; offset < payload.Length; offset++)
        {
            var mutated = Golden();
            if (mutated[offset] == 0xF6)
            {
                continue;
            }

            mutated[offset] = 0xF6;
            try
            {
                var decoded = _codec.Decode(mutated, CodecFixtures._incarnation, CodecFixtures._revision);
                Assert.That(_codec.Encode(decoded).CopyPayload(), Is.EqualTo(mutated), $"offset {offset}: a successful decode must mean the mutation is itself canonical");
            }
            catch (CanonicalStateFormatException exception)
            {
                Assert.That(codes, Does.Contain(exception.Code), $"offset {offset}");
            }
        }
    }

    [Test]
    public void NaNBitPatternsAreRejected()
    {
        var payload = Golden();
        var tagOffset = FindSequence(payload, new byte[] { 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x05 });
        foreach (var nan in new[] { new byte[] { 0x7F, 0xF8, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01 }, new byte[] { 0xFF, 0xF8, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 } })
        {
            var mutated = Golden();
            mutated[tagOffset] = 0x04;
            Array.Copy(nan, 0, mutated, tagOffset + 1, 8);
            Assert.That(DecodeFails(mutated).Code, Is.EqualTo("NaNFloat"));
        }
    }

    [Test]
    public void StructuralViolationsAndNonCanonicalFormsSplitByCode()
    {
        var payload = Golden();
        var entry = new byte[] { 0x09, 0x6E, 0x6F, 0x64, 0x65, 0x73, 0x2F, 0x63, 0x75, 0x74, 0x0F, 0x42, 0x75, 0x64, 0x67, 0x65, 0x74, 0x54, 0x72, 0x75, 0x6E, 0x63, 0x61, 0x74, 0x65, 0x64 };
        var entryOffset = FindSequence(payload, entry);
        var duplicated = new List<byte>(payload);
        duplicated[entryOffset - 1] = 0x02; // 完全性の件数を 1 → 2 にします
        duplicated.InsertRange(entryOffset + entry.Length, entry);
        Assert.That(DecodeFails(duplicated.ToArray()).Code, Is.EqualTo("InvalidStructure"));

        var second = new List<byte>
        {
            0x09,
            0x6E,
            0x6F,
            0x64,
            0x65,
            0x73,
            0x2F,
            0x61,
            0x61,
            0x61, // "nodes/aaa" のケースです
            0x0F,
            0x42,
            0x75,
            0x64,
            0x67,
            0x65,
            0x74,
            0x54,
            0x72,
            0x75,
            0x6E,
            0x63,
            0x61,
            0x74,
            0x65,
            0x64,
        };
        var unsorted = new List<byte>(payload);
        unsorted[entryOffset - 1] = 0x02;
        unsorted.InsertRange(entryOffset + entry.Length, second); // "aaa" の前に "cut" があるケースです
        Assert.That(DecodeFails(unsorted.ToArray()).Code, Is.EqualTo("NonCanonical"));

        var collided = Golden();
        var redactedName = new byte[] { 0x06, 0x73, 0x65, 0x63, 0x72, 0x65, 0x74 };
        var redactedOffset = LastSequence(collided, redactedName);
        var count = new byte[] { 0x05, 0x63, 0x6F, 0x75, 0x6E, 0x74 };
        var replaced = Splice(collided, redactedOffset, redactedName.Length, count);
        Assert.That(DecodeFails(replaced).Code, Is.EqualTo("InvalidStructure"));
    }

    [Test]
    public void InternalPrimitiveFailureSurfacesAsCanonicalStateFormatExceptionWithSameCodeAndPosition()
    {
        var nonMinimal = Splice(Golden(), 4, 1, new byte[] { 0x81, 0x00 });
        var exception = DecodeFails(nonMinimal);
        Assert.That(exception.GetType(), Is.EqualTo(typeof(CanonicalStateFormatException)), "the internal primitive exception type never leaks to callers");
        Assert.That(exception.Code, Is.EqualTo("NonMinimalVarint"), "the surface exception carries the primitive's code");
        Assert.That(exception.Offset, Is.EqualTo(4), "the surface exception carries the primitive's position (the varint starts at offset 4)");

        var truncated = DecodeFails(new byte[] { 0x53, 0x52, 0x43, 0x53, 0x81 });
        Assert.That(truncated.Code, Is.EqualTo("Truncated"));
        Assert.That(truncated.Offset, Is.EqualTo(5));
    }

    [Test]
    public void UnknownReasonCodesAreRejected()
    {
        var payload = Golden();
        var reason = new byte[] { 0x0F, 0x42, 0x75, 0x64, 0x67, 0x65, 0x74, 0x54, 0x72, 0x75, 0x6E, 0x63, 0x61, 0x74, 0x65, 0x64 };
        var offset = FindSequence(payload, reason);
        var mutated = Golden();
        mutated[offset + 1] = 0x58; // "XudgetTruncated" のケースです
        Assert.That(DecodeFails(mutated).Code, Is.EqualTo("UnknownReasonCode"));
    }

    private static byte[] Splice(byte[] payload, int offset, int removeLength, byte[] replacement)
    {
        var result = new List<byte>(payload);
        result.RemoveRange(offset, removeLength);
        result.InsertRange(offset, replacement);
        return result.ToArray();
    }

    private static int FindSequence(byte[] payload, byte[] sequence)
    {
        for (var i = 0; i <= payload.Length - sequence.Length; i++)
        {
            var match = true;
            for (var j = 0; j < sequence.Length && match; j++)
            {
                match = payload[i + j] == sequence[j];
            }

            if (match)
            {
                return i;
            }
        }

        throw new InvalidOperationException("sequence not found");
    }

    private static int LastSequence(byte[] payload, byte[] sequence)
    {
        var last = -1;
        for (var i = 0; i <= payload.Length - sequence.Length; i++)
        {
            var match = true;
            for (var j = 0; j < sequence.Length && match; j++)
            {
                match = payload[i + j] == sequence[j];
            }

            if (match)
            {
                last = i;
            }
        }

        if (last < 0)
        {
            throw new InvalidOperationException("sequence not found");
        }

        return last;
    }
}
