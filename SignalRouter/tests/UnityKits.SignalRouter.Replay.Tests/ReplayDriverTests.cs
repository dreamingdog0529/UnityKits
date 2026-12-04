using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Replay.Tests;

public sealed class ReplayDriverTests
{
    private sealed class TwinEnvironment : IReplayEnvironment
    {
        private long _logicalNow = 1;

        internal TwinEnvironment(SignalRouterKernel kernel)
        {
            Kernel = kernel;
        }

        public SignalRouterKernel Kernel { get; }

        public bool Advance() => Kernel.Advance(new AdvanceBudget(1, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update)).WorkRemaining;

        public void AdvanceAdmissionOnly() => Advance();

        public void Dispose() { }
    }

    private sealed class TwinFactory : IReplayEnvironmentFactory
    {
        private readonly long? _publishCount;
        private readonly bool _sensitiveArgument;

        internal TwinFactory(long? publishCount, bool sensitiveArgument = false)
        {
            _publishCount = publishCount;
            _sensitiveArgument = sensitiveArgument;
        }

        public IReplayEnvironment Create(EvidenceCheckpoint opened, ISessionRecorder recorder)
        {
            var kernel = ReplayArtifactWorld.BuildKernel(recorder, _sensitiveArgument, "twin-incarnation-1");
            var executor = new ReplayArtifactWorld.AutoCompletingExecutor { Kernel = kernel, PublishCountOnEffect = _publishCount };
            kernel.Start(executor);
            return new TwinEnvironment(kernel);
        }
    }

    private sealed class FixedSecretResolver : ISecretReferenceResolver
    {
        private readonly string _value;

        internal FixedSecretResolver(string value)
        {
            _value = value;
        }

        public bool CanResolve(SecretReference reference) => true;

        public bool TryResolve(SecretReference reference, Digest expectedDigest, out FieldValue resolved)
        {
            resolved = FieldValue.Of(_value);
            return true;
        }
    }

    private static SessionReplayer CreateReplayer() => new(new DeterministicStateCodec());

