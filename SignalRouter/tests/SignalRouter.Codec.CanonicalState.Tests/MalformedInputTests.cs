using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SignalRouter.Contracts;

namespace SignalRouter.Codec.CanonicalState.Tests;

public sealed class MalformedInputTests
{
    private static readonly CanonicalStateCodec _codec = new();

    private static byte[] Golden() => _codec.Encode(CodecFixtures.Representative()).CopyPayload();

    private static CanonicalStateFormatException DecodeFails(byte[] payload) =>
        AssertEx.Throws<CanonicalStateFormatException>(() =>
            _codec.Decode(payload, CodecFixtures._incarnation, CodecFixtures._revision)
        );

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
        Assert.That(
            DecodeFails(wrongVersion).Code,
            Is.EqualTo("UnsupportedVersion"),
            "readers reject an unsupported version rather than guess"
        );
    }

    [Test]
    public void VarintsMustBeMinimalBoundedAndTerminated()
    {
        // オフセット4のバージョンの varuint を、1 の最小でない2バイト形に書き換えたものです。
        var nonMinimal = Splice(Golden(), 4, 1, new byte[] { 0x81, 0x00 });
        Assert.That(DecodeFails(nonMinimal).Code, Is.EqualTo("NonMinimalVarint"));

        // 6バイトの varint です。継続のグループが5つあって、あふれの答えになります。
        var tooLong = Splice(Golden(), 4, 1, new byte[] { 0x81, 0x81, 0x81, 0x81, 0x81, 0x01 });
        Assert.That(DecodeFails(tooLong).Code, Is.EqualTo("VarintOverflow"));

        // int.MaxValue + 1（2^31）= 0x80 0x80 0x80 0x80 0x08 です。
        var overflow = Splice(Golden(), 4, 1, new byte[] { 0x80, 0x80, 0x80, 0x80, 0x08 });
        Assert.That(DecodeFails(overflow).Code, Is.EqualTo("VarintOverflow"));

        // 継続ビットがペイロードの終わりを越えて続く varint です。
        Assert.That(
            DecodeFails(new byte[] { 0x53, 0x52, 0x43, 0x53, 0x81 }).Code,
            Is.EqualTo("Truncated")
        );
    }

    [Test]
    public void VaruintBoundaryValuesRoundTripInsideStrings()
    {
        // 127/128 は、識別子を通して 1→2 バイトの LEB128 の境界を試します（上限は 1024）。
        // 16383/16384 は、自由形式の項目の値を通して 2→3 バイトを試します。
        foreach (var length in new[] { 127, 128 })
        {
            var materialization = new ObservationMaterialization(
                CodecFixtures.Basis(scope: new string('x', length)),
                ValueArray<MaterializedNode>.Empty,
                ValueArray<MaterializedSource>.Empty,
                CompletenessMap.Complete
            );
            var decoded = _codec.Decode(
                _codec.Encode(materialization).CopyPayload(),
                CodecFixtures._incarnation,
                CodecFixtures._revision
            );
            Assert.That(decoded.Basis.Scope.Length, Is.EqualTo(length));
        }

        foreach (var length in new[] { 16383, 16384 })
        {
            var materialization = new ObservationMaterialization(
                CodecFixtures.Basis(),
                ValueArray<MaterializedNode>.Empty,
                ValueArray<MaterializedSource>.From(
                    new[]
                    {
                        new MaterializedSource(
                            new StateSourceKey("s"),
                            new StateSourceContractRef(
                                new StateSourceContractId("s"),
                                new ContractVersion(1, 0)
                            ),
                            ValueArray<NamedField>.From(
                                new[]
                                {
                                    new NamedField("v", FieldValue.Of(new string('x', length))),
                                }
                            ),
                            ValueArray<string>.Empty,
                            omission: null
                        ),
                    }
                ),
                CompletenessMap.Complete
            );
            var decoded = _codec.Decode(
                _codec.Encode(materialization).CopyPayload(),
                CodecFixtures._incarnation,
                CodecFixtures._revision
            );
            Assert.That(decoded.Sources[0].Fields[0].Value.AsString.Length, Is.EqualTo(length));
        }
    }

    [Test]
    public void AHostileCountCannotForceAnOversizedAllocation()
    {
        // ベクター1のペイロードで、ノードの件数を 2^30 に書き換えたものです。残りのバイトに
        // 対する事前チェックが、割り当ての前に拒否しないといけません。
        var minimal = _codec.Encode(CodecFixtures.Minimal()).CopyPayload();
        var nodeCountOffset = minimal.Length - 4;
        var bombed = Splice(
            minimal,
            nodeCountOffset,
            1,
            new byte[] { 0x80, 0x80, 0x80, 0x80, 0x04 }
        );
        Assert.That(DecodeFails(bombed).Code, Is.EqualTo("Truncated"));
    }

    [Test]
    public void StrictUtf8RejectsEveryLossyForm()
    {
        // 最小のペイロードのドメイン文字列 "d"（長さ1）は、オフセット 9..10 にあります。
        byte[] WithDomainBytes(params byte[] raw)
        {
            var minimal = _codec.Encode(CodecFixtures.Minimal()).CopyPayload();
            var replacement = new byte[1 + raw.Length];
            replacement[0] = (byte)raw.Length;
            Array.Copy(raw, 0, replacement, 1, raw.Length);
            return Splice(minimal, 9, 2, replacement);
        }

        Assert.That(
            DecodeFails(WithDomainBytes(0xC1, 0x81)).Code,
            Is.EqualTo("InvalidUtf8"),
            "overlong encoding"
        );
        Assert.That(
            DecodeFails(WithDomainBytes(0x80)).Code,
            Is.EqualTo("InvalidUtf8"),
            "stray continuation byte"
        );
        Assert.That(
            DecodeFails(WithDomainBytes(0xED, 0xA0, 0x80)).Code,
            Is.EqualTo("InvalidUtf8"),
            "CESU-style encoded surrogate"
        );
        Assert.That(
            DecodeFails(WithDomainBytes(0xF4, 0x90, 0x80, 0x80)).Code,
            Is.EqualTo("InvalidUtf8"),
            "scalar above U+10FFFF"
        );
        Assert.That(
            DecodeFails(WithDomainBytes(0xE3, 0x81)).Code,
            Is.EqualTo("InvalidUtf8").Or.EqualTo("Truncated"),
            "truncated multi-byte sequence"
        );
        Assert.That(DecodeFails(WithDomainBytes(0xFF)).Code, Is.EqualTo("InvalidUtf8"));
    }

    [Test]
    public void DiscriminatorBytesRejectEveryForeignValue()
    {
        var payload = Golden();
        var codes = new HashSet<string>
        {
            "InvalidBoolean",
            "InvalidOption",
            "UnknownValueTag",
            "BadMagic",
            "UnsupportedVersion",
            "NonMinimalVarint",
            "VarintOverflow",
            "Truncated",
            "InvalidUtf8",
            "UnknownReasonCode",
            "NonCanonical",
            "InvalidStructure",
            "NaNFloat",
            "TrailingBytes",
        };

        // 総当たりです。どの1バイトを 0xF6 に変えても、構造化されたコードで失敗するか、自由な
        // 64ビット値の領域の中に落ちたときは、別の、けれど正規なペイロードとしてデコードされます
        // （エンコードし直すと、その変えたものとバイト単位で同じです）。部分的な答えや、生の
        // フレームワーク例外にはなりません。（0xF6 は不正な UTF-8 の先頭で、不正な
        // bool／option／tag で、varint の継続バイトでもあるので、どの判別の位置も乱します。）
        //
        //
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
                var decoded = _codec.Decode(
                    mutated,
                    CodecFixtures._incarnation,
                    CodecFixtures._revision
                );
                Assert.That(
                    _codec.Encode(decoded).CopyPayload(),
                    Is.EqualTo(mutated),
                    $"offset {offset}: a successful decode must mean the mutation is itself canonical"
                );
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
        // 代表のベクターの Integer の値タグ（0x02）のあとに、値のバイトが8つ続きます。そのタグを
        // Float（0x04）に書き換えて、ペイロードを NaN にしたものです。
        var payload = Golden();
        var tagOffset = FindSequence(
            payload,
            new byte[] { 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x05 }
        );
        foreach (
            var nan in new[]
            {
                new byte[] { 0x7F, 0xF8, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01 },
                new byte[] { 0xFF, 0xF8, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 },
            }
        )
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
        // 完全性の領域の重複です。代表のペイロードの1つのエントリを倍にして、2つのエントリを手で
        // エンコードします。コンストラクタの層での重複は InvalidStructure です。
        //
        var payload = Golden();
        var entry = new byte[]
        {
            0x09,
            0x6E,
            0x6F,
            0x64,
            0x65,
            0x73,
            0x2F,
            0x63,
            0x75,
            0x74,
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
        var entryOffset = FindSequence(payload, entry);
        var duplicated = new List<byte>(payload);
        duplicated[entryOffset - 1] = 0x02; // 完全性の件数を 1 → 2 にします
        duplicated.InsertRange(entryOffset + entry.Length, entry);
        Assert.That(DecodeFails(duplicated.ToArray()).Code, Is.EqualTo("InvalidStructure"));

        // 順番が違う（けれど重複はない）ペアは NonCanonical です。構造のパースは通り、コンストラクタ
        // の並び替えで順番が直って、エンコードし直した比較で、そのペイロードが正規でないと
        // 報告されます。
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

        // 存在していて、かつ伏せ字化されている項目は、Contracts の層での矛盾です。
        // InvalidStructure になります。代表のソースの伏せ字化された名前 "secret" を、存在する
        // 項目とぶつかるように "count" に書き換えます（長さは同じです）。
        //
        var collided = Golden();
        var redactedName = new byte[] { 0x06, 0x73, 0x65, 0x63, 0x72, 0x65, 0x74 };
        var redactedOffset = LastSequence(collided, redactedName);
        var count = new byte[] { 0x05, 0x63, 0x6F, 0x75, 0x6E, 0x74 };
        var replaced = Splice(collided, redactedOffset, redactedName.Length, count);
        Assert.That(DecodeFails(replaced).Code, Is.EqualTo("InvalidStructure"));
    }

    [Test]
    public void UnknownReasonCodesAreRejected()
    {
        var payload = Golden();
        // "BudgetTruncated"（長さ 0x0F）を、同じ長さの未知のコードに変えたものです。
        var reason = new byte[]
        {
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
