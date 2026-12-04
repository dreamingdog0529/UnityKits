using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Tests;

public sealed class ArtifactRoundTripTests
{
    private static readonly string[] _source2 = new[] { "nodes/save/attributes/label" };
    private static readonly string[] _source = new[] { "label", "value" };
    internal const string InstanceId = "incarnation-1";

    internal static readonly SessionReadLimits _limits = new(maxSessionBytes: 1024 * 1024, maxRecordCount: 1024, maxRecordBytes: 256 * 1024, maxBlobBytes: 128 * 1024, maxStringLength: 4096);

    private static Digest DigestOf(byte[] payload) => Digest.Sha256(payload);

    private static ReplayComparisonProfile Profile() => new(
        "strict",
        ContractGrammar.DefaultVersion,
        "record-standard",
        ContractGrammar.DefaultVersion,
        "root",
        "default-redaction",
        ReplayComparisonProfile.MatchByAuthorKey,
        ImmutableArray.CreateRange(new[] { new ComparedNodeRule("button", ImmutableArray.CreateRange(_source)) }),
        ImmutableArray<ComparedSourceRule>.Empty,
        ImmutableArray.CreateRange(new[] { new ItemKeyRule("nodes/list/items", "key") }),
        ImmutableArray.CreateRange(new[] { new CollectionRule("nodes/list/items", CollectionComparison.Set) }),
        ImmutableArray.CreateRange(new[] { new NormalizationRule("nodes/save/attributes/label", NormalizationRule.Identity) }),
        requireCompleteForScope: true,
        ImmutableArray.CreateRange(new[] { new ExtensionPolicy("ext-a", mandatory: false) }),
        ImmutableArray<string>.Empty
    );

