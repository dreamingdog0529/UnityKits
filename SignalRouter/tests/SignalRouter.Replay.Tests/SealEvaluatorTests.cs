using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Replay.Tests;

public sealed class SealEvaluatorTests
{
    private static ReplayAllowlist AllowlistFor(byte[] artifact)
    {
        var reading = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits);
        var opened = (EvidenceCut)reading.Cuts[0];
        return new ReplayAllowlist(opened.CompletionBindings, opened.StateSourceContracts, ImmutableArray.CreateRange(new[] { new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, ReplayArtifactWorld.CountIsFiveDefinition()) }), ReplayArtifactWorld.Profile());
    }

    private static ImmutableArray<EvidenceSequence> E8Sequences(byte[] artifact)
    {
        var reading = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits);
        var sequences = new System.Collections.Generic.List<EvidenceSequence>();
        foreach (var cut in reading.Cuts)
        {
            if (cut.Kind == EvidenceCutKind.AssertionEvaluated)
            {
                sequences.Add(cut.Sequence);
            }
        }

        return ImmutableArray.CreateRange(sequences);
    }

    private static SealEvaluation Evaluate(byte[] artifact, ImmutableArray<EvidenceSequence>? required = null)
    {
        return SealEvaluator.Evaluate(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), new ReplayTrustOptions(ArtifactProvenance.Trusted), required ?? ImmutableArray<EvidenceSequence>.Empty);
    }

    [Test]
    public void ACleanRecordingWithItsRequiredAssertionSeals()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.EvaluateAssertion(); // count == 5 なので、Satisfied の E8 です
        world.Close();

        var artifact = world.Artifact();
        var evaluation = Evaluate(artifact, E8Sequences(artifact));
        Assert.That(evaluation.IsSealable, Is.True, evaluation.FailedCondition);
    }

    [Test]
    public void ATornArtifactFailsTheCompletedCondition()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.Close();
        var artifact = world.Artifact();
        var torn = new byte[artifact.Length - 3];
        System.Array.Copy(artifact, torn, torn.Length);

        var evaluation = Evaluate(torn);
        Assert.That(evaluation.IsSealable, Is.False);
        Assert.That(evaluation.FailedCondition, Is.EqualTo(SealConditions.NotCompleted));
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

        var evaluation = Evaluate(world.Artifact());
        Assert.That(evaluation.IsSealable, Is.False);
        Assert.That(evaluation.FailedCondition, Is.EqualTo(SealConditions.StrictIneligible), "a case known in advance to be unreplayable is not a test (verification.md §5.2)");
    }

    [Test]
    public void AMissingRequiredAssertionFailsTheAssertionCondition()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub");
        world.Close(); // E8 がまったくないケースです

        var evaluation = Evaluate(world.Artifact(), ImmutableArray.CreateRange(new[] { new EvidenceSequence(9999) }));
        Assert.That(evaluation.IsSealable, Is.False);
        Assert.That(evaluation.FailedCondition, Is.EqualTo(SealConditions.RequiredAssertionNotSatisfied));
    }

    [Test]
    public void ARequiredAssertionThatEvaluatedFalseFailsTheAssertionCondition()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 3);
        world.Open();
        world.SubmitAuto("r-pub"); // count が 3 になります
        world.EvaluateAssertion(); // count == 5 なので、False の E8 です
        world.Close();

        var artifact = world.Artifact();
        var evaluation = Evaluate(artifact, E8Sequences(artifact));
        Assert.That(evaluation.IsSealable, Is.False);
        Assert.That(evaluation.FailedCondition, Is.EqualTo(SealConditions.RequiredAssertionNotSatisfied), "a required assertion must have evaluated Satisfied (§5.2)");
    }

    [Test]
    public void ANonRequiredFalseAssertionDoesNotBlockTheSeal()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.SubmitAuto("r-pub"); // count が 5 になります
        world.EvaluateAssertion(); // count == 5 なので、Satisfied の E8 です
        world.SubmitAuto("r-pub-2"); // count が 10 になります
        world.EvaluateAssertion(); // count == 5 なので False の E8 ですが、必須ではありません
        world.Close();

        var artifact = world.Artifact();
        var e8s = E8Sequences(artifact);
        Assert.That(e8s.Length, Is.EqualTo(2));

        var evaluation = Evaluate(artifact, ImmutableArray.CreateRange(new[] { e8s[0] }));
        Assert.That(evaluation.IsSealable, Is.True, evaluation.FailedCondition);
    }

    [Test]
    public void AContractDriftFailsThePreflightCondition()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.PublishCount(5);
        world.EvaluateAssertion();
        world.Close();
        var artifact = world.Artifact();

        var reading = ArtifactReader.Read(artifact, ReplayArtifactWorld._limits);
        var opened = (EvidenceCut)reading.Cuts[0];
        var drifted = new ReplayAllowlist(opened.CompletionBindings, opened.StateSourceContracts, ImmutableArray.CreateRange(new[] { new PredicateAllowlistEntry(ReplayArtifactWorld._countIsFive, new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/inventory/count"), ComparisonOperator.Eq, PredicateOperand.Of(6L))) }))) }), ReplayArtifactWorld.Profile());

        var evaluation = SealEvaluator.Evaluate(artifact, ReplayArtifactWorld._limits, drifted, new ComparisonVocabulary(), new ReplayTrustOptions(ArtifactProvenance.Trusted), ImmutableArray<EvidenceSequence>.Empty);
        Assert.That(evaluation.FailedCondition, Is.EqualTo(SealConditions.ContractPreflight));
    }

    [Test]
    public void AnUntrustedArtifactIsRefusedNotSealed()
    {
        var world = new ReplayArtifactWorld(autoPublishCount: 5);
        world.Open();
        world.Close();
        var evaluation = SealEvaluator.Evaluate(world.Artifact(), ReplayArtifactWorld._limits, AllowlistFor(world.Artifact()), new ComparisonVocabulary(), new ReplayTrustOptions(ArtifactProvenance.Untrusted), ImmutableArray<EvidenceSequence>.Empty);
        Assert.That(evaluation.FailedCondition, Is.EqualTo(SealConditions.ArtifactRefused));
    }

    [Test]
    public void ASecretBearingRecordingStillSeals()
    {
        var world = new ReplayArtifactWorld(sensitiveArgument: true);
        world.Open();
        world.SubmitAndComplete("r-secret", new InvocationPayload(ImmutableArray.CreateRange(new[] { new NamedField("token", FieldValue.Of("hunter2")) })));
        world.Close();

        var evaluation = Evaluate(world.Artifact());
        Assert.That(evaluation.IsSealable, Is.True, evaluation.FailedCondition);
    }

    [Test]
    public void ADuringEffectCancellationFailsStrictEligibilityAndPlansItsStop()
    {
        var world = new ReplayArtifactWorld();
        world.Open();
        world.SubmitWithoutCompleting("r-cancel");
        world.Runtime.Control.RequestCancel(new RequestId("r-cancel"));
        world.CompleteCancelled();
        world.Close();
        var artifact = world.Artifact();

        var scan = ReplayPreScan.Scan(artifact, ReplayArtifactWorld._limits, AllowlistFor(artifact), new ComparisonVocabulary(), null, new ReplayTrustOptions(ArtifactProvenance.Trusted));
        Assert.That(scan.Plan!.Stop!.Kind, Is.EqualTo(ReplayStopKind.CancellationTiming));
        Assert.That(scan.Plan.Stop.Incomparability, Is.EqualTo((OutcomeReason?)OutcomeReason.CancellationTiming));

        Assert.That(Evaluate(artifact).FailedCondition, Is.EqualTo(SealConditions.StrictIneligible));
    }
}
