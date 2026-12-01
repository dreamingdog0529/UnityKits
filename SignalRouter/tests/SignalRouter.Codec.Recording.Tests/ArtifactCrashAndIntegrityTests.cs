using System;
using NUnit.Framework;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;

namespace SignalRouter.Codec.Recording.Tests;

public sealed class ArtifactCrashAndIntegrityTests
{
    [Test]
    public void TheWriterEmitsStandardCrc32C()
    {
        // 独立したビット単位の実装そのものも、標準のチェックベクターに固定してあります
        // （"123456789" → 0xE3069283）…
        Assert.That(
            IndependentCrc32C(System.Text.Encoding.ASCII.GetBytes("123456789")),
            Is.EqualTo(0xE3069283u)
        );

        // …そして、ライターが出した CRC の項目は、本物の記録の kind ‖ length ‖ payload に
        // 対して、それと一致しないといけません。
        var store = new MemoryArtifactStore();
        using (var writer = new ArtifactWriter(store.Create("crc")))
        {
            writer.WriteHeader("crc", ArtifactRoundTripTests._incarnation);
            writer.AppendCut(
                new ExternalMutationBarrier(
                    new EvidenceSequence(0),
                    new EvidenceSequence(0),
                    new EvidenceSequence(0),
                    new SourceRevision(1),
                    "external-source",
                    ValueArray<RequestId>.Empty
                )
            );
        }

        var bytes = store.ReadAll("crc", ArtifactRoundTripTests._limits.MaxArtifactBytes);
        // 記録の領域です。ヘッダーのあと全部で、記録は 4 バイトの CRC とコミットバイトで
        // 終わります。
        var recordStart = FindRecordStart(bytes);
        var crcOffset = bytes.Length - 5;
        var emitted =
            ((uint)bytes[crcOffset] << 24)
            | ((uint)bytes[crcOffset + 1] << 16)
            | ((uint)bytes[crcOffset + 2] << 8)
            | bytes[crcOffset + 3];
        var covered = new byte[crcOffset - recordStart];
        Array.Copy(bytes, recordStart, covered, 0, covered.Length);
        Assert.That(emitted, Is.EqualTo(IndependentCrc32C(covered)));
        Assert.That(bytes[^1], Is.EqualTo(RecordingSchema.CommitByte));
    }

    private static int FindRecordStart(byte[] artifact)
    {
        // ヘッダーは magic(4) + varuint の major + varuint の minor + フレームされた文字列です。
        // 最初の記録は EvidenceCut の種別バイト（0x01）で始まります。バージョンのあとの2つの
        // フレームされた文字列をパースして、その場所を見つけます。
        var position = 4;
        position++; // major です（このテストでは1バイトの varuint です）
        position++; // minor です
        for (var i = 0; i < 2; i++)
        {
            var length = artifact[position]; // このテストでは id は 128 未満です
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
        var store = new MemoryArtifactStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteArtifact(store);
        var intact = ArtifactReader.Read(bytes, ArtifactRoundTripTests._limits);
        Assert.That(intact.Cuts.Count, Is.EqualTo(5));

        // 最後の記録がどこから始まるかを見つけます。だんだん長い前半部分を読んでいくと、
        // カットの件数が 5 になるのは、全部の長さのときだけです。
        for (var length = bytes.Length - 1; length > 0; length--)
        {
            var truncatedBytes = new byte[length];
            Array.Copy(bytes, truncatedBytes, length);
            ArtifactReadResult result;
            try
            {
                result = ArtifactReader.Read(truncatedBytes, ArtifactRoundTripTests._limits);
            }
            catch (RecordingFormatException)
            {
                // 例外になってよいのは、ヘッダー自体の中での切り捨てだけです。そのような入力は、
                // そもそもアーティファクトではありません。
                Assert.That(length, Is.LessThan(32), "record-region truncation must not throw");
                continue;
            }

            // 記録の境界にちょうど落ちた切り捨ては、設計としてフレーミングからは見えません。
            // 代わりに分類がそれを捉えます。アーティファクトは、検出できる形でちぎれているか、
            // 検出できる形で Completed ではないかのどちらかです。
            Assert.That(result.Cuts.Count, Is.LessThanOrEqualTo(5));
            if (!result.TruncatedTail)
            {
                Assert.That(
                    EvidenceSemantics.ClassifyArtifact(result.Facts).Outcome.Kind,
                    Is.Not.EqualTo(RecordingOutcomeKind.Completed),
                    $"length {length} lost bytes silently"
                );
            }
        }
    }

    [Test]
    public void ACorruptedByteReadsAsTornNeverAsEvidence()
    {
        var store = new MemoryArtifactStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteArtifact(store);

        // 最後の記録のペイロード領域の中の1バイトを反転させます。
        var corrupted = new byte[bytes.Length];
        Array.Copy(bytes, corrupted, bytes.Length);
        corrupted[bytes.Length - 10] ^= 0xFF;

        var result = ArtifactReader.Read(corrupted, ArtifactRoundTripTests._limits);
        Assert.That(result.TruncatedTail, Is.True, "a CRC mismatch reads as a torn record");
        Assert.That(result.Cuts.Count, Is.LessThan(5));
    }

    [Test]
    public void ABlobDigestMismatchDegradesToIntegrityFailure()
    {
        var store = new MemoryArtifactStore();
        using (var writer = new ArtifactWriter(store.Create("bad-blob")))
        {
            writer.WriteHeader("bad-blob", ArtifactRoundTripTests._incarnation);
            // ダイジェストがペイロードと合わない ContentId のケースです。
            var lyingId = new ContentId("sha256", 1, DigestValue.From(new byte[32]));
            writer.AppendBlob(lyingId, new byte[] { 1, 2, 3 });
        }

        var result = ArtifactReader.Read(
            store.ReadAll("bad-blob", ArtifactRoundTripTests._limits.MaxArtifactBytes),
            ArtifactRoundTripTests._limits
        );
        Assert.That(result.IntegrityFailure, Is.True);
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(result.Facts).Outcome.Kind,
            Is.Not.EqualTo(RecordingOutcomeKind.Completed)
        );
    }

