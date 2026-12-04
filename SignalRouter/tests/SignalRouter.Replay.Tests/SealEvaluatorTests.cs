using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Replay.Tests;

public sealed class SealEvaluatorTests
{
    private static readonly long[] _missingAssertion = new long[] { 9999 };

    private sealed class ResolvingSecretResolver : ISecretReferenceResolver
    {
        public bool CanResolve(SecretReference reference) => true;

        public bool TryResolve(SecretReference reference, Digest expectedDigest, out FieldValue value)
        {
            value = FieldValue.Of("hunter2");
            return true;
        }
    }

    private static SessionReplayer CreateReplayer() => new(new DeterministicStateCodec());

    private static ImmutableArray<long> AssertionSequences(byte[] session)
    {
        var reading = SessionReader.Read(session, ReplayArtifactWorld._limits);
        var sequences = new List<long>();
        foreach (var checkpoint in reading.Checkpoints)
        {
            if (checkpoint.Kind == CheckpointKind.AssertionEvaluated)
            {
                sequences.Add(checkpoint.Sequence);
            }
        }

        return ImmutableArray.CreateRange(sequences);
    }

    private static ReplayPlan Inspect(byte[] session, IReadOnlyList<long>? required = null, ISecretReferenceResolver? secretResolver = null) =>
        CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session, secretResolver: secretResolver, requiredAssertions: required));

    [Test]
    public void ACleanRecordingWithItsRequiredAssertionVerifies()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.EvaluateAssertion();
        world.Close();

        var session = world.SessionBytes();
        var plan = Inspect(session, AssertionSequences(session));
        Assert.That(plan.Verification.IsVerified, Is.True, plan.Verification.FailureCode);
    }

    [Test]
    public void ATornSessionFailsTheCompletedCondition()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.Close();
        var session = world.SessionBytes();
        var torn = new byte[session.Length - 3];
        Array.Copy(session, torn, torn.Length);

        var plan = CreateReplayer().Inspect(torn, ReplayArtifactWorld.OptionsFor(session));
        Assert.That(plan.Verification.IsVerified, Is.False);
        Assert.That(plan.Verification.FailureCode, Is.EqualTo("NotCompleted"));
    }

    [Test]
    public void AContaminatedRecordingFailsStrictEligibility()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.ReportExternal("external-effect");
        world.SubmitAuto("r-2");
        world.Close();

        var plan = Inspect(world.SessionBytes());
        Assert.That(plan.Verification.IsVerified, Is.False);
        Assert.That(plan.Verification.FailureCode, Is.EqualTo("StrictIneligible"));
    }

    [Test]
    public void AMissingRequiredAssertionFailsTheAssertionCondition()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.Close();

        var plan = Inspect(world.SessionBytes(), _missingAssertion);
        Assert.That(plan.Verification.IsVerified, Is.False);
        Assert.That(plan.Verification.FailureCode, Is.EqualTo("RequiredAssertionNotSatisfied"));
    }

    [Test]
    public void ARequiredAssertionThatEvaluatedFalseFailsTheAssertionCondition()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 3);
        world.Open();
        world.SubmitAuto("r-pub");
        world.EvaluateAssertion();
        world.Close();

        var session = world.SessionBytes();
        var plan = Inspect(session, AssertionSequences(session));
        Assert.That(plan.Verification.IsVerified, Is.False);
        Assert.That(plan.Verification.FailureCode, Is.EqualTo("RequiredAssertionNotSatisfied"));
    }

    [Test]
    public void ANonRequiredFalseAssertionDoesNotBlockVerification()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.EvaluateAssertion();
        world.PublishCount(10);
        world.EvaluateAssertion();
        world.Close();

        var session = world.SessionBytes();
        var e8s = AssertionSequences(session);
        Assert.That(e8s.Length, Is.EqualTo(2));

        var plan = Inspect(session, new[] { e8s[0] });
        Assert.That(plan.Verification.IsVerified, Is.True, plan.Verification.FailureCode);
    }

    [Test]
    public void AContractDriftFailsThePreflightCondition()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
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
        Assert.That(plan.Verification.IsVerified, Is.False);
        Assert.That(plan.Verification.FailureCode, Is.EqualTo("ContractPreflight"));
    }

    [Test]
    public void AnUntrustedSessionIsRefusedNotVerified()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.Close();
        var session = world.SessionBytes();

        var plan = CreateReplayer().Inspect(session, ReplayArtifactWorld.OptionsFor(session, provenance: SessionProvenance.Untrusted));
        Assert.That(plan.Verification.IsVerified, Is.False);
        Assert.That(plan.Verification.FailureCode, Is.EqualTo(ReplayRefusalCodes.UntrustedProvenance));
        Assert.That(plan.Refusal!.Code, Is.EqualTo(ReplayRefusalCodes.UntrustedProvenance));
    }

    [Test]
    public void ASecretBearingRecordingVerifiesWhenSecretsAreResolvable()
    {
        var world = new ReplayArtifactWorld(sensitiveArgument: true);
        world.Open();
        world.SubmitAndComplete("r-secret", new InvocationPayload(ImmutableArray.Create(new NamedField("token", FieldValue.Of("hunter2")))));
        world.Close();
        var session = world.SessionBytes();

        var unresolvable = Inspect(session);
        Assert.That(unresolvable.RequiredSecrets.Count, Is.EqualTo(1));
        Assert.That(unresolvable.Verification.IsVerified, Is.False);
        Assert.That(unresolvable.Verification.FailureCode, Is.EqualTo("StrictIneligible"));

        var resolvable = Inspect(session, secretResolver: new ResolvingSecretResolver());
        Assert.That(resolvable.RequiredSecrets.Count, Is.EqualTo(1));
        Assert.That(resolvable.Verification.IsVerified, Is.True, resolvable.Verification.FailureCode);
    }

    [Test]
    public void ADuringEffectCancellationFailsStrictEligibilityAndPlansItsStop()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitWithoutCompleting("r-cancel");
        world.Kernel.Cancel(new OperationId("r-cancel"));
        world.CompleteCancelled();
        world.Close();
        var session = world.SessionBytes();

        var plan = Inspect(session);
        Assert.That(plan.Stop!.Kind, Is.EqualTo(ReplayStopKind.CancellationTiming));
        Assert.That(plan.Stop.DetailCode, Is.EqualTo(OutcomeReason.CancellationTiming.Value));
        Assert.That(plan.Verification.IsVerified, Is.False);
        Assert.That(plan.Verification.FailureCode, Is.EqualTo("StrictIneligible"));
    }
}
