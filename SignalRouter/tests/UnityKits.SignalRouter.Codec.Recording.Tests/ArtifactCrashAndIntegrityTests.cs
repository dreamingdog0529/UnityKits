using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Tests;

public sealed class ArtifactCrashAndIntegrityTests
{
    [Test]
    public void TheWriterEmitsStandardCrc32C()
    {
        Assert.That(IndependentCrc32C(System.Text.Encoding.ASCII.GetBytes("123456789")), Is.EqualTo(0xE3069283u));

        var store = new InMemorySessionStore();
        using (var writer = new SessionWriter(store.Create("crc")))
        {
            writer.WriteHeader("crc", ArtifactRoundTripTests.InstanceId);
            writer.AppendCheckpoint(EvidenceCheckpoint.ExternalMutationBarrier(0, 0, 0, 1, "external-source", ImmutableArray<OperationId>.Empty));
        }

        var bytes = store.ReadAll("crc", ArtifactRoundTripTests._limits.MaxSessionBytes);
        var recordStart = FindRecordStart(bytes);
        var crcOffset = bytes.Length - 5;
        var emitted = ((uint)bytes[crcOffset] << 24) | ((uint)bytes[crcOffset + 1] << 16) | ((uint)bytes[crcOffset + 2] << 8) | bytes[crcOffset + 3];
        var covered = new byte[crcOffset - recordStart];
        Array.Copy(bytes, recordStart, covered, 0, covered.Length);
        Assert.That(emitted, Is.EqualTo(IndependentCrc32C(covered)));
        Assert.That(bytes[^1], Is.EqualTo(RecordingSchema.CommitByte));
    }

    private static int FindRecordStart(byte[] session)
    {
        var position = 4;
        position++;
        position++;
        for (var i = 0; i < 2; i++)
        {
            var length = session[position];
            position += 1 + length;
        }

        return position;
    }

    private static uint IndependentCrc32C(byte[] data)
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

    [Test]
    public void ATornTailTruncatesAtEveryByteBoundary()
    {
        var store = new InMemorySessionStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteSession(store);
        var intact = SessionReader.Read(bytes, ArtifactRoundTripTests._limits);
        Assert.That(intact.Checkpoints.Length, Is.EqualTo(5));

        for (var length = bytes.Length - 1; length > 0; length--)
        {
            var truncatedBytes = new byte[length];
            Array.Copy(bytes, truncatedBytes, length);
            SessionReadResult result;
            try
            {
                result = SessionReader.Read(truncatedBytes, ArtifactRoundTripTests._limits);
            }
            catch (SessionFormatException)
            {
                Assert.That(length, Is.LessThan(32), "record-region truncation must not throw");
                continue;
            }

            Assert.That(result.Checkpoints.Length, Is.LessThanOrEqualTo(5));
            if (!result.TruncatedTail)
            {
                Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.Not.EqualTo(RecordingOutcomeKind.Completed), $"length {length} lost bytes silently");
            }
        }
    }

    [Test]
    public void ACorruptedByteReadsAsTornNeverAsEvidence()
    {
        var store = new InMemorySessionStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteSession(store);

        var corrupted = new byte[bytes.Length];
        Array.Copy(bytes, corrupted, bytes.Length);
        corrupted[bytes.Length - 10] ^= 0xFF;

        var result = SessionReader.Read(corrupted, ArtifactRoundTripTests._limits);
        Assert.That(result.TruncatedTail, Is.True, "a CRC mismatch reads as a torn record");
        Assert.That(result.Checkpoints.Length, Is.LessThan(5));
    }

    [Test]
    public void ABlobDigestMismatchDegradesToIntegrityFailure()
    {
        var store = new InMemorySessionStore();
        using (var writer = new SessionWriter(store.Create("bad-blob")))
        {
            writer.WriteHeader("bad-blob", ArtifactRoundTripTests.InstanceId);
            var lyingId = Digest.From(new byte[32]);
            writer.AppendBlob(lyingId, new byte[] { 1, 2, 3 });
        }

        var result = SessionReader.Read(store.ReadAll("bad-blob", ArtifactRoundTripTests._limits.MaxSessionBytes), ArtifactRoundTripTests._limits);
        Assert.That(result.IntegrityFailure, Is.True);
        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.Not.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void AnEvidenceSequenceGapDegradesToIntegrityFailure()
    {
        var store = new InMemorySessionStore();
        using (var writer = new SessionWriter(store.Create("gap")))
        {
            writer.WriteHeader("gap", ArtifactRoundTripTests.InstanceId);
            writer.AppendCheckpoint(EvidenceCheckpoint.ExternalMutationBarrier(0, 0, 0, 1, "external-source", ImmutableArray<OperationId>.Empty));
            writer.AppendCheckpoint(EvidenceCheckpoint.ExternalMutationBarrier(2, 0, 0, 2, "external-source", ImmutableArray<OperationId>.Empty));
        }

        var result = SessionReader.Read(store.ReadAll("gap", ArtifactRoundTripTests._limits.MaxSessionBytes), ArtifactRoundTripTests._limits);
        Assert.That(result.IntegrityFailure, Is.True);
    }

    [Test]
    public void NonSessionsAndBudgetViolationsThrow()
    {
        var store = new InMemorySessionStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteSession(store);

        var badMagic = new byte[bytes.Length];
        Array.Copy(bytes, badMagic, bytes.Length);
        badMagic[0] = 0x00;
        Assert.That(CodeOfThrow(() => SessionReader.Read(badMagic, ArtifactRoundTripTests._limits)), Is.EqualTo("BadMagic"));

        var badMajor = new byte[bytes.Length];
        Array.Copy(bytes, badMajor, bytes.Length);
        badMajor[4] = 0x63;
        Assert.That(CodeOfThrow(() => SessionReader.Read(badMajor, ArtifactRoundTripTests._limits)), Is.EqualTo("UnsupportedVersion"));

        var tinyBudget = new SessionReadLimits(maxSessionBytes: 8, maxRecordCount: 1024, maxRecordBytes: 1024, maxBlobBytes: 1024, maxStringLength: 1024);
        Assert.That(CodeOfThrow(() => SessionReader.Read(bytes, tinyBudget)), Is.EqualTo("OverBudget"));
    }

    private static string CodeOfThrow(Action action)
    {
        try
        {
            action();
        }
        catch (SessionFormatException exception)
        {
            return exception.Code;
        }

        Assert.Fail("Expected a SessionFormatException.");
        return string.Empty;
    }

    [Test]
    public void ScriptedFaultsSurfaceAsWriteAnswers()
    {
        var store = new InMemorySessionStore();
        var storage = store.Create("faulty");
        using var writer = new SessionWriter(storage);
        writer.WriteHeader("faulty", ArtifactRoundTripTests.InstanceId);
        store.ScriptedAnswers.Enqueue(WriteAnswer.Fault);

        var answer = writer.AppendCheckpoint(EvidenceCheckpoint.ExternalMutationBarrier(0, 0, 0, 1, "external-source", ImmutableArray<OperationId>.Empty));
        Assert.That(answer, Is.EqualTo(WriteAnswer.Fault));
        Assert.That(storage.IsDurable, Is.False, "the memory store is test-only by contract");
    }
}
