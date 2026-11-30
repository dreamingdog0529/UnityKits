using System;
using NUnit.Framework;
using SignalRouter.Contracts;

namespace SignalRouter.Codec.CanonicalState.Tests;

internal static class AssertEx
{
    internal static TException Throws<TException>(Action action)
        where TException : Exception => Assert.Throws<TException>(action)!;
}

/// <summary>
/// コーデックのスイートで共有する、組み立てのお手伝いです。ゴールデンベクターの期待値
/// そのものは、GoldenVectors.md から書き写したリテラルとしてだけ置いてあります。この
/// お手伝いは入力を作るもので、期待する出力を作ったりはしません。
/// </summary>
internal static class CodecFixtures
{
    internal static readonly RuntimeIncarnationId Incarnation = new("incarnation-1");

    internal static readonly SourceRevision Revision = new(7);

    internal static ObservationBasis Basis(
        string view = "v",
        string domain = "d",
        string scope = "root",
        RuntimeIncarnationId? incarnation = null,
        SourceRevision? revision = null
    ) =>
        new(
            incarnation ?? Incarnation,
            revision ?? Revision,
            new ViewContractRef(new ViewContractId(view), new ContractVersion(1, 0)),
            new SecurityDomainId(domain),
            scope
        );

    internal static ObservationMaterialization Minimal(
        string view = "v",
        string domain = "d",
        string scope = "root",
        RuntimeIncarnationId? incarnation = null,
        SourceRevision? revision = null
    ) =>
        new(
            Basis(view, domain, scope, incarnation, revision),
            ValueArray<MaterializedNode>.Empty,
            ValueArray<MaterializedSource>.Empty,
            CompletenessMap.Complete
        );

    internal static ObservationMaterialization Representative(bool permuteInputOrder = false)
    {
        var attributes = new[]
        {
            new MaterializedAttribute("label", FieldValue.Of("Save"), redacted: false),
            new MaterializedAttribute("secret", default, redacted: true),
        };
        if (permuteInputOrder)
        {
            Array.Reverse(attributes);
        }

        var node = new MaterializedNode(
            new AuthorKey("save"),
            NodeRole.Button,
            new AuthorKey("panel"),
            ValueArray<MaterializedAttribute>.From(attributes),
            ValueArray<MaterializedCapability>.From(
                new[]
                {
                    new MaterializedCapability(
                        new CapabilityContractRef(
                            new CapabilityContractId("Invoke"),
                            new ContractVersion(1, 0)
                        ),
                        available: true
                    ),
                }
            ),
            visibleChildCount: 2
        );
        var source = new MaterializedSource(
            new StateSourceKey("inventory"),
            new StateSourceContractRef(
                new StateSourceContractId("inventory"),
                new ContractVersion(1, 0)
            ),
            ValueArray<NamedField>.From(new[] { new NamedField("count", FieldValue.Of(5L)) }),
            ValueArray<string>.From(new[] { "secret" }),
            omission: null
        );
        return new ObservationMaterialization(
            Basis("agent-standard", "agent-domain"),
            ValueArray<MaterializedNode>.From(new[] { node }),
            ValueArray<MaterializedSource>.From(new[] { source }),
            CompletenessMap.From(
                new[]
                {
                    new CompletenessEntry(
                        new FieldPath("nodes/cut"),
                        CompletenessReason.BudgetTruncated
                    ),
                },
                maxEntries: 2,
                rootTruncated: true
            )
        );
    }

    internal static byte[] FromHex(string hex)
    {
        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        }

        return bytes;
    }

    internal static string ToHex(byte[] bytes) =>
        BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
}