    internal static (byte[] Bytes, byte[] BasePayload, byte[] AfterPayload) BuildCompleteSession(InMemorySessionStore store, string sessionId = "artifact-1")
    {
        var basePayload = new byte[] { 1, 2, 3, 4 };
        var beforePayload = new byte[] { 5, 6 };
        var afterPayload = new byte[] { 7, 8, 9 };
        var finalPayload = new byte[] { 10 };
        var baseId = DigestOf(basePayload);
        var beforeId = DigestOf(beforePayload);
        var afterId = DigestOf(afterPayload);
        var finalId = DigestOf(finalPayload);

        using var writer = new SessionWriter(store.Create(sessionId));
        Assert.That(writer.WriteHeader(sessionId, InstanceId), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendProfile(Profile()), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendBlob(baseId, basePayload), Is.EqualTo(WriteAnswer.Committed));

        var capability = new CapabilityId("Invoke");
        var secretDigest = Digest.FromHex("ab12cd");
        var recorded = new RecordedArguments(ImmutableArray.CreateRange(new[] { RecordedArgument.OfSecret("token", new SecretReference("6:Invoke@1.0/5:token"), secretDigest), RecordedArgument.OfValue("value", FieldValue.Of("x")) }));
        var digest = InvocationCanonicalizer.DigestOf(recorded);

        Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.RecordingOpened(0, "strict", ContractGrammar.DefaultVersion, "record-standard", ContractGrammar.DefaultVersion, "default-redaction", ImmutableArray.CreateRange(new[] { new CompletionBinding(capability, "Applied") }), ImmutableArray.CreateRange(new[] { new StateSourceBinding("inventory", "inventory") }), ImmutableArray.CreateRange(new[] { new RecordedPredicateDescriptor("labelExists") }), InstanceId, baseId)), Is.EqualTo(WriteAnswer.Committed));

        Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.Admitted(1, new OperationId("r-1"), 1, Digest.FromHex("010203"), new CapabilityInvocation(capability, TargetReference.ForKey("save"), digest), recorded, new ResolvedTarget(new NodeId("node-7"), "save"), new InvocationContext(new Principal(Principal.WellKnownKinds.AgentSession, "agent-1"), InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()))), Is.EqualTo(WriteAnswer.Committed));

        Assert.That(writer.AppendBlob(beforeId, beforePayload), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.Dispatched(2, new OperationId("r-1"), 1, 3, beforeId, reusedCheckpointBlob: false)), Is.EqualTo(WriteAnswer.Committed));

        Assert.That(writer.AppendBlob(afterId, afterPayload), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.Terminal(3, new OperationId("r-1"), 1, InteractionOutcome.Succeeded, sideEffectDispatched: true, afterId, rejectionReason: null, faultCode: null, new CompletionEvidence("Applied", CompletionEvidenceKind.Applied), postcondition: null, cancellation: null, ImmutableArray<PendingContinuation>.Empty)), Is.EqualTo(WriteAnswer.Committed));

        Assert.That(writer.AppendBlob(finalId, finalPayload), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.RecordingClosed(4, RecordingCloseReason.Completed, declaredEventCount: 5, finalId, ImmutableArray.CreateRange(new[] { baseId, beforeId, afterId, finalId }))), Is.EqualTo(WriteAnswer.Committed));

        return (store.ReadAll(sessionId, _limits.MaxSessionBytes), basePayload, afterPayload);
    }

    [Test]
    public void ACompleteSessionRoundTripsAndClassifiesCompleted()
    {
        var store = new InMemorySessionStore();
        var (bytes, basePayload, _) = BuildCompleteSession(store);

        var result = SessionReader.Read(bytes, _limits);

        Assert.That(result.SessionId, Is.EqualTo("artifact-1"));
        Assert.That(result.InstanceId, Is.EqualTo(InstanceId));
        Assert.That(result.TruncatedTail, Is.False);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Checkpoints.Length, Is.EqualTo(5));
        Assert.That(result.Profile, Is.Not.Null);
        Assert.That(result.Profile!.ProfileId, Is.EqualTo("strict"));
        Assert.That(result.TryGetBlob(DigestOf(basePayload), out var blob), Is.True);
        Assert.That(blob, Is.EqualTo(basePayload));

        var classification = EvidenceRules.ClassifySession(result.Facts);
        Assert.That(classification.Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed), "a well-formed E1..E7 stream classifies Completed through the reader's facts");
    }

    [Test]
    public void EveryCheckpointKindSurvivesTheRoundTripByValue()
    {
        var store = new InMemorySessionStore();
        var (bytes, _, _) = BuildCompleteSession(store);
        var first = SessionReader.Read(bytes, _limits);

        var second = new InMemorySessionStore();
        using (var writer = new SessionWriter(second.Create("copy")))
        {
            writer.WriteHeader("copy", InstanceId);
            for (var i = 0; i < first.Checkpoints.Length; i++)
            {
                Assert.That(writer.AppendCheckpoint(first.Checkpoints[i]), Is.EqualTo(WriteAnswer.Committed));
            }
        }

        var reread = SessionReader.Read(second.ReadAll("copy", _limits.MaxSessionBytes), _limits);
        Assert.That(reread.Checkpoints.Length, Is.EqualTo(first.Checkpoints.Length));
        for (var i = 0; i < first.Checkpoints.Length; i++)
        {
            Assert.That(reread.Checkpoints[i].Kind, Is.EqualTo(first.Checkpoints[i].Kind));
            Assert.That(reread.Checkpoints[i].Sequence, Is.EqualTo(first.Checkpoints[i].Sequence));
        }

        var admission = reread.Checkpoints[1];
        Assert.That(admission.Arguments.Fields[0].IsSecret, Is.True);
        Assert.That(admission.Arguments.Fields[0].Secret.Value, Is.EqualTo("6:Invoke@1.0/5:token"));
        Assert.That(InvocationCanonicalizer.DigestOf(admission.Arguments), Is.EqualTo(admission.Invocation.ArgumentDigest));
    }

    [Test]
    public void TheRemainingCheckpointKindsRoundTrip()
    {
        var store = new InMemorySessionStore();
        using var writer = new SessionWriter(store.Create("checkpoints"));
        writer.WriteHeader("checkpoints", InstanceId);
        var witness = DigestOf(new byte[] { 42 });
        writer.AppendBlob(witness, new byte[] { 42 });

        writer.AppendCheckpoint(EvidenceCheckpoint.ExternalMutationBarrier(0, 0, 0, 9, "external-source", ImmutableArray.CreateRange(new[] { new OperationId("r-9") })));
        writer.AppendCheckpoint(EvidenceCheckpoint.PredicateArmed(1, new OperationId("w-1"), new RecordedPredicateDescriptor("labelExists"), Digest.FromHex("aa11"), Digest.FromHex("bb22"), "record-standard", ContractGrammar.DefaultVersion, "root", Causality.OfContinuation(new ContinuationLink(new OperationId("r-1"), 0, Digest.FromHex("cc33"))), 1));
        writer.AppendCheckpoint(EvidenceCheckpoint.PredicateResolved(2, new OperationId("w-1"), PredicateResolution.Satisfied, witness, 2));
        writer.AppendCheckpoint(EvidenceCheckpoint.AssertionEvaluated(3, InstanceId, 9, "record-standard", ContractGrammar.DefaultVersion, stateSourceTableVersion: 1, "root", "record-domain", witness, completeForScope: true, new RecordedPredicateDescriptor("labelExists"), Digest.FromHex("aa11"), ImmutableArray.CreateRange(new[] { new ClauseEvaluation("c0", "Saved", "Saved") }), PredicateEvaluationOutcome.Satisfied, ImmutableArray.CreateRange(_source2)));

        var result = SessionReader.Read(store.ReadAll("checkpoints", _limits.MaxSessionBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Checkpoints.Length, Is.EqualTo(4));
        var armed = result.Checkpoints[1];
        Assert.That(armed.ObservationScope, Is.EqualTo("root"));
        Assert.That(armed.Causality.Kind, Is.EqualTo(CausalityKind.Continuation));
        var assertion = result.Checkpoints[3];
        Assert.That(assertion.PredicateOutcome.Kind, Is.EqualTo(PredicateEvaluationKind.Satisfied));
        Assert.That(assertion.Clauses[0].Expected, Is.EqualTo("Saved"));
    }
}
