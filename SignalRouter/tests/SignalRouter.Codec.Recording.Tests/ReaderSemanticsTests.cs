using System;
using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Tests;

public sealed class ReaderSemanticsTests
{
    private static SessionWriter Open(InMemorySessionStore store, string id)
    {
        var writer = new SessionWriter(store.Create(id));
        writer.WriteHeader(id, ArtifactRoundTripTests.InstanceId);
        return writer;
    }

    private static EvidenceCheckpoint Barrier(long sequence) => EvidenceCheckpoint.ExternalMutationBarrier(sequence, 0, 0, 1, "external-source", ImmutableArray<OperationId>.Empty);

    private static EvidenceCheckpoint DispatchedReferencing(long sequence, Digest blob) => EvidenceCheckpoint.Dispatched(sequence, new OperationId("r-1"), 1, 1, blob, reusedCheckpointBlob: false);

    [Test]
    public void ACheckpointReferencingAnAbsentBlobDegrades()
    {
        var store = new InMemorySessionStore();
        using (var writer = Open(store, "no-blob"))
        {
            writer.AppendCheckpoint(DispatchedReferencing(0, Digest.From(new byte[32])));
        }

        var result = SessionReader.Read(store.ReadAll("no-blob", ArtifactRoundTripTests._limits.MaxSessionBytes), ArtifactRoundTripTests._limits);
        Assert.That(result.IntegrityFailure, Is.True);
        Assert.That(result.IntegrityDetail, Does.Contain("does not carry"));
    }

    [Test]
    public void BlobWithUnverifiableAlgorithmIsNotTrusted()
    {
        var foreignId = Digest.From(new byte[32], "sha512");
        var store = new InMemorySessionStore();
        using (var writer = Open(store, "foreign-blob"))
        {
            writer.AppendBlob(foreignId, new byte[] { 1, 2, 3 });
            writer.AppendCheckpoint(DispatchedReferencing(0, foreignId));
        }

        var result = SessionReader.Read(store.ReadAll("foreign-blob", ArtifactRoundTripTests._limits.MaxSessionBytes), ArtifactRoundTripTests._limits);
        Assert.That(result.TryGetBlob(foreignId, out _), Is.False, "a blob whose algorithm this reader cannot verify is never handed out as trustworthy");
        Assert.That(result.IntegrityFailure, Is.True);
    }

    [Test]
    public void AnOpenedSessionWithoutAProfileDegrades()
    {
        var store = new InMemorySessionStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteSession(store, "with-profile");
        var intact = SessionReader.Read(bytes, ArtifactRoundTripTests._limits);
        Assert.That(intact.IntegrityFailure, Is.False);

        var bare = new InMemorySessionStore();
        using (var writer = Open(bare, "no-profile"))
        {
            foreach (var checkpoint in intact.Checkpoints)
            {
                foreach (var digest in EvidenceRules.ReferencedDigests(checkpoint))
                {
                    if (intact.TryGetBlob(digest, out var blob))
                    {
                        writer.AppendBlob(digest, blob);
                    }
                }

                writer.AppendCheckpoint(checkpoint);
            }
        }

        var result = SessionReader.Read(bare.ReadAll("no-profile", ArtifactRoundTripTests._limits.MaxSessionBytes), ArtifactRoundTripTests._limits);
        Assert.That(result.IntegrityFailure, Is.True);
    }

    [Test]
    public void AMismatchedOrDuplicatedOrLateProfileDegrades()
    {
        var store = new InMemorySessionStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteSession(store, "src");
        var intact = SessionReader.Read(bytes, ArtifactRoundTripTests._limits);
        var opened = intact.Checkpoints[0];

        var late = new InMemorySessionStore();
        using (var writer = Open(late, "late"))
        {
            intact.TryGetBlob(opened.BaseSnapshotDigest, out var baseBlob);
            writer.AppendBlob(opened.BaseSnapshotDigest, baseBlob);
            writer.AppendCheckpoint(opened);
            writer.AppendProfile(intact.Profile!);
        }

        Assert.That(SessionReader.Read(late.ReadAll("late", ArtifactRoundTripTests._limits.MaxSessionBytes), ArtifactRoundTripTests._limits).IntegrityFailure, Is.True, "a profile after E1 violates the pre-E1 rule");

        var duplicated = new InMemorySessionStore();
        using (var writer = Open(duplicated, "dup"))
        {
            writer.AppendProfile(intact.Profile!);
            writer.AppendProfile(intact.Profile!);
        }

        Assert.That(SessionReader.Read(duplicated.ReadAll("dup", ArtifactRoundTripTests._limits.MaxSessionBytes), ArtifactRoundTripTests._limits).IntegrityFailure, Is.True);
    }

