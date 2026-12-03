using System;
using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Codec.CanonicalState;
using UnityKits.SignalRouter.Codec.Recording;
using UnityKits.SignalRouter.Comparison;
using UnityKits.SignalRouter.Contracts;
using UnityKits.SignalRouter.Kernel;

namespace UnityKits.SignalRouter.Replay.Tests;

public sealed class ReplayDriverTests
{
    private sealed class TwinEnvironment : IReplayEnvironment
    {
        private long _logicalNow = 1;

        internal TwinEnvironment(KernelRuntime runtime)
        {
            Runtime = runtime;
        }

        public KernelRuntime Runtime { get; }

        public bool Advance()
        {
            return Runtime.Advance(new AdvanceBudget(1, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update)).WorkRemaining;
        }

        public void AdvanceAdmissionOnly()
        {
            Advance();
        }

        public void Dispose() { }
    }

    private sealed class TwinFactory : IReplayEnvironmentFactory
    {
        private readonly long? _publishCount;
        private readonly bool _sensitiveArgument;

        internal TwinFactory(long? publishCount, bool sensitiveArgument = false)
        {
            this._publishCount = publishCount;
            this._sensitiveArgument = sensitiveArgument;
        }

        public IReplayEnvironment Create(EvidenceCut opened, IEvidenceCoordinator evidence)
        {
            var runtime = ReplayArtifactWorld.BuildRuntime(evidence, _sensitiveArgument, "twin-incarnation-1");
            var executor = new ReplayArtifactWorld.AutoCompletingExecutor { Runtime = runtime, PublishCountOnEffect = _publishCount };
            runtime.Start(executor);
            return new TwinEnvironment(runtime);
        }
    }

    private sealed class FixedSecretResolver : ISecretReferenceResolver
    {
        private readonly string _value;

        internal FixedSecretResolver(string value)
        {
            this._value = value;
        }

        public bool CanResolve(SecretReference reference) => true;

        public bool TryResolve(SecretReference reference, ArgumentDigest expectedDigest, out FieldValue resolved)
        {
            resolved = FieldValue.Of(_value);
            return true;
        }
    }