    [Test]
    public void AnEvidenceSequenceGapDegradesToIntegrityFailure()
    {
        var store = new MemoryArtifactStore();
        using (var writer = new ArtifactWriter(store.Create("gap")))
        {
            writer.WriteHeader("gap", ArtifactRoundTripTests._incarnation);
            writer.AppendCut(
                new ExternalMutationBarrier(
                    new EvidenceSequence(0),
                    new EvidenceSequence(0),
                    new EvidenceSequence(0),
                    new SourceRevision(1),
                    "external-source",
                    ValueArray<RequestId>.Empty
                )
            );
            writer.AppendCut(
                new ExternalMutationBarrier(
                    new EvidenceSequence(2), // ギャップです。1 が欠けています
                    new EvidenceSequence(0),
                    new EvidenceSequence(0),
                    new SourceRevision(2),
                    "external-source",
                    ValueArray<RequestId>.Empty
                )
            );
        }

        var result = ArtifactReader.Read(
            store.ReadAll("gap", ArtifactRoundTripTests._limits.MaxArtifactBytes),
            ArtifactRoundTripTests._limits
        );
        Assert.That(result.IntegrityFailure, Is.True);
    }

    [Test]
    public void NonArtifactsAndBudgetViolationsThrow()
    {
        var store = new MemoryArtifactStore();
        var (bytes, _, _) = ArtifactRoundTripTests.BuildCompleteArtifact(store);

        var badMagic = new byte[bytes.Length];
        Array.Copy(bytes, badMagic, bytes.Length);
        badMagic[0] = 0x00;
        Assert.That(
            CodeOfThrow(() => ArtifactReader.Read(badMagic, ArtifactRoundTripTests._limits)),
            Is.EqualTo("BadMagic")
        );

        var badMajor = new byte[bytes.Length];
        Array.Copy(bytes, badMajor, bytes.Length);
        badMajor[4] = 0x63; // varuint の major = 99 のケースです
        Assert.That(
            CodeOfThrow(() => ArtifactReader.Read(badMajor, ArtifactRoundTripTests._limits)),
            Is.EqualTo("UnsupportedVersion")
        );

        var tinyBudget = new ArtifactReadLimits(
            maxArtifactBytes: 8,
            maxRecordCount: 1024,
            maxRecordBytes: 1024,
            maxBlobBytes: 1024,
            maxStringLength: 1024
        );
        Assert.That(
            CodeOfThrow(() => ArtifactReader.Read(bytes, tinyBudget)),
            Is.EqualTo("OverBudget")
        );
    }

    private static string CodeOfThrow(Action action)
    {
        try
        {
            action();
        }
        catch (RecordingFormatException exception)
        {
            return exception.Code;
        }

        Assert.Fail("Expected a RecordingFormatException.");
        return string.Empty;
    }

    [Test]
    public void ScriptedFaultsSurfaceAsWriteAnswers()
    {
        var store = new MemoryArtifactStore();
        var storage = store.Create("faulty");
        using var writer = new ArtifactWriter(storage);
        writer.WriteHeader("faulty", ArtifactRoundTripTests._incarnation);
        store.ScriptedAnswers.Enqueue(WriteAnswer.Fault);

        var answer = writer.AppendCut(
            new ExternalMutationBarrier(
                new EvidenceSequence(0),
                new EvidenceSequence(0),
                new EvidenceSequence(0),
                new SourceRevision(1),
                "external-source",
                ValueArray<RequestId>.Empty
            )
        );
        Assert.That(answer, Is.EqualTo(WriteAnswer.Fault));
        Assert.That(storage.IsDurable, Is.False, "the memory store is test-only by contract");
    }
}
