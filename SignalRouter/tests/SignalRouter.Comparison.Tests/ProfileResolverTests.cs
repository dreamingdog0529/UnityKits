using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Comparison.Tests;

public sealed class ProfileResolverTests
{
    private static readonly ViewContractRef _recordView = new(new ViewContractId("record-standard"), new ContractVersion(1, 0));

    private static ReplayComparisonProfile Profile(string id, ContractVersion version, ContractVersion[]? projectableFrom = null)
    {
        return new ReplayComparisonProfile(new ReplayComparisonProfileRef(new ReplayComparisonProfileId(id), version), _recordView, "root", new RedactionPolicyId("default-redaction"), ReplayComparisonProfile.MatchByAuthorKey, ImmutableArray<ComparedNodeRule>.Empty, ImmutableArray<ComparedSourceRule>.Empty, ImmutableArray<ItemKeyRule>.Empty, ImmutableArray<CollectionRule>.Empty, ImmutableArray<NormalizationRule>.Empty, requireCompleteForScope: true, ImmutableArray<ExtensionPolicy>.Empty, projectableFrom == null ? ImmutableArray<ContractVersion>.Empty : ImmutableArray.CreateRange(projectableFrom));
    }

    private sealed class ProjectToSupported : IProfileMigration
    {
        private readonly ReplayComparisonProfile _target;

        internal ProjectToSupported(ReplayComparisonProfile target)
        {
            this._target = target;
        }

        public ReplayComparisonProfile Project(ReplayComparisonProfile recorded) => _target;
    }

    private sealed class ProjectToWrongVersion : IProfileMigration
    {
        public ReplayComparisonProfile Project(ReplayComparisonProfile recorded) => recorded;
    }

    [Test]
    public void TheSameVersionResolvesToTheArtifactDocument()
    {
        var recorded = Profile("strict", new ContractVersion(1, 0));
        var supported = Profile("strict", new ContractVersion(1, 0));
        var resolution = ProfileResolver.Resolve(recorded, supported, new ComparisonVocabulary());
        Assert.That(resolution.IsResolved, Is.True);
        Assert.That(resolution.IncomparableReason, Is.Null);
        Assert.That(resolution.Effective, Is.SameAs(recorded), "the embedded document is authoritative — registry drift never rewrites a recording");
    }

    [Test]
    public void ADifferentProfileIdIsUnsupported()
    {
        var resolution = ProfileResolver.Resolve(Profile("other", new ContractVersion(1, 0)), Profile("strict", new ContractVersion(1, 0)), new ComparisonVocabulary());
        Assert.That(resolution.IsResolved, Is.False);
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.UnsupportedProfileVersion));
        Assert.That(resolution.Effective, Is.Null);
    }

    [Test]
    public void ANewerRecordedVersionIsUnsupported()
    {
        var resolution = ProfileResolver.Resolve(Profile("strict", new ContractVersion(3, 0)), Profile("strict", new ContractVersion(2, 0), new[] { new ContractVersion(1, 0) }), new ComparisonVocabulary());
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.UnsupportedProfileVersion));
    }

    [Test]
    public void AnUndeclaredOlderVersionIsUnsupported()
    {
        var resolution = ProfileResolver.Resolve(Profile("strict", new ContractVersion(1, 0)), Profile("strict", new ContractVersion(2, 0)), new ComparisonVocabulary());
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.UnsupportedProfileVersion));
    }

    [Test]
    public void ADeclaredVersionWithoutARegisteredMigrationIsMissingMigration()
    {
        var resolution = ProfileResolver.Resolve(Profile("strict", new ContractVersion(1, 0)), Profile("strict", new ContractVersion(2, 0), new[] { new ContractVersion(1, 0) }), new ComparisonVocabulary());
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.MissingMigration));
    }

    [Test]
    public void ARegisteredMigrationProjectsOntoTheSupportedVersion()
    {
        var recorded = Profile("strict", new ContractVersion(1, 0));
        var supported = Profile("strict", new ContractVersion(2, 0), new[] { new ContractVersion(1, 0) });
        var vocabulary = new ComparisonVocabulary();
        vocabulary.RegisterMigration(recorded.Reference, new ProjectToSupported(supported));

        var resolution = ProfileResolver.Resolve(recorded, supported, vocabulary);
        Assert.That(resolution.IsResolved, Is.True);
        Assert.That(resolution.Effective!.Reference, Is.EqualTo(supported.Reference));
    }

    [Test]
    public void AMigrationAnsweringTheWrongVersionIsMissingMigration()
    {
        var recorded = Profile("strict", new ContractVersion(1, 0));
        var supported = Profile("strict", new ContractVersion(2, 0), new[] { new ContractVersion(1, 0) });
        var vocabulary = new ComparisonVocabulary();
        vocabulary.RegisterMigration(recorded.Reference, new ProjectToWrongVersion());

        var resolution = ProfileResolver.Resolve(recorded, supported, vocabulary);
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.MissingMigration));
    }
}
