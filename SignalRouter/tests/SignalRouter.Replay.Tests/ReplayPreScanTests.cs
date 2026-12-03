using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Replay.Tests;

public sealed class ReplayPreScanTests
{
    private sealed class ResolvingEverything : ISecretReferenceResolver
    {
        public bool CanResolve(SecretReference reference) => true;

        public bool TryResolve(SecretReference reference, ArgumentDigest expectedDigest, out FieldValue value)
        {
            value = FieldValue.Of("resolved");
            return true;
        }
    }

    private static ReplayTrustOptions Trusted() => new(ArtifactProvenance.Trusted);

    private static ReplayAllowlist AllowlistFor(byte[] artifact)
    {
        var reading = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits);
        var opened = (EvidenceCut)reading.Cuts[0];
        return new ReplayAllowlist(opened.CompletionBindings, opened.StateSourceContracts, ImmutableArray.CreateRange(new[] { new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, ReplayArtifactWorld.CountIsFiveDefinition()) }), ReplayArtifactWorld.Profile());
    }

    private static byte[] HappyArtifact()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitAndComplete("r-1");
        world.Close();
        return world.Artifact();
    }

    [Test]
    public void AHappyArtifactPlansWithoutStops()
    {
        var artifact = HappyArtifact();
        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), secretResolver: null, Trusted());

        Assert.That(result.Refusal, Is.Null);
        Assert.That(result.Incomparability, Is.Null);
        var plan = result.Plan!;
        Assert.That(plan.Classification.Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
        Assert.That(plan.Entries.Length, Is.EqualTo(1));
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.Completed));
        Assert.That(plan.Entries[0].Permit, Is.Not.Null);
        Assert.That(plan.Entries[0].Terminal, Is.Not.Null);
        Assert.That(plan.Stop, Is.Null);
        Assert.That(plan.Profile.Reference, Is.EqualTo(ReplayArtifactWorld.Profile().Reference));
    }

    [Test]
    public void AnUntrustedArtifactIsRefusedBeforeParsing()
    {
        var artifact = HappyArtifact();
        var refused = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, new ReplayTrustOptions(ArtifactProvenance.Untrusted));
        Assert.That(refused.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.UntrustedProvenance));

        var accepted = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, new ReplayTrustOptions(ArtifactProvenance.Untrusted, acceptUntrustedArtifacts: true));
        Assert.That(accepted.Plan, Is.Not.Null, "acceptance is an explicit opt-in");
    }

    [Test]
    public void ResourceAndIntegrityRefusalsCarryStableCodes()
    {
        var artifact = HappyArtifact();

        var tiny = new ArtifactReadLimits(maxArtifactBytes: 16, maxRecordCount: 4096, maxRecordBytes: 1024 * 1024, maxBlobBytes: 1024 * 1024, maxStringLength: 64 * 1024);
        var overBudget = ReplayPreScan.Scan(artifact, tiny, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        Assert.That(overBudget.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ResourceLimit));

        var corrupted = (byte[])artifact.Clone();
        corrupted[0] ^= 0xFF;
        var integrity = ReplayPreScan.Scan(corrupted, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        Assert.That(integrity.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ArtifactIntegrity));
    }

    [Test]
    public void ATornArtifactStillPlansUnderItsHonestClassification()
    {
        var artifact = HappyArtifact();
        var torn = new byte[artifact.Length - 3];
        Array.Copy(artifact, torn, torn.Length);
        var result = ReplayPreScan.Scan(torn, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());

        Assert.That(result.Refusal, Is.Null, "a torn tail is truncation, not refusal");
        Assert.That(result.Plan, Is.Not.Null);
        Assert.That(result.Plan!.Classification.Outcome.Kind, Is.Not.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void PreScanVerifiesTheWholeCatalogNotOnlyTheReferencedSubset()
    {
        var artifact = HappyArtifact();
        var reading = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits);
        var opened = (EvidenceCut)reading.Cuts[0];
        Assert.That(opened.StateSourceContracts.Length, Is.GreaterThan(0), "the E1 catalog declares a state source no cut in this artifact references");

        var withoutSources = new ReplayAllowlist(opened.CompletionBindings, ImmutableArray<StateSourceBinding>.Empty, ImmutableArray.CreateRange(new[] { new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, ReplayArtifactWorld.CountIsFiveDefinition()) }), ReplayArtifactWorld.Profile());
        var sourceResult = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, withoutSources, new ComparisonVocabulary(), null, Trusted());
        Assert.That(sourceResult.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ContractAllowlist), "an unreferenced catalog entry is still checked — the whole E1 table must be reproducible in the target environment");

        var withoutPredicates = new ReplayAllowlist(opened.CompletionBindings, opened.StateSourceContracts, ImmutableArray<PredicateAllowlistEntry>.Empty, ReplayArtifactWorld.Profile());
        var predicateResult = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, withoutPredicates, new ComparisonVocabulary(), null, Trusted());
        Assert.That(predicateResult.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ContractAllowlist), "the pinned predicate contracts are verified even though this artifact never arms or asserts them");
    }

    private static ContentId Sha256Id(byte[] payload) => new("sha256", 1, DigestValue.From(System.Security.Cryptography.SHA256.HashData(payload)));

    private static (MemoryArtifactStore Store, string Id) HandBuiltArtifact(bool keylessTarget, bool permittedBeforeEffectCancellation)
    {
        var store = new MemoryArtifactStore();
        var writer = new ArtifactWriter(store.Create("hand-built"));
        Assert.That(writer.WriteHeader("hand-built", new RuntimeIncarnationId("incarnation-x")), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendProfile(ReplayArtifactWorld.Profile()), Is.EqualTo(WriteAnswer.Committed));

        var basePayload = new byte[] { 1, 2, 3, 4 };
        var baseId = Sha256Id(basePayload);
        Assert.That(writer.AppendBlob(baseId, basePayload), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendCut(EvidenceCut.RecordingOpened(new EvidenceSequence(0), ReplayArtifactWorld.Profile().Reference, ReplayArtifactWorld._recordView, new RedactionPolicyId("default-redaction"), ImmutableArray.CreateRange(new[] { new CompletionBinding(ReplayArtifactWorld._invoke, ReplayArtifactWorld._applied) }), ImmutableArray<StateSourceBinding>.Empty, ImmutableArray<RecordedPredicateRef>.Empty, new RuntimeIncarnationId("incarnation-x"), baseId)), Is.EqualTo(WriteAnswer.Committed));

        var recorded = new RecordedArguments(ImmutableArray.CreateRange(new[] { RecordedArgument.OfValue("label", FieldValue.Of("x")) }));
        var invocation = new CapabilityInvocation(ReplayArtifactWorld._invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationCanonicalizer.DigestOf(recorded));
        var target = new ResolvedTarget(new NodeRef(new RuntimeIncarnationId("incarnation-x"), 1), keylessTarget ? null : new AuthorKey("save"));
        var envelope = new IdentityEnvelope(ReplayArtifactWorld._agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root());
        Assert.That(writer.AppendCut(EvidenceCut.AdmissionCut(new EvidenceSequence(1), new RequestId("r-1"), new LogicalOrder(1), new SemanticFingerprint("fp-r-1"), invocation, recorded, target, envelope)), Is.EqualTo(WriteAnswer.Committed));

        if (permittedBeforeEffectCancellation)
        {
            Assert.That(writer.AppendCut(EvidenceCut.EffectPermit(new EvidenceSequence(2), new RequestId("r-1"), new LogicalOrder(1), new SourceRevision(1), baseId, reusedCheckpointBlob: false)), Is.EqualTo(WriteAnswer.Committed));
            var cancellation = new CancellationEvidence(new LogicalOrder(1), new LogicalOrder(2), CancellationPhase.BeforeEffect, "Honored", effectPermitted: false, effectStarted: false);
            Assert.That(writer.AppendCut(EvidenceCut.TerminalCut(new EvidenceSequence(3), new RequestId("r-1"), new LogicalOrder(1), InteractionOutcome.Cancelled, effectPermitted: false, baseId, cancellation: cancellation)), Is.EqualTo(WriteAnswer.Committed));
        }

        return (store, "hand-built");
    }

    [Test]
    public void KeylessRecordedTargetCannotBeReaddressedForStrictScope()
    {
        var (store, id) = HandBuiltArtifact(keylessTarget: true, permittedBeforeEffectCancellation: false);
        var artifact = store.ReadAll(id, ReplayArtifactWorld._limits.MaxArtifactBytes);
        var allowlist = new ReplayAllowlist(ImmutableArray.CreateRange(new[] { new CompletionBinding(ReplayArtifactWorld._invoke, ReplayArtifactWorld._applied) }), ImmutableArray<StateSourceBinding>.Empty, ImmutableArray<PredicateAllowlistEntry>.Empty, ReplayArtifactWorld.Profile());

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, allowlist, new ComparisonVocabulary(), null, Trusted());
        Assert.That(result.Plan, Is.Null, "a recorded target without an AuthorKey cannot be re-addressed at replay, so no plan is built");
        Assert.That(result.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ArtifactIntegrity));
    }

    [Test]
    public void PermittedBeforeEffectCancellationIsAContradictionNotPreCancelled()
    {
        var (store, id) = HandBuiltArtifact(keylessTarget: false, permittedBeforeEffectCancellation: true);
        var artifact = store.ReadAll(id, ReplayArtifactWorld._limits.MaxArtifactBytes);
        var allowlist = new ReplayAllowlist(ImmutableArray.CreateRange(new[] { new CompletionBinding(ReplayArtifactWorld._invoke, ReplayArtifactWorld._applied) }), ImmutableArray<StateSourceBinding>.Empty, ImmutableArray<PredicateAllowlistEntry>.Empty, ReplayArtifactWorld.Profile());

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, allowlist, new ComparisonVocabulary(), null, Trusted());
        Assert.That(result.Plan, Is.Null, "a stream whose permit flag and cancellation phase contradict each other is refused, never planned as a PreCancelled entry");
        Assert.That(result.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ArtifactIntegrity));
    }

    [Test]
    public void AMissingCapabilityRefusesTheAllowlist()
    {
        var artifact = HappyArtifact();
        var reading = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits);
        var opened = (EvidenceCut)reading.Cuts[0];
        var withoutCapabilities = new ReplayAllowlist(ImmutableArray<CompletionBinding>.Empty, opened.StateSourceContracts, ImmutableArray.CreateRange(new[] { new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, ReplayArtifactWorld.CountIsFiveDefinition()) }), ReplayArtifactWorld.Profile());

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, withoutCapabilities, new ComparisonVocabulary(), null, Trusted());
        Assert.That(result.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ContractAllowlist));
    }

    [Test]
    public void APredicateDefinitionDriftRefusesTheDigest()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.PublishCount(5);
        world.EvaluateAssertion();
        world.Close();
        var artifact = world.Artifact();

        var reading = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits);
        var opened = (EvidenceCut)reading.Cuts[0];
        var drifted = new ReplayAllowlist(opened.CompletionBindings, opened.StateSourceContracts, ImmutableArray.CreateRange(new[] { new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/inventory/count"), ComparisonOperator.Eq, PredicateOperand.Of(6L))) }))) }), ReplayArtifactWorld.Profile());

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, drifted, new ComparisonVocabulary(), null, Trusted());
        Assert.That(result.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.PredicateDigestMismatch), "the target runtime's definition is not the recorded one (ADR 0015)");
    }

    [Test]
    public void AProfileVersionMismatchIsIncomparableBeforeStart()
    {
        var artifact = HappyArtifact();
        var reading = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits);
        var opened = (EvidenceCut)reading.Cuts[0];
        var newerProfile = new ReplayAllowlist(opened.CompletionBindings, opened.StateSourceContracts, ImmutableArray.CreateRange(new[] { new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, ReplayArtifactWorld.CountIsFiveDefinition()) }), ReplayArtifactWorld.Profile(new ContractVersion(2, 0)));

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, newerProfile, new ComparisonVocabulary(), null, Trusted());
        Assert.That(result.Incomparability, Is.EqualTo((OutcomeReason?)OutcomeReason.UnsupportedProfileVersion));
        Assert.That(result.Plan, Is.Null);
    }

    [Test]
    public void AContaminatedEffectStopsBeforeItsPermit()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitWithoutCompleting("r-1");
        world.ReportExternal("external-effect");
        world.CompletePending();
        world.Close();
        var artifact = world.Artifact();

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        var plan = result.Plan!;
        Assert.That(plan.Stop, Is.Not.Null);
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.Contamination));
        Assert.That(plan.Stop.Position, Is.EqualTo(plan.Entries[0].Permit!.Sequence), "the stop is before the contaminated effect's permit, not at E5 (guarantees.md §5.5)");
        Assert.That(plan.Stop.Incomparability, Is.EqualTo((OutcomeReason?)OutcomeReason.Contamination));
    }

    [Test]
    public void APositionBeyondTheBarrierIsContaminationEvenWithoutOverlap()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitAndComplete("r-1");
        world.ReportExternal("external-effect");
        world.SubmitAndComplete("r-2");
        world.Close();
        var artifact = world.Artifact();

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        var plan = result.Plan!;
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.Contamination));
        Assert.That(plan.Stop.Position, Is.EqualTo(plan.Entries[1].Admission.Sequence), "positions at or beyond the interval are incomparable (guarantees.md §3.5) — " + "the admission is already a compared position");
    }

    [Test]
    public void ATerminatedArtifactStopsAtItsFinalCheckpointComparison()
    {
        var world = new ReplayArtifactWorld(externalMutationPolicy: UnityKits.SignalRouter.Sessions.Recording.ExternalMutationPolicy.Terminate);
        world.Open();
        world.ReportExternal("external-effect");
        var artifact = world.Artifact();

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        var plan = result.Plan!;
        Assert.That(plan.Classification.Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Incomplete));
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.Contamination), "the close's final checkpoint is post-mutation comparison material");
    }

    [Test]
    public void APreCancelledEntryStaysReplayable()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitAndCancelBeforeEffect("r-1");
        world.Close();
        var artifact = world.Artifact();

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        var plan = result.Plan!;
        Assert.That(plan.Entries.Length, Is.EqualTo(1));
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.PreCancelled));
        Assert.That(plan.Entries[0].Permit, Is.Null);
        Assert.That(plan.Stop, Is.Null, "a BeforeEffect cancellation replays with a synthetic token (guarantees.md §5.7)");
    }

    [Test]
    public void AnInterruptedEffectPlansAnOutcomeUnknownStop()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitWithoutCompleting("r-1");
        world.TearDown();
        var artifact = world.Artifact();

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        Assert.That(result.Refusal?.Code ?? result.Incomparability?.ToString(), Is.Null, "the scan must plan this artifact");
        var plan = result.Plan!;
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.OutcomeUnknown));
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.OutcomeUnknown));
        Assert.That(plan.Stop.Position, Is.EqualTo(plan.Entries[0].Permit!.Sequence), "strict replay stops before this effect (guarantees.md §7)");
    }

    [Test]
    public void ARecordedUnevaluableAssertionStopsWithItsVerbatimReason()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.EvaluateAssertion(); // ソースに文書がないので、Unevaluable(SourceUnavailable) になります
        world.Close();
        var artifact = world.Artifact();

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        var plan = result.Plan!;
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.RecordedUnevaluable));
        Assert.That(plan.Stop.Incomparability, Is.EqualTo((OutcomeReason?)new OutcomeReason("SourceUnavailable")), "the reason passes through verbatim (guarantees.md §3.3)");
    }

    [Test]
    public void APreEffectFaultStopsInsteadOfRedispatching()
    {
        var world = new ReplayArtifactWorld();
        world.Open();

        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed);
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault);
        world.SubmitWithoutCompleting("r-1");
        var artifact = world.Artifact();

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        var plan = result.Plan!;
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.PreEffectFault));
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.PreEffectFault));
        Assert.That(plan.Stop.Position, Is.EqualTo(plan.Entries[0].Admission.Sequence), "a healthy replay environment would not fault: re-dispatch could " + "perform the never-permitted effect");
    }

    [Test]
    public void AStructurallyViolatingStreamIsRefused()
    {
        var store = new MemoryArtifactStore();
        var writer = new ArtifactWriter(store.Create("malformed"));
        Assert.That(writer.WriteHeader("malformed", new RuntimeIncarnationId("incarnation-x")), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendProfile(ReplayArtifactWorld.Profile()), Is.EqualTo(WriteAnswer.Committed));

        var basePayload = new byte[] { 1, 2, 3, 4 };
        var baseId = Sha256ContentId(basePayload);
        Assert.That(writer.AppendBlob(baseId, basePayload), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendCut(EvidenceCut.RecordingOpened(new EvidenceSequence(0), ReplayArtifactWorld.Profile().Reference, ReplayArtifactWorld._recordView, new RedactionPolicyId("default-redaction"), ImmutableArray.CreateRange(new[] { new CompletionBinding(ReplayArtifactWorld._invoke, ReplayArtifactWorld._applied) }), ImmutableArray<StateSourceBinding>.Empty, ImmutableArray<RecordedPredicateRef>.Empty, new RuntimeIncarnationId("incarnation-x"), baseId)), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendCut(EvidenceCut.EffectPermit(new EvidenceSequence(1), new RequestId("orphan"), new LogicalOrder(1), new SourceRevision(1), baseId, reusedCheckpointBlob: true)), Is.EqualTo(WriteAnswer.Committed));

        var artifact = store.ReadAll("malformed", ReplayArtifactWorld._limits.MaxArtifactBytes);
        var allowlist = new ReplayAllowlist(ImmutableArray<CompletionBinding>.Empty, ImmutableArray<StateSourceBinding>.Empty, ImmutableArray<PredicateAllowlistEntry>.Empty, ReplayArtifactWorld.Profile());

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, allowlist, new ComparisonVocabulary(), null, Trusted());
        Assert.That(result.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ArtifactIntegrity));
    }

    private static ContentId Sha256ContentId(byte[] payload)
    {
        return new ContentId("sha256", 1, DigestValue.From(System.Security.Cryptography.SHA256.HashData(payload)));
    }

    [Test]
    public void ATimedOutWaitPlansAWaitTimingStop()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.ArmWaitWithTimeout(timeoutAtLogicalTime: 500);
        world.AdvanceLogicalTime(600);
        world.Close();
        var artifact = world.Artifact();

        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, Trusted());
        var plan = result.Plan!;
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.WaitTiming));
        Assert.That(plan.Stop.Incomparability, Is.Null, "timing out of tier is a plain stop");
    }

    [Test]
    public void AnUnresolvableSecretStopsBeforeTheEntry()
    {
        var world = new ReplayArtifactWorld(sensitiveArgument: true);
        world.Open();
        world.SubmitAndComplete("r-1", new InvocationPayload(ImmutableArray.CreateRange(new[] { new NamedField("token", FieldValue.Of("hunter2")) })));
        world.Close();
        var artifact = world.Artifact();

        var unresolvable = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), secretResolver: null, Trusted());
        var plan = unresolvable.Plan!;
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.SecretUnresolvable));
        Assert.That(plan.Stop.Position, Is.EqualTo(plan.Entries[0].Admission.Sequence));

        var resolvable = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), new ResolvingEverything(), Trusted());
        Assert.That(resolvable.Plan!.Stop, Is.Null);
    }
}
