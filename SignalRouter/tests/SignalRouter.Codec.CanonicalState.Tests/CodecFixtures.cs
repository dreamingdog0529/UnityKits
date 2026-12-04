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
    internal const string InstanceId = "instance-1";

    internal const long Revision = 7;

    internal static ObservationBasis Basis(string view = "v", string domain = "d", string scope = "root", string? instanceId = null, long? revision = null) => new(instanceId ?? InstanceId, revision ?? Revision, view, domain, scope);

    internal static ObservationSnapshot Minimal(string view = "v", string domain = "d", string scope = "root", string? instanceId = null, long? revision = null) => new(Basis(view, domain, scope, instanceId, revision), ImmutableArray<ObservedNode>.Empty, ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);

    internal static ObservationSnapshot Representative(bool permuteInputOrder = false)
    {
        var attributes = new[] { new ObservedAttribute("label", FieldValue.Of("Save"), redacted: false), new ObservedAttribute("secret", default, redacted: true) };
        if (permuteInputOrder)
        {
            Array.Reverse(attributes);
        }

        var node = new ObservedNode("save", NodeRole.Button, "panel", ImmutableArray.CreateRange(attributes), ImmutableArray.CreateRange(new[] { new ObservedCapability(new CapabilityId("Invoke"), available: true) }), visibleChildCount: 2);
        var source = new ObservedSource("inventory", "inventory", ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(5L)) }), ImmutableArray.CreateRange(_source), omission: null);
        return new ObservationSnapshot(Basis("agent-standard", "agent-domain"), ImmutableArray.CreateRange(new[] { node }), ImmutableArray.CreateRange(new[] { source }), CoverageMap.From(new[] { new CoverageEntry(new FieldPath("nodes/cut"), CoverageReason.BudgetTruncated) }, maxEntries: 2, rootTruncated: true));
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