    private static ReplayPlan Plan(byte[] session, ReplayMode mode = ReplayMode.StrictSemantic, ISecretReferenceResolver? secretResolver = null)
    {
        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session, secretResolver: secretResolver, mode: mode));
        Assert.That(plan.IsExecutable, Is.True, plan.Refusal?.Code ?? plan.Incomparability?.ToString());
        return plan;
    }

    private static (ReplayArtifactWorld World, byte[] Bytes) RichSession()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.ArmWait();
        world.EvaluateAssertion();
        world.SubmitAuto("r-2");
        world.Close();
        return (world, world.SessionBytes());
    }

    [Test]
    public async Task ARecordedSessionReplaysIntoTheTwinAllEqual()
    {
        var (_, session) = RichSession();
        var plan = Plan(session);
        Assert.That(plan.Stop, Is.Null, "a clean recording plans no stop");

        var replayer = CreateReplayer();
        var report = await replayer.ExecuteAsync(plan, new TwinFactory(publishCount: 5));

        Assert.That(report.Status, Is.EqualTo(ReplayStatus.Matched), report.DetailCode + ": " + Render(report.Diff));
        Assert.That(report.Comparison!.Kind, Is.EqualTo(ComparisonOutcomeKind.Equal));
        Assert.That(report.StoppedAt, Is.Null, "the whole session compared Equal");
    }

    [Test]
    public async Task ReplayAsyncReadsInspectsAndExecutesFromStore()
    {
        var (world, session) = RichSession();
        var replayer = CreateReplayer();
        var options = ReplayArtifactWorld.OptionsFor(session);

        var report = await replayer.ReplayAsync(world.Store, world.SessionId, new TwinFactory(publishCount: 5), options);

        Assert.That(report.Status, Is.EqualTo(ReplayStatus.Matched), report.DetailCode + ": " + Render(report.Diff));
        Assert.That(report.Verification.IsVerified, Is.True);
        Assert.That(report.Comparison!.Kind, Is.EqualTo(ComparisonOutcomeKind.Equal));
    }

    [Test]
    public async Task AnInjectedDivergenceStopsAtTheFirstNonEqualComparisonWithATypedDiff()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.SubmitAuto("r-2");
        world.Close();
        var session = world.SessionBytes();
        var plan = Plan(session);

        var replayer = CreateReplayer();
        var report = await replayer.ExecuteAsync(plan, new TwinFactory(publishCount: 7));

        Assert.That(report.Status, Is.EqualTo(ReplayStatus.Mismatched), "at " + report.StoppedAt + " detail=" + report.DetailCode + " " + Render(report.Diff));
        Assert.That(report.Comparison!.Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged));
        Assert.That(report.StoppedAt, Is.EqualTo(plan.Entries[0].Terminal!.Sequence), "stop-at-first: the earlier checkpoints compared Equal, nothing later ran");
        var entry = report.Diff!.Entries[0];
        Assert.That(entry.Path, Is.EqualTo("sources/inventory/count"));
        Assert.That(entry.DetailCode, Is.EqualTo("ValueMismatch"));
        Assert.That(entry.Recorded, Is.EqualTo("value:5"));
        Assert.That(entry.Actual, Is.EqualTo("value:7"));
    }

    [Test]
    public async Task ExactSessionModeHoldsOnASameBuildTwin()
    {
        var (_, session) = RichSession();
        var plan = Plan(session, ReplayMode.ExactSession);
        var replayer = CreateReplayer();
        var report = await replayer.ExecuteAsync(plan, new TwinFactory(publishCount: 5));

        Assert.That(report.Status, Is.EqualTo(ReplayStatus.Matched), "same build, same effects: every canonical Digest reproduces");
        Assert.That(report.Comparison!.Kind, Is.EqualTo(ComparisonOutcomeKind.Equal));
    }

    [Test]
    public async Task AReplayerIsStatelessAndReusableAcrossRuns()
    {
        var (_, session) = RichSession();
        var plan = Plan(session);
        var replayer = CreateReplayer();

        var first = await replayer.ExecuteAsync(plan, new TwinFactory(publishCount: 5));
        var second = await replayer.ExecuteAsync(plan, new TwinFactory(publishCount: 5));

        Assert.That(first.Status, Is.EqualTo(ReplayStatus.Matched));
        Assert.That(second.Status, Is.EqualTo(ReplayStatus.Matched));
    }

    [Test]
    public async Task AResolvedSecretReplaysAndASubstitutedOneStopsBeforeTheEntry()
    {
        var world = new ReplayArtifactWorld(sensitiveArgument: true, autoPublishCount: null);
        world.Open();
        world.SubmitAndComplete("r-secret", new InvocationPayload(ImmutableArray.CreateRange(new[] { new NamedField("token", FieldValue.Of("hunter2")) })));
        world.Close();
        var session = world.SessionBytes();

        var replayer = CreateReplayer();
        var faithfulPlan = Plan(session, secretResolver: new FixedSecretResolver("hunter2"));
        var faithful = await replayer.ExecuteAsync(faithfulPlan, new TwinFactory(publishCount: null, sensitiveArgument: true));
        Assert.That(faithful.Status, Is.EqualTo(ReplayStatus.Matched), faithful.DetailCode + ": " + Render(faithful.Diff));

        var substitutedPlan = Plan(session, secretResolver: new FixedSecretResolver("wrong"));
        var substituted = await replayer.ExecuteAsync(substitutedPlan, new TwinFactory(publishCount: null, sensitiveArgument: true));
        Assert.That(substituted.Status, Is.EqualTo(ReplayStatus.Mismatched));
        Assert.That(substituted.Comparison!.Kind, Is.EqualTo(ComparisonOutcomeKind.Diverged));
        Assert.That(substituted.Diff!.Entries[0].Actual, Is.EqualTo("SecretDigestMismatch"), "the resolved value re-digests against the recorded keyed digest BEFORE the entry executes");
        Assert.That(substituted.StoppedAt, Is.EqualTo(substitutedPlan.Entries[0].Admission.Sequence), "stopped before the affected entry: nothing was submitted");
    }

    [Test]
    public async Task APreCancelledEntryReplaysWithTheSyntheticToken()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAndCancelBeforeEffect("r-cancel");
        world.Close();
        var session = world.SessionBytes();
        var plan = Plan(session);
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.PreCancelled));

        var replayer = CreateReplayer();
        var report = await replayer.ExecuteAsync(plan, new TwinFactory(publishCount: 5));

        Assert.That(report.Status, Is.EqualTo(ReplayStatus.Matched), report.DetailCode + ": " + Render(report.Diff));
    }

    [Test]
    public async Task APlannedStopEndsTheRunWithItsVerdict()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.ReportExternal("external-effect");
        world.SubmitAuto("r-2");
        world.Close();
        var session = world.SessionBytes();
        var plan = Plan(session);
        Assert.That(plan.Stop, Is.Not.Null);

        var replayer = CreateReplayer();
        var report = await replayer.ExecuteAsync(plan, new TwinFactory(publishCount: 5));

        Assert.That(report.Status, Is.EqualTo(ReplayStatus.Refused));
        Assert.That(report.StopKind, Is.EqualTo(ReplayStopKind.Contamination));
        Assert.That(report.Comparison!.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        Assert.That(report.Comparison.IncomparableReason, Is.EqualTo(OutcomeReason.Contamination));
        Assert.That(report.StoppedAt, Is.EqualTo(plan.Stop!.Position));
    }

    [Test]
    public async Task UnreproducibleSatisfiedResolutionDegradesTheSession()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.ArmWait();
        world.PublishCount(5);
        world.Close();
        var session = world.SessionBytes();
        var plan = Plan(session);
        Assert.That(plan.Stop, Is.Null, "the recording itself is clean — only the twin cannot reproduce the satisfaction");

        var replayer = CreateReplayer();
        var report = await replayer.ExecuteAsync(plan, new TwinFactory(publishCount: null));

        Assert.That(report.Status, Is.EqualTo(ReplayStatus.Refused), "a satisfaction the twin cannot reproduce degrades the run instead of passing as Matched");
        Assert.That(report.Comparison!.Kind, Is.EqualTo(ComparisonOutcomeKind.Incomparable));
        var resolved = SessionReader.Read(session, ReplayArtifactWorld._limits).Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.PredicateResolved).Single();
        Assert.That(report.StoppedAt, Is.EqualTo(resolved.Sequence), "the run stops at the unreproducible E6b");
    }

    [Test]
    public async Task SatisfiedResolutionIsReevaluatedNotByteCompared()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.ArmWait();
        world.Close();
        var session = world.SessionBytes();
        var plan = Plan(session);

        var replayer = CreateReplayer();
        var report = await replayer.ExecuteAsync(plan, new TwinFactory(publishCount: 5));

        Assert.That(report.Status, Is.EqualTo(ReplayStatus.Matched), report.DetailCode + ": " + Render(report.Diff));
        Assert.That(report.StoppedAt, Is.Null, "the twin's witness bytes differ (a different instance and revision) — only the re-evaluated truth of the predicate matters");
    }

    [Test]
    public void IdleFrameReturnsFalseSoTheReplayerGraceWindowCountsDown()
    {
        var kernel = ReplayArtifactWorld.BuildKernel(null, sensitiveArgument: false, "twin-idle");
        kernel.Start(new ReplayArtifactWorld.AutoCompletingExecutor { Kernel = kernel });
        var environment = new TwinEnvironment(kernel);

        Assert.That(environment.Advance(), Is.False, "a frame that saw no remaining work returns false — the grace window counts down on this instead of spinning to the step limit");

        kernel.Submit(new InvocationRequest(ReplayArtifactWorld._invoke, TargetReference.ForKey("save"), InvocationPayload.Empty, new InvocationContext(ReplayArtifactWorld._agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()), new OperationId("r-1")));
        Assert.That(environment.Advance(), Is.True, "a frame with work reports it");
    }

    private sealed class CountingExecutor : ISideEffectExecutor
    {
        private ISideEffectCompletionSink? _sink;

        internal List<SideEffectRequest> Requests { get; } = new();

        public void Attach(ISideEffectCompletionSink completionSink) => _sink = completionSink;

        public void Detach() => _sink = null;

        public SideEffectResolution Execute(SideEffectRequest request)
        {
            Requests.Add(request);
            _sink!.ReportCompletion(new SideEffectCompletion(request.OperationId, SideEffectResolution.Succeeded(new CompletionEvidence(ReplayArtifactWorld.AppliedProfile, CompletionEvidenceKind.Applied)), continuations: null));
            return SideEffectResolution.Accepted();
        }

        public void RequestCancel(OperationId operationId) { }
    }

    private sealed class CountingTwinFactory : IReplayEnvironmentFactory
    {
        internal CountingExecutor Executor { get; } = new();

        public IReplayEnvironment Create(EvidenceCheckpoint opened, ISessionRecorder recorder)
        {
            var kernel = ReplayArtifactWorld.BuildKernel(recorder, sensitiveArgument: false, "twin-incarnation-1");
            kernel.Start(Executor);
            return new TwinEnvironment(kernel);
        }
    }

    [Test]
    public async Task ZeroEffectReplayDispatchesNoSideEffectOnTheTwin()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAndCancelBeforeEffect("r-cancel");
        world.Close();
        var session = world.SessionBytes();
        var plan = Plan(session);
        Assert.That(plan.Entries[0].Kind, Is.EqualTo(ReplayEntryKind.PreCancelled));

        var factory = new CountingTwinFactory();
        var replayer = CreateReplayer();
        var report = await replayer.ExecuteAsync(plan, factory);

        Assert.That(report.Status, Is.EqualTo(ReplayStatus.Matched), report.DetailCode + ": " + Render(report.Diff));
        Assert.That(factory.Executor.Requests, Is.Empty, "a zero-effect entry never reaches the twin's executor");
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