    private static ReplayAllowlist AllowlistFor(byte[] artifact)
    {
        var reading = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits);
        var opened = (EvidenceCut)reading.Cuts[0];
        return new ReplayAllowlist(opened.CompletionBindings, opened.StateSourceContracts, ImmutableArray.CreateRange(new[] { new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, ReplayArtifactWorld.CountIsFiveDefinition()) }), ReplayArtifactWorld.Profile());
    }

    private static ReplayPlan Plan(byte[] artifact)
    {
        var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), secretResolver: null, new ReplayTrustOptions(ArtifactProvenance.Trusted));
        Assert.That(result.Plan, Is.Not.Null, result.Refusal?.Code);
        return result.Plan!;
    }

    private static byte[] RichArtifact()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.ArmWait();
        world.EvaluateAssertion();
        world.SubmitAuto("r-2");
        world.Close();
        return world.Artifact();
    }

    [Test]
    public void ARecordedSessionReplaysIntoTheTwinAllEqual()
    {
        var artifact = RichArtifact();
        var plan = Plan(artifact);
        Assert.That(plan.Stop, Is.Null, "a clean recording plans no stop");

        var driver = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary());
        var report = driver.Execute(plan, AllowlistFor(artifact), new TwinFactory(publishCount: 5), secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);

        Assert.That(report.Outcome, Is.EqualTo(ReplayComparisonOutcome.Equal), report.DetailCode + ": " + Render(report.Diff));
        Assert.That(report.StoppedAt, Is.Null, "the whole artifact compared Equal");
    }

    [Test]
    public void AnInjectedDivergenceStopsAtTheFirstNonEqualComparisonWithATypedDiff()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.SubmitAuto("r-2");
        world.Close();
        var artifact = world.Artifact();
        var plan = Plan(artifact);

        var driver = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary());
        var report = driver.Execute(plan, AllowlistFor(artifact), new TwinFactory(publishCount: 7), secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);

        Assert.That(report.Outcome, Is.EqualTo(ReplayComparisonOutcome.Diverged), "at " + report.StoppedAt + " detail=" + report.DetailCode + " " + Render(report.Diff));
        Assert.That(report.DetailCode, Is.EqualTo("AfterState"));
        Assert.That(report.StoppedAt, Is.EqualTo(plan.Entries[0].Terminal!.Sequence), "stop-at-first: the earlier cuts compared Equal, nothing later ran");
        var entry = report.Diff!.Entries[0];
        Assert.That(entry.Path, Is.EqualTo("sources/inventory/count"));
        Assert.That(entry.DetailCode, Is.EqualTo("ValueMismatch"));
        Assert.That(entry.Recorded, Is.EqualTo("value:5"));
        Assert.That(entry.Actual, Is.EqualTo("value:7"));
    }

    [Test]
    public void ExactArtifactModeHoldsOnASameBuildTwin()
    {
        var artifact = RichArtifact();
        var plan = Plan(artifact);
        var driver = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary());
        var report = driver.Execute(plan, AllowlistFor(artifact), new TwinFactory(publishCount: 5), secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.ExactArtifact);

        Assert.That(report.Outcome, Is.EqualTo(ReplayComparisonOutcome.Equal), "same build, same effects: every canonical ContentId reproduces (§5.3)");
    }

    [Test]
    public void ADriverExecutesExactlyOnce()
    {
        var artifact = RichArtifact();
        var plan = Plan(artifact);
        var driver = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary());
        driver.Execute(plan, AllowlistFor(artifact), new TwinFactory(publishCount: 5), secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);

        // 直接try/catchで書く。このNUnitのバージョンでは、Assert.Throwsのラムダのオーバーロードが曖昧になってしまうため
        try
        {
            driver.Execute(plan, AllowlistFor(artifact), new TwinFactory(publishCount: 5), secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);
            Assert.Fail("single-flight (recording-replay.md §6): the second execution must throw");
        }
        catch (InvalidOperationException) { }
    }

    [Test]
    public void AResolvedSecretReplaysAndASubstitutedOneStopsBeforeTheEntry()
    {
        var world = new ReplayArtifactWorld(sensitiveArgument: true, autoPublishCount: null);
        world.Open();
        world.SubmitAndComplete("r-secret", new InvocationPayload(ImmutableArray.CreateRange(new[] { new NamedField("token", FieldValue.Of("hunter2")) })));
        world.Close();
        var artifact = world.Artifact();

        ReplayPlan PlanWith(ISecretReferenceResolver resolver)
        {
            var result = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), resolver, new ReplayTrustOptions(ArtifactProvenance.Trusted));
            Assert.That(result.Plan, Is.Not.Null);
            return result.Plan!;
        }

        var faithful = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary()).Execute(PlanWith(new FixedSecretResolver("hunter2")), AllowlistFor(artifact), new TwinFactory(publishCount: null, sensitiveArgument: true), new FixedSecretResolver("hunter2"), new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);
        Assert.That(faithful.Outcome, Is.EqualTo(ReplayComparisonOutcome.Equal), faithful.DetailCode + ": " + Render(faithful.Diff));

        var substituted = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary()).Execute(PlanWith(new FixedSecretResolver("hunter2")), AllowlistFor(artifact), new TwinFactory(publishCount: null, sensitiveArgument: true), new FixedSecretResolver("wrong"), new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);
        Assert.That(substituted.Outcome, Is.EqualTo(ReplayComparisonOutcome.Diverged));
        Assert.That(substituted.DetailCode, Is.EqualTo("SecretDigestMismatch"), "the resolved value re-digests against the recorded keyed digest " + "BEFORE the entry executes — never a silent substitution (ADR 0015)");
        Assert.That(substituted.StoppedAt, Is.EqualTo(ArtifactEntrySequence(artifact)), "stopped before the affected entry: nothing was submitted");
    }

    private static EvidenceSequence ArtifactEntrySequence(byte[] artifact) => Plan(artifact).Entries[0].Admission.Sequence;

    [Test]
    public void APreCancelledEntryReplaysWithTheSyntheticToken()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAndCancelBeforeEffect("r-cancel");
        world.Close();
        var artifact = world.Artifact();
        var plan = Plan(artifact);
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.PreCancelled));

        var driver = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary());
        var report = driver.Execute(plan, AllowlistFor(artifact), new TwinFactory(publishCount: 5), secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);

        Assert.That(report.Outcome, Is.EqualTo(ReplayComparisonOutcome.Equal), report.DetailCode + ": " + Render(report.Diff) + " — a BeforeEffect cancellation replays deterministically (guarantees.md §5.7)");
    }

    [Test]
    public void APlannedStopEndsTheRunWithItsVerdict()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.ReportExternal("external-effect");
        world.SubmitAuto("r-2");
        world.Close();
        var artifact = world.Artifact();
        var plan = Plan(artifact);
        Assert.That(plan.Stop, Is.Not.Null);

        var driver = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary());
        var report = driver.Execute(plan, AllowlistFor(artifact), new TwinFactory(publishCount: 5), secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);

        Assert.That(report.StopKind, Is.EqualTo(ReplayStopKind.Contamination));
        Assert.That(report.Outcome, Is.EqualTo(ReplayComparisonOutcome.Incomparable(OutcomeReason.Contamination)));
        Assert.That(report.StoppedAt, Is.EqualTo(plan.Stop!.Position));
    }

    [Test]
    public void UnreproducibleSatisfiedResolutionDegradesTheArtifact()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.ArmWait();
        world.PublishCount(5);
        world.Close();
        var artifact = world.Artifact();
        var plan = Plan(artifact);
        Assert.That(plan.Stop, Is.Null, "the recording itself is clean — only the twin cannot reproduce the satisfaction");

        var driver = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary());
        var report = driver.Execute(plan, AllowlistFor(artifact), new TwinFactory(publishCount: null), secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);

        Assert.That(report.Outcome, Is.Not.EqualTo(ReplayComparisonOutcome.Equal), "a satisfaction the twin cannot reproduce degrades the run instead of passing as Equal or silently recording an unreplayable pair");
        Assert.That(report.Outcome.Kind, Is.EqualTo(ReplayComparisonKind.Incomparable));
        var resolved = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits).Cuts.Where(cut => cut.Kind == EvidenceCutKind.PredicateResolved).Single();
        Assert.That(report.StoppedAt, Is.EqualTo(resolved.Sequence), "the run stops at the unreproducible E6b instead of silently recording an unreplayable pair");
    }

    [Test]
    public void SatisfiedResolutionIsReevaluatedNotByteCompared()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.ArmWait();
        world.Close();
        var artifact = world.Artifact();
        var plan = Plan(artifact);

        var driver = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary());
        var report = driver.Execute(plan, AllowlistFor(artifact), new TwinFactory(publishCount: 5), secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);

        Assert.That(report.Outcome, Is.EqualTo(ReplayComparisonOutcome.Equal), report.DetailCode + ": " + Render(report.Diff));
        Assert.That(report.StoppedAt, Is.Null, "the twin's witness bytes differ (a different incarnation and revision) — only the re-evaluated truth of the predicate matters");
    }

    [Test]
    public void IdleFrameReturnsFalseSoTheDriverGraceWindowCountsDown()
    {
        var runtime = ReplayArtifactWorld.BuildRuntime(null, sensitiveArgument: false, "twin-idle");
        runtime.Start(new ReplayArtifactWorld.AutoCompletingExecutor { Runtime = runtime });
        var environment = new TwinEnvironment(runtime);

        Assert.That(environment.Advance(), Is.False, "a frame that saw no remaining work returns false — the driver's grace window counts down on this instead of spinning to the step limit");

        runtime.Ingress.Submit(new IntentSubmission(new RequestId("r-1"), ReplayArtifactWorld._invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty, new IdentityEnvelope(ReplayArtifactWorld._agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer: null));
        Assert.That(environment.Advance(), Is.True, "a frame with work reports it");
    }

    private sealed class CountingExecutor : IExternalSideEffectExecutor
    {
        private ISideEffectCompletionSink? _sink;

        internal System.Collections.Generic.List<SideEffectRequest> Requests { get; } = new();

        public void Attach(ISideEffectCompletionSink completionSink) => _sink = completionSink;

        public void Detach() => _sink = null;

        public SideEffectAdoption Execute(SideEffectRequest request)
        {
            Requests.Add(request);
            _sink!.ReportCompletion(new SideEffectCompletion(request.Permit, SideEffectResolution.Succeeded(new CompletionEvidence(ReplayArtifactWorld._applied, CompletionEvidenceKind.Applied, default)), continuations: null));
            return SideEffectAdoption.Adopted;
        }

        public void RequestCancel(SideEffectPermitToken permit) { }
    }

    private sealed class CountingTwinFactory : IReplayEnvironmentFactory
    {
        internal CountingExecutor Executor { get; } = new();

        public IReplayEnvironment Create(EvidenceCut opened, IEvidenceCoordinator evidence)
        {
            var runtime = ReplayArtifactWorld.BuildRuntime(evidence, sensitiveArgument: false, "twin-incarnation-1");
            runtime.Start(Executor);
            return new TwinEnvironment(runtime);
        }
    }

    [Test]
    public void ZeroEffectReplayIssuesNoPermitOnTheTwin()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAndCancelBeforeEffect("r-cancel");
        world.Close();
        var artifact = world.Artifact();
        var plan = Plan(artifact);
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.PreCancelled));

        var factory = new CountingTwinFactory();
        var driver = new ReplayDriver(new DeterministicStateCodec(), new ComparisonVocabulary());
        var report = driver.Execute(plan, AllowlistFor(artifact), factory, secretResolver: null, new byte[] { 9, 9, 9, 9 }, ReplayMode.StrictSemantic);

        Assert.That(report.Outcome, Is.EqualTo(ReplayComparisonOutcome.Equal), report.DetailCode + ": " + Render(report.Diff));
        Assert.That(factory.Executor.Requests, Is.Empty, "a zero-effect entry never reaches the twin's executor — no permit is issued for it");
    }

    private static string Render(SemanticDiff? diff)
    {
        if (diff == null)
        {
            return "(no diff)";
        }

        var text = new System.Text.StringBuilder();
        foreach (var entry in diff.Entries)
        {
            text.Append(entry.Path).Append(' ').Append(entry.DetailCode).Append(" recorded=").Append(entry.Recorded).Append(" actual=").Append(entry.Actual).Append("; ");
        }

        return text.ToString();
    }
}