    [Test]
    public void AnOverBudgetCommittedRecordThrowsNotTruncates()
    {
        var store = new InMemorySessionStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteSession(store, "big");
        var tightRecords = new SessionReadLimits(maxSessionBytes: 1024 * 1024, maxRecordCount: 1024, maxRecordBytes: 8, maxBlobBytes: 1024, maxStringLength: 4096);

        Assert.That(CodeOfThrow(() => SessionReader.Read(bytes, tightRecords)), Is.EqualTo("OverBudget"));
    }

    [Test]
    public void AnOversizedStringIsABudgetViolation()
    {
        var store = new InMemorySessionStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteSession(store, "strings");
        var tightStrings = new SessionReadLimits(maxSessionBytes: 1024 * 1024, maxRecordCount: 1024, maxRecordBytes: 256 * 1024, maxBlobBytes: 128 * 1024, maxStringLength: 3);

        Assert.That(CodeOfThrow(() => SessionReader.Read(bytes, tightStrings)), Is.EqualTo("OverBudget"));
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
    public void AMalformedCommittedRecordTruncatesAndIsExcluded()
    {
        var store = new InMemorySessionStore();
        using (var writer = Open(store, "clean"))
        {
            writer.AppendCheckpoint(Barrier(0));
        }

        var clean = store.ReadAll("clean", ArtifactRoundTripTests._limits.MaxSessionBytes);
        var headerLength = HeaderLength(clean);
        var record = clean.Skip(headerLength).ToArray();
        var kind = record[0];
        var payloadLength = record[1];
        var payload = record.Skip(2).Take(payloadLength).ToArray();

        var extended = payload.Concat(new byte[] { 0x00 }).ToArray();
        var framed = new byte[1 + 1 + extended.Length + 5];
        framed[0] = kind;
        framed[1] = (byte)extended.Length;
        extended.CopyTo(framed, 2);
        var crc = TestCrc(framed.Take(2 + extended.Length).ToArray());
        framed[2 + extended.Length] = (byte)(crc >> 24);
        framed[3 + extended.Length] = (byte)(crc >> 16);
        framed[4 + extended.Length] = (byte)(crc >> 8);
        framed[5 + extended.Length] = (byte)crc;
        framed[6 + extended.Length] = RecordingSchema.CommitByte;

        var hostile = clean.Take(headerLength).Concat(framed).ToArray();
        var result = SessionReader.Read(hostile, ArtifactRoundTripTests._limits);

        Assert.That(result.Checkpoints.Length, Is.Zero, "an invalid record is never evidence");
        Assert.That(result.TruncatedTail, Is.True, "the first invalid record truncates");
        Assert.That(result.IntegrityFailure, Is.True);
    }

    [Test]
    public void TheSharedSourceNamespaceExposesNoPublicTypes()
    {
        foreach (var assembly in new[] { typeof(SessionReader).Assembly, typeof(DeterministicStateCodec).Assembly })
        {
            var leaked = assembly.GetExportedTypes().Where(type => type.Namespace == "UnityKits.SignalRouter.Codec.Shared").Select(type => type.FullName).ToArray();
            Assert.That(leaked, Is.Empty, assembly.GetName().Name);
        }
    }

    private static int HeaderLength(byte[] session)
    {
        var position = 4 + 1 + 1;
        for (var i = 0; i < 2; i++)
        {
            var length = session[position];
            position += 1 + length;
        }

        return position;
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
