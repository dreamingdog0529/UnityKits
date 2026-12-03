using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

internal static class AssertEx
{
    internal static TException Throws<TException>(Action action)
        where TException : Exception => Assert.Throws<TException>(action)!;
}

// ゴールデンベクターの期待値は書き写したリテラルだけにする。このお手伝いは入力を作るだけで、期待する出力を作らない
internal static class CodecFixtures
{
    private static readonly string[] _source = new[] { "secret" };
    internal static readonly RuntimeIncarnationId _incarnation = new("incarnation-1");

    internal static readonly SourceRevision _revision = new(7);

    internal static ObservationBasis Basis(string view = "v", string domain = "d", string scope = "root", RuntimeIncarnationId? incarnation = null, SourceRevision? revision = null) => new(incarnation ?? _incarnation, revision ?? _revision, new ViewContractRef(new ViewContractId(view), new ContractVersion(1, 0)), new SecurityDomainId(domain), scope);

    internal static ObservationMaterialization Minimal(string view = "v", string domain = "d", string scope = "root", RuntimeIncarnationId? incarnation = null, SourceRevision? revision = null) => new(Basis(view, domain, scope, incarnation, revision), ImmutableArray<MaterializedNode>.Empty, ImmutableArray<MaterializedSource>.Empty, CoverageMap.Full);

    internal static ObservationMaterialization Representative(bool permuteInputOrder = false)
    {
        var attributes = new[] { new MaterializedAttribute("label", FieldValue.Of("Save"), redacted: false), new MaterializedAttribute("secret", default, redacted: true) };
        if (permuteInputOrder)
        {
            Array.Reverse(attributes);
        }

        var node = new MaterializedNode(new AuthorKey("save"), NodeRole.Button, new AuthorKey("panel"), ImmutableArray.CreateRange(attributes), ImmutableArray.CreateRange(new[] { new MaterializedCapability(new CapabilityRef(new CapabilityId("Invoke"), new ContractVersion(1, 0)), available: true) }), visibleChildCount: 2);
        var source = new MaterializedSource(new StateSourceKey("inventory"), new StateSourceContractRef(new StateSourceContractId("inventory"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(5L)) }), ImmutableArray.CreateRange(_source), omission: null);
        return new ObservationMaterialization(Basis("agent-standard", "agent-domain"), ImmutableArray.CreateRange(new[] { node }), ImmutableArray.CreateRange(new[] { source }), CoverageMap.From(new[] { new CoverageEntry(new FieldPath("nodes/cut"), CoverageReason.BudgetTruncated) }, maxEntries: 2, rootTruncated: true));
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

    internal static string ToHex(byte[] bytes) => Convert.ToHexStringLower(bytes);
}
