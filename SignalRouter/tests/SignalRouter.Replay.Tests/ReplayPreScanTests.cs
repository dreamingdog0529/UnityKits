using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Replay.Tests;

public sealed class ReplayPreScanTests
{
    private sealed class ResolvingEverything : ISecretReferenceResolver
    {
        public bool CanResolve(SecretReference reference) => true;

        public bool TryResolve(SecretReference reference, Digest expectedDigest, out FieldValue value)
        {
            value = FieldValue.Of("resolved");
            return true;
        }
    }

    private static SessionReplayer CreateReplayer() => new(new DeterministicStateCodec());

    private static byte[] HappySession()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitAndComplete("r-1");
        world.Close();
        return world.SessionBytes();
    }

    [Test]
    public void AHappySessionPlansWithoutStops()
    {
        var session = HappySession();
        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session));

        Assert.That(plan.IsExecutable, Is.True);
        Assert.That(plan.Refusal, Is.Null);
        Assert.That(plan.Incomparability, Is.Null);
        Assert.That(plan.Classification!.Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
        Assert.That(plan.Entries.Length, Is.EqualTo(1));
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.Completed));
        Assert.That(plan.Entries[0].Dispatch, Is.Not.Null);
        Assert.That(plan.Entries[0].Terminal, Is.Not.Null);
        Assert.That(plan.Stop, Is.Null);
        Assert.That(plan.Profile!.ProfileId, Is.EqualTo(ReplayArtifactWorld.Profile().ProfileId));
        Assert.That(plan.Profile.Version, Is.EqualTo(ReplayArtifactWorld.Profile().Version));
    }

    [Test]
    public void AnUntrustedSessionIsRefusedBeforeParsing()
    {
        var session = HappySession();
        var replayer = CreateReplayer();
        var refused = replayer.Inspect(session, ReplayArtifactWorld.OptionsFor(session, provenance: SessionProvenance.Untrusted));
        Assert.That(refused.IsExecutable, Is.False);
        Assert.That(refused.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.UntrustedProvenance));

        var accepted = replayer.Inspect(session, ReplayArtifactWorld.OptionsFor(session, provenance: SessionProvenance.Untrusted, acceptUntrusted: true));
        Assert.That(accepted.IsExecutable, Is.True, "acceptance is an explicit opt-in");
    }

    [Test]
    public void ResourceAndIntegrityRefusalsCarryStableCodes()
    {
        var session = HappySession();
        var replayer = CreateReplayer();

        var tiny = new SessionReadLimits(maxSessionBytes: 16, maxRecordCount: 4096, maxRecordBytes: 1024 * 1024, maxBlobBytes: 1024 * 1024, maxStringLength: 64 * 1024);
        var overBudget = replayer.Inspect(session, ReplayArtifactWorld.OptionsFor(session, readLimits: tiny));
        Assert.That(overBudget.IsExecutable, Is.False);
        Assert.That(overBudget.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ResourceLimit));

        var corrupted = (byte[])session.Clone();
        corrupted[0] ^= 0xFF;
        var integrity = replayer.Inspect(corrupted, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(integrity.IsExecutable, Is.False);
        Assert.That(integrity.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.SessionIntegrity));
    }

    [Test]
    public void ATornSessionStillPlansUnderItsHonestClassification()
    {
        var session = HappySession();
        var torn = new byte[session.Length - 3];
        Array.Copy(session, torn, torn.Length);
        var plan = CreateReplayer().Inspect(torn, ReplayArtifactWorld.OptionsFor(session));

        Assert.That(plan.Refusal, Is.Null, "a torn tail is truncation, not refusal");
        Assert.That(plan.IsExecutable, Is.True);
        Assert.That(plan.Classification!.Outcome.Kind, Is.Not.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void InspectVerifiesTheWholeCatalogNotOnlyTheReferencedSubset()
    {
        var session = HappySession();
        var reading = SessionReader.Read(session, ReplayArtifactWorld._limits);
        var opened = reading.Checkpoints[0];
        Assert.That(opened.StateSourceContracts.Length, Is.GreaterThan(0), "the E1 catalog declares a state source no checkpoint in this session references");

        var replayer = CreateReplayer();
        var withoutSources = new ReplayOptions
        {
            ComparisonProfile = ReplayArtifactWorld.Profile(),
            AllowedCompletionBindings = opened.CompletionBindings,
            AllowedStateSources = ImmutableArray<StateSourceBinding>.Empty,
            AllowedPredicates = ImmutableArray.Create(new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, ReplayArtifactWorld.CountIsFiveDefinition())),
            ReadLimits = ReplayArtifactWorld._limits,
        };
        var sourcePlan = replayer.Inspect(session, withoutSources);
        Assert.That(sourcePlan.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ContractAllowlist), "an unreferenced catalog entry is still checked — the whole E1 table must be reproducible in the target environment");

        var withoutPredicates = new ReplayOptions
        {
            ComparisonProfile = ReplayArtifactWorld.Profile(),
            AllowedCompletionBindings = opened.CompletionBindings,
            AllowedStateSources = opened.StateSourceContracts,
            AllowedPredicates = ImmutableArray<PredicateAllowlistEntry>.Empty,
            ReadLimits = ReplayArtifactWorld._limits,
        };
        var predicatePlan = replayer.Inspect(session, withoutPredicates);
        Assert.That(predicatePlan.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ContractAllowlist), "the pinned predicate contracts are verified even though this session never arms or asserts them");
    }

    private static (InMemorySessionStore Store, string Id) HandBuiltSession(bool keylessTarget, bool dispatchedBeforeEffectCancellation)
    {
        var store = new InMemorySessionStore();
        using var writer = new SessionWriter(store.Create("hand-built"));
        Assert.That(writer.WriteHeader("hand-built", "incarnation-x"), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendProfile(ReplayArtifactWorld.Profile()), Is.EqualTo(WriteAnswer.Committed));

        var basePayload = new byte[] { 1, 2, 3, 4 };
        var baseId = Digest.Sha256(basePayload);
        Assert.That(writer.AppendBlob(baseId, basePayload), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.RecordingOpened(0, "strict", ContractGrammar.DefaultVersion, ReplayArtifactWorld.RecordViewId, ContractGrammar.DefaultVersion, ReplayArtifactWorld.RedactionPolicyId, ImmutableArray.Create(new CompletionBinding(ReplayArtifactWorld._invoke, ReplayArtifactWorld.AppliedProfile)), ImmutableArray<StateSourceBinding>.Empty, ImmutableArray<RecordedPredicateDescriptor>.Empty, "incarnation-x", baseId)), Is.EqualTo(WriteAnswer.Committed));

        var recorded = new RecordedArguments(ImmutableArray.Create(RecordedArgument.OfValue("label", FieldValue.Of("x"))));
        var invocation = new CapabilityInvocation(ReplayArtifactWorld._invoke, TargetReference.ForKey("save"), InvocationCanonicalizer.DigestOf(recorded));
        var target = new ResolvedTarget(new NodeId("node-1"), keylessTarget ? null : "save");
        var context = new InvocationContext(ReplayArtifactWorld._agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root());
        Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.Admitted(1, new OperationId("r-1"), 1, Digest.FromHex("010203"), invocation, recorded, target, context)), Is.EqualTo(WriteAnswer.Committed));

        if (dispatchedBeforeEffectCancellation)
        {
            Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.Dispatched(2, new OperationId("r-1"), 1, 1, baseId, reusedCheckpointBlob: false)), Is.EqualTo(WriteAnswer.Committed));
            var cancellation = new CancellationEvidence(1, 2, CancellationPhase.BeforeEffect, "Honored", sideEffectDispatched: false, sideEffectStarted: false);
            Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.Terminal(3, new OperationId("r-1"), 1, InteractionOutcome.Cancelled, sideEffectDispatched: false, baseId, cancellation: cancellation)), Is.EqualTo(WriteAnswer.Committed));
        }

        return (store, "hand-built");
    }

    [Test]
    public void KeylessRecordedTargetCannotBeReaddressedForStrictScope()
    {
        var (store, id) = HandBuiltSession(keylessTarget: true, dispatchedBeforeEffectCancellation: false);
        var session = store.ReadAll(id, ReplayArtifactWorld._limits.MaxSessionBytes);
        var options = new ReplayOptions
        {
            ComparisonProfile = ReplayArtifactWorld.Profile(),
            AllowedCompletionBindings = ImmutableArray.Create(new CompletionBinding(ReplayArtifactWorld._invoke, ReplayArtifactWorld.AppliedProfile)),
            AllowedStateSources = ImmutableArray<StateSourceBinding>.Empty,
            AllowedPredicates = ImmutableArray<PredicateAllowlistEntry>.Empty,
            ReadLimits = ReplayArtifactWorld._limits,
        };

        var plan = CreateReplayer().Inspect(session, options);
        Assert.That(plan.IsExecutable, Is.False, "a recorded target without an AuthorKey cannot be re-addressed at replay");
        Assert.That(plan.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.SessionIntegrity));
    }

    [Test]
    public void DispatchedBeforeEffectCancellationIsAContradictionNotPreCancelled()
    {
        var (store, id) = HandBuiltSession(keylessTarget: false, dispatchedBeforeEffectCancellation: true);
        var session = store.ReadAll(id, ReplayArtifactWorld._limits.MaxSessionBytes);
        var options = new ReplayOptions
        {
            ComparisonProfile = ReplayArtifactWorld.Profile(),
            AllowedCompletionBindings = ImmutableArray.Create(new CompletionBinding(ReplayArtifactWorld._invoke, ReplayArtifactWorld.AppliedProfile)),
            AllowedStateSources = ImmutableArray<StateSourceBinding>.Empty,
            AllowedPredicates = ImmutableArray<PredicateAllowlistEntry>.Empty,
            ReadLimits = ReplayArtifactWorld._limits,
        };

        var plan = CreateReplayer().Inspect(session, options);
        Assert.That(plan.IsExecutable, Is.False, "a stream whose dispatch flag and cancellation phase contradict each other is refused, never planned as a PreCancelled entry");
        Assert.That(plan.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.SessionIntegrity));
    }

    [Test]
    public void AMissingCapabilityRefusesTheAllowlist()
    {
        var session = HappySession();
        var reading = SessionReader.Read(session, ReplayArtifactWorld._limits);
        var opened = reading.Checkpoints[0];
        var withoutCapabilities = new ReplayOptions
        {
            ComparisonProfile = ReplayArtifactWorld.Profile(),
            AllowedCompletionBindings = ImmutableArray<CompletionBinding>.Empty,
            AllowedStateSources = opened.StateSourceContracts,
            AllowedPredicates = ImmutableArray.Create(new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, ReplayArtifactWorld.CountIsFiveDefinition())),
            ReadLimits = ReplayArtifactWorld._limits,
        };

        var plan = CreateReplayer().Inspect(session, withoutCapabilities);
        Assert.That(plan.IsExecutable, Is.False);
        Assert.That(plan.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.ContractAllowlist));
    }

    [Test]
    public void APredicateDefinitionDriftRefusesTheDigest()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.PublishCount(5);
        world.EvaluateAssertion();
        world.Close();
        var session = world.SessionBytes();

        var reading = SessionReader.Read(session, ReplayArtifactWorld._limits);
        var opened = reading.Checkpoints[0];
        var drifted = new ReplayOptions
        {
            ComparisonProfile = ReplayArtifactWorld.Profile(),
            AllowedCompletionBindings = opened.CompletionBindings,
            AllowedStateSources = opened.StateSourceContracts,
            AllowedPredicates = ImmutableArray.Create(new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, new PredicateDefinition(ImmutableArray.Create(new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/inventory/count"), ComparisonOperator.Eq, PredicateOperand.Of(6L))))))),
            ReadLimits = ReplayArtifactWorld._limits,
        };

        var plan = CreateReplayer().Inspect(session, drifted);
        Assert.That(plan.IsExecutable, Is.False);
        Assert.That(plan.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.PredicateDigestMismatch));
    }

    [Test]
    public void AProfileVersionMismatchIsIncomparableBeforeStart()
    {
        var session = HappySession();
        var options = ReplayArtifactWorld.OptionsFor(session, profile: ReplayArtifactWorld.Profile("2.0"));

        var plan = CreateReplayer().Inspect(session, options);
        Assert.That(plan.IsExecutable, Is.False);
        Assert.That(plan.Incomparability, Is.EqualTo(OutcomeReason.UnsupportedProfileVersion));
    }

    [Test]
    public void AContaminatedEffectStopsBeforeItsDispatch()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitWithoutCompleting("r-1");
        world.ReportExternal("external-effect");
        world.CompletePending();
        world.Close();
        var session = world.SessionBytes();

        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(plan.IsExecutable, Is.True);
        Assert.That(plan.Stop, Is.Not.Null);
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.Contamination));
        Assert.That(plan.Stop.Position, Is.EqualTo(plan.Entries[0].Dispatch!.Sequence), "the stop is before the contaminated effect's dispatch, not at E5");
        Assert.That(plan.Stop.DetailCode, Is.EqualTo(OutcomeReason.Contamination.Value));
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
        var session = world.SessionBytes();

        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.Contamination));
        Assert.That(plan.Stop.Position, Is.EqualTo(plan.Entries[1].Admission.Sequence), "positions at or beyond the interval are incomparable — the admission is already a compared position");
    }

    [Test]
    public void ATerminatedSessionStopsAtItsFinalCheckpointComparison()
    {
        var world = new ReplayArtifactWorld(externalMutationPolicy: ExternalMutationPolicy.Terminate);
        world.Open();
        world.ReportExternal("external-effect");
        var session = world.SessionBytes();

        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(plan.Classification!.Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Incomplete));
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.Contamination), "the close's final checkpoint is post-mutation comparison material");
    }

    [Test]
    public void APreCancelledEntryStaysReplayable()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitAndCancelBeforeEffect("r-1");
        world.Close();
        var session = world.SessionBytes();

        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(plan.Entries.Length, Is.EqualTo(1));
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.PreCancelled));
        Assert.That(plan.Entries[0].Dispatch, Is.Null);
        Assert.That(plan.Stop, Is.Null, "a BeforeEffect cancellation replays with a synthetic token");
    }

    [Test]
    public void AnInterruptedEffectPlansAnOutcomeUnknownStop()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitWithoutCompleting("r-1");
        world.TearDown();
        var session = world.SessionBytes();

        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(plan.Refusal?.Code ?? plan.Incomparability?.ToString(), Is.Null, "inspect must plan this session");
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.OutcomeUnknown));
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.OutcomeUnknown));
        Assert.That(plan.Stop.Position, Is.EqualTo(plan.Entries[0].Dispatch!.Sequence), "strict replay stops before this effect");
    }

    [Test]
    public void ARecordedUnevaluableAssertionStopsWithItsVerbatimReason()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.EvaluateAssertion();
        world.Close();
        var session = world.SessionBytes();

        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.RecordedUnevaluable));
        Assert.That(plan.Stop.DetailCode, Is.EqualTo(OutcomeReason.SourceUnavailable.Value), "the reason passes through verbatim");
    }

    [Test]
    public void APreEffectFaultStopsInsteadOfRedispatching()
    {
        var world = new ReplayArtifactWorld();
        world.Open();

        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed);
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault);
        world.SubmitWithoutCompleting("r-1");
        var session = world.SessionBytes();

        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.PreEffectFault));
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.PreEffectFault));
        Assert.That(plan.Stop.Position, Is.EqualTo(plan.Entries[0].Admission.Sequence), "a healthy replay environment would not fault: re-dispatch could perform the never-dispatched effect");
    }

    [Test]
    public void AStructurallyViolatingStreamIsRefused()
    {
        var store = new InMemorySessionStore();
        using var writer = new SessionWriter(store.Create("malformed"));
        Assert.That(writer.WriteHeader("malformed", "incarnation-x"), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendProfile(ReplayArtifactWorld.Profile()), Is.EqualTo(WriteAnswer.Committed));

        var basePayload = new byte[] { 1, 2, 3, 4 };
        var baseId = Digest.Sha256(basePayload);
        Assert.That(writer.AppendBlob(baseId, basePayload), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.RecordingOpened(0, "strict", ContractGrammar.DefaultVersion, ReplayArtifactWorld.RecordViewId, ContractGrammar.DefaultVersion, ReplayArtifactWorld.RedactionPolicyId, ImmutableArray.Create(new CompletionBinding(ReplayArtifactWorld._invoke, ReplayArtifactWorld.AppliedProfile)), ImmutableArray<StateSourceBinding>.Empty, ImmutableArray<RecordedPredicateDescriptor>.Empty, "incarnation-x", baseId)), Is.EqualTo(WriteAnswer.Committed));
        Assert.That(writer.AppendCheckpoint(EvidenceCheckpoint.Dispatched(1, new OperationId("orphan"), 1, 1, baseId, reusedCheckpointBlob: true)), Is.EqualTo(WriteAnswer.Committed));

        var session = store.ReadAll("malformed", ReplayArtifactWorld._limits.MaxSessionBytes);
        var options = new ReplayOptions
        {
            ComparisonProfile = ReplayArtifactWorld.Profile(),
            AllowedCompletionBindings = ImmutableArray<CompletionBinding>.Empty,
            AllowedStateSources = ImmutableArray<StateSourceBinding>.Empty,
            AllowedPredicates = ImmutableArray<PredicateAllowlistEntry>.Empty,
            ReadLimits = ReplayArtifactWorld._limits,
        };

        var plan = CreateReplayer().Inspect(session, options);
        Assert.That(plan.IsExecutable, Is.False);
        Assert.That(plan.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.SessionIntegrity));
    }

    [Test]
    public void ATimedOutWaitPlansAWaitTimingStop()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.ArmWaitWithTimeout(timeoutAtLogicalTime: 500);
        world.AdvanceLogicalTime(600);
        world.Close();
        var session = world.SessionBytes();

        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.WaitTiming));
        Assert.That(plan.Hazards.Count, Is.GreaterThan(0));
    }

    [Test]
    public void AnUnresolvableSecretStopsBeforeTheEntry()
    {
        var world = new ReplayArtifactWorld(sensitiveArgument: true);
        world.Open();
        world.SubmitAndComplete("r-1", new InvocationPayload(ImmutableArray.Create(new NamedField("token", FieldValue.Of("hunter2")))));
        world.Close();
        var session = world.SessionBytes();

        var replayer = CreateReplayer();
        var unresolvable = replayer.Inspect(session, ReplayArtifactWorld.OptionsFor(session, secretResolver: null));
        Assert.That(unresolvable.RequiredSecrets.Count, Is.EqualTo(1));
        Assert.That(unresolvable.Stop!.Kind, Is.EqualTo(ReplayStopKind.SecretUnresolvable));
        Assert.That(unresolvable.Stop.Position, Is.EqualTo(unresolvable.Entries[0].Admission.Sequence));

        var resolvable = replayer.Inspect(session, ReplayArtifactWorld.OptionsFor(session, secretResolver: new ResolvingEverything()));
        Assert.That(resolvable.RequiredSecrets.Count, Is.EqualTo(1));
        Assert.That(resolvable.Stop, Is.Null);
    }
}
