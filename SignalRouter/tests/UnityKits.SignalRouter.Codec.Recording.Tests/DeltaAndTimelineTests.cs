using System;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Sessions;

namespace UnityKits.SignalRouter.Sessions.Tests;

public sealed class DeltaAndTimelineTests
{
    private static readonly RecordedPredicateDescriptor _probe = new("probe", ContractGrammar.DefaultVersion);

    private static Digest DigestOf(byte[] payload) => Digest.Sha256(payload);

    private static byte[] Payload(int length, byte fill)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
        {
            bytes[i] = fill;
        }

        return bytes;
    }

    private static SessionWriter Open(InMemorySessionStore store, string id)
    {
        var writer = new SessionWriter(store.Create(id));
        writer.WriteHeader(id, ArtifactRoundTripTests.InstanceId);
        return writer;
    }

    private static SessionReadResult Read(InMemorySessionStore store, string id) => SessionReader.Read(store.ReadAll(id, ArtifactRoundTripTests._limits.MaxSessionBytes), ArtifactRoundTripTests._limits);

    [Test]
    public void ASimilarBlobDeltaEncodesAndReconstructsExactly()
    {
        var baseBytes = Payload(300, 0x41);
        var result = Payload(300, 0x41);
        result[150] = 0x42;
        result[151] = 0x43;

        var store = new InMemorySessionStore();
        using (var writer = Open(store, "delta"))
        {
            Assert.That(writer.AppendBlob(DigestOf(baseBytes), baseBytes), Is.EqualTo(WriteAnswer.Committed));
            Assert.That(writer.AppendBlobOrDelta(DigestOf(result), result, DigestOf(baseBytes), baseBytes, long.MaxValue, out var wroteDelta), Is.EqualTo(WriteAnswer.Committed));
            Assert.That(wroteDelta, Is.True, "a two-byte change must delta-encode");
        }

        var read = Read(store, "delta");
        Assert.That(read.IntegrityFailure, Is.False, read.IntegrityDetail);
        Assert.That(read.DeltaBlobCount, Is.EqualTo(1));
        Assert.That(read.TryGetBlob(DigestOf(result), out var reconstructed), Is.True);
        Assert.That(reconstructed, Is.EqualTo(result));
    }

    [Test]
    public void ADissimilarBlobFallsBackToAFullRecord()
    {
        var baseBytes = Payload(300, 0x41);
        var result = Payload(300, 0x42);

        var store = new InMemorySessionStore();
        using (var writer = Open(store, "full"))
        {
            writer.AppendBlob(DigestOf(baseBytes), baseBytes);
            Assert.That(writer.AppendBlobOrDelta(DigestOf(result), result, DigestOf(baseBytes), baseBytes, long.MaxValue, out var wroteDelta), Is.EqualTo(WriteAnswer.Committed));
            Assert.That(wroteDelta, Is.False, "a delta larger than the full record is never written");
        }

        var read = Read(store, "full");
        Assert.That(read.DeltaBlobCount, Is.Zero);
        Assert.That(read.TryGetBlob(DigestOf(result), out var reconstructed), Is.True);
        Assert.That(reconstructed, Is.EqualTo(result));
    }

    [Test]
    public void ALyingDeltaResultIdIsRefusedNotTrusted()
    {
        var baseBytes = Payload(300, 0x41);
        var result = Payload(300, 0x41);
        result[10] = 0x42;
        var lyingId = DigestOf(Payload(300, 0x77));

        var store = new InMemorySessionStore();
        using (var writer = Open(store, "lying"))
        {
            writer.AppendBlob(DigestOf(baseBytes), baseBytes);
            writer.AppendBlobOrDelta(lyingId, result, DigestOf(baseBytes), baseBytes, long.MaxValue, out _);
        }

        var read = Read(store, "lying");
        Assert.That(read.IntegrityFailure, Is.True, "verify-before-use, never writer trust");
        Assert.That(read.TryGetBlob(lyingId, out _), Is.False);
    }

    [Test]
    public void AChainBeyondTheDepthBoundIsStructural()
    {
        var store = new InMemorySessionStore();
        var previous = Payload(200, 0x41);
        using (var writer = Open(store, "chain"))
        {
            writer.AppendBlob(DigestOf(previous), previous);
            for (var i = 1; i <= RecordingSchema.MaxDeltaChainDepth + 1; i++)
            {
                var next = (byte[])previous.Clone();
                next[i % next.Length] ^= 0xFF;
                Assert.That(writer.AppendBlobOrDelta(DigestOf(next), next, DigestOf(previous), previous, long.MaxValue, out var wroteDelta), Is.EqualTo(WriteAnswer.Committed));
                Assert.That(wroteDelta, Is.True);
                previous = next;
            }
        }

        var read = Read(store, "chain");
        Assert.That(read.IntegrityFailure, Is.True, "the reader enforces the chain-depth bound");
        Assert.That(read.DeltaBlobCount, Is.EqualTo(RecordingSchema.MaxDeltaChainDepth));
        Assert.That(read.TryGetBlob(DigestOf(previous), out _), Is.False, "the record beyond the bound never becomes a blob");
    }

    [Test]
    public void TheDeltaBaseMustAlreadyBeInTheSession()
    {
        var store = new InMemorySessionStore();
        using var writer = Open(store, "nobase");
        var baseBytes = Payload(100, 0x41);
        try
        {
            writer.AppendBlobOrDelta(DigestOf(Payload(100, 0x42)), Payload(100, 0x42), DigestOf(baseBytes), baseBytes, long.MaxValue, out _);
            Assert.Fail("Expected an InvalidOperationException.");
        }
        catch (InvalidOperationException) { }
    }

    [Test]
    public void TimelineRecordsRoundTripAndNeverBecomeCheckpoints()
    {
        var store = new InMemorySessionStore();
        using (var writer = Open(store, "timeline"))
        {
            Assert.That(writer.AppendTimeline(TimelineRecord.WaitPoll(new OperationId("wait-1"), _probe, 7), long.MaxValue), Is.EqualTo(WriteAnswer.Committed));
            Assert.That(writer.AppendTimeline(TimelineRecord.Gap(3), long.MaxValue), Is.EqualTo(WriteAnswer.Committed));
        }

        var read = Read(store, "timeline");
        Assert.That(read.IntegrityFailure, Is.False, read.IntegrityDetail);
        Assert.That(read.Checkpoints.Length, Is.Zero, "timeline records are never evidence");
        Assert.That(read.Timeline.Length, Is.EqualTo(2));
        Assert.That(read.Timeline[0].Kind, Is.EqualTo(TimelineRecordKinds.WaitPoll));
        Assert.That(read.Timeline[0].Operation, Is.EqualTo(new OperationId("wait-1")));
        Assert.That(read.Timeline[0].Predicate, Is.EqualTo(_probe));
        Assert.That(read.Timeline[0].Revision, Is.EqualTo(7));
        Assert.That(read.Timeline[1].Kind, Is.EqualTo(TimelineRecordKinds.Gap));
        Assert.That(read.Timeline[1].DroppedCount, Is.EqualTo(3));
    }

    [Test]
    public void AnUnknownTimelineKindIsSkippedNotRefused()
    {
        var store = new InMemorySessionStore();
        using (var writer = Open(store, "unknown"))
        {
            writer.AppendTimeline(TimelineRecord.Gap(1), long.MaxValue);
        }

        var clean = store.ReadAll("unknown", ArtifactRoundTripTests._limits.MaxSessionBytes);
        var kindString = System.Text.Encoding.ASCII.GetBytes("MysteryKind");
        var payload = new byte[1 + kindString.Length + 3];
        payload[0] = (byte)kindString.Length;
        kindString.CopyTo(payload, 1);
        payload[^3] = 0xDE;
        payload[^2] = 0xAD;
        payload[^1] = 0x01;
        var framed = new byte[1 + 1 + payload.Length + 5];
        framed[0] = (byte)RecordKind.Timeline;
        framed[1] = (byte)payload.Length;
        payload.CopyTo(framed, 2);
        var crc = TestCrc(framed.Take(2 + payload.Length).ToArray());
        framed[2 + payload.Length] = (byte)(crc >> 24);
        framed[3 + payload.Length] = (byte)(crc >> 16);
        framed[4 + payload.Length] = (byte)(crc >> 8);
        framed[5 + payload.Length] = (byte)crc;
        framed[6 + payload.Length] = RecordingSchema.CommitByte;

        var extended = clean.Concat(framed).ToArray();
        var read = SessionReader.Read(extended, ArtifactRoundTripTests._limits);
        Assert.That(read.IntegrityFailure, Is.False, read.IntegrityDetail);
        Assert.That(read.TruncatedTail, Is.False);
        Assert.That(read.Timeline.Length, Is.EqualTo(1), "only the known kind decodes");
        Assert.That(read.Timeline[0].Kind, Is.EqualTo(TimelineRecordKinds.Gap));
    }

    [Test]
    public void TheAggregateDecodedBudgetStopsDeltaAmplification()
    {
        var limits = new SessionReadLimits(maxSessionBytes: 1024 * 1024, maxRecordCount: 128, maxRecordBytes: 64 * 1024, maxBlobBytes: 1024, maxStringLength: 1024, maxTotalBlobBytes: 128);
        var store = new InMemorySessionStore();
        var previous = Payload(64, 0x41);
        using (var writer = Open(store, "amplify"))
        {
            writer.AppendBlob(DigestOf(previous), previous);
            for (var i = 1; i <= 2; i++)
            {
                var next = (byte[])previous.Clone();
                next[8 * i] ^= 0xFF;
                writer.AppendBlobOrDelta(DigestOf(next), next, DigestOf(previous), previous, long.MaxValue, out var wroteDelta);
                Assert.That(wroteDelta, Is.True);
                previous = next;
            }
        }

        try
        {
            SessionReader.Read(store.ReadAll("amplify", limits.MaxSessionBytes), limits);
            Assert.Fail("Expected a SessionFormatException.");
        }
        catch (SessionFormatException exception)
        {
            Assert.That(exception.Code, Is.EqualTo("OverBudget"));
        }
    }

    [Test]
    public void TheDeltaRecordLayoutMatchesTheIndependentDerivation()
    {
        var baseBytes = Payload(100, 0x41);
        var result = Payload(100, 0x41);
        result[50] = 0xEE;

        var store = new InMemorySessionStore();
        long headerAndBase;
        using (var writer = Open(store, "layout"))
        {
            writer.AppendBlob(DigestOf(baseBytes), baseBytes);
            headerAndBase = writer.WrittenBytes;
            writer.AppendBlobOrDelta(DigestOf(result), result, DigestOf(baseBytes), baseBytes, long.MaxValue, out var wroteDelta);
            Assert.That(wroteDelta, Is.True);
        }

        var bytes = store.ReadAll("layout", ArtifactRoundTripTests._limits.MaxSessionBytes);
        var actual = bytes.Skip((int)headerAndBase).ToArray();

        var payload = EncodedDigest(result).Concat(EncodedDigest(baseBytes)).Concat(new byte[] { 0x64, 0x32, 0x31, 0x01, 0xEE }).ToArray();
        var expected = Frame((byte)RecordKind.DeltaBlob, payload);
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void TheGapRecordLayoutMatchesTheIndependentDerivation()
    {
        var store = new InMemorySessionStore();
        long headerLength;
        using (var writer = Open(store, "gaplayout"))
        {
            headerLength = writer.WrittenBytes;
            writer.AppendTimeline(TimelineRecord.Gap(3), long.MaxValue);
        }

        var bytes = store.ReadAll("gaplayout", ArtifactRoundTripTests._limits.MaxSessionBytes);
        var actual = bytes.Skip((int)headerLength).ToArray();

        var kind = System.Text.Encoding.ASCII.GetBytes("TimelineGap");
        var payload = new byte[] { (byte)kind.Length }
            .Concat(kind)
            .Concat(new byte[] { 0, 0, 0, 0, 0, 0, 0, 3 })
            .ToArray();
        Assert.That(actual, Is.EqualTo(Frame((byte)RecordKind.Timeline, payload)));
    }

    private static byte[] EncodedDigest(byte[] payload)
    {
        var digest = SHA256.HashData(payload);
        return new byte[] { 0x06 }
            .Concat(System.Text.Encoding.ASCII.GetBytes("sha256"))
            .Concat(new byte[] { 0x20 })
            .Concat(digest)
            .ToArray();
    }

    private static byte[] Frame(byte kind, byte[] payload)
    {
        Assert.That(payload.Length, Is.LessThan(128), "single-byte varuint framing only");
        var framed = new byte[1 + 1 + payload.Length + 5];
        framed[0] = kind;
        framed[1] = (byte)payload.Length;
        payload.CopyTo(framed, 2);
        var crc = TestCrc(framed.Take(2 + payload.Length).ToArray());
        framed[2 + payload.Length] = (byte)(crc >> 24);
        framed[3 + payload.Length] = (byte)(crc >> 16);
        framed[4 + payload.Length] = (byte)(crc >> 8);
        framed[5 + payload.Length] = (byte)crc;
        framed[6 + payload.Length] = RecordingSchema.CommitByte;
        return framed;
    }

    private static uint TestCrc(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x82F63B78u : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
