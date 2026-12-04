using System;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Adapters.Tests;

internal static class SdkTestData
{
    internal const string InstanceId = "instance-1";

    internal const string Applied = "Applied";

    internal const string FrameCommitted = "FrameCommitted";

    internal static OperationId Operation(string id) => new(id);

    internal static NodeId Node(string id) => new(id);

    internal static CapabilityId Capability { get; } = new("Invoke");

    internal static CapabilityInvocation Invocation { get; } = new(Capability, TargetReference.ForKey("save"), Digest.Sha256(new byte[] { 1, 2, 3 }));

    internal static InvocationContext Context { get; } = new(new Principal(Principal.WellKnownKinds.AgentSession, "agent-1"), InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root());

    internal static CompletionEvidence Completion { get; } = new(Applied, CompletionEvidenceKind.Applied);
}

internal static class AssertEx
{
    internal static TException Throws<TException>(Action action)
        where TException : Exception => Assert.Throws<TException>(action)!;
}
