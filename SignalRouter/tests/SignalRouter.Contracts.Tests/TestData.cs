using System.Collections.Immutable;
using System.Text;

namespace UnityKits.SignalRouter.Tests;

internal static class TestData
{
    internal const string InstanceId = "instance-1";

    internal const string CompletionProfile = "Applied";

    internal const string RecordViewId = "record-view";

    internal const string RecordViewVersion = ContractGrammar.DefaultVersion;

    internal const string ComparisonProfileId = "strict-semantic";

    internal const string ComparisonProfileVersion = ContractGrammar.DefaultVersion;

    internal static Digest Content(string seed) => Digest.Sha256(Encoding.UTF8.GetBytes(seed));

    internal static OperationId Operation(string id) => new(id);

    internal static Digest SemanticDigest(string seed) => Digest.Sha256(Encoding.UTF8.GetBytes($"fp-{seed}"));

    internal static Digest ArgumentsDigest(string seed) => Digest.Sha256(Encoding.UTF8.GetBytes($"args-{seed}"));

    internal static CapabilityId Capability { get; } = new("Invoke");

    internal static RecordedPredicateDescriptor Predicate { get; } = new("std.exists");

    internal static NodeId Node(string id) => new(id);

    internal static ResolvedTarget KeyedTarget(string key, string node = "node-1") => new(Node(node), key);

    internal static InvocationContext Context(Causality? causality = null) => new(new Principal(Principal.WellKnownKinds.AgentSession, "agent-1"), InvocationContext.DefaultOrigin, Provenance.Automation, causality ?? Causality.Root());

    internal static CapabilityInvocation Invocation(string seed) => new(Capability, TargetReference.ForKey($"target-{seed}"), InvocationCanonicalizer.DigestOf(Recorded(seed)));

    internal static RecordedArguments Recorded(string seed) => new(ImmutableArray.CreateRange(new[] { RecordedArgument.OfValue("label", FieldValue.Of(seed)) }));

    internal static CompletionEvidence Completion() => new(CompletionProfile, CompletionEvidenceKind.Applied);

    internal static CancellationEvidence Cancellation(CancellationPhase phase) => phase == CancellationPhase.BeforeEffect ? new CancellationEvidence(1, 2, phase, "Honored", false, false) : new CancellationEvidence(1, 2, phase, "Honored", true, true);
}
