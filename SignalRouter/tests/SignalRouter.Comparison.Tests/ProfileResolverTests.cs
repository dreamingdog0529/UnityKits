using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Comparison.Tests;

public sealed class ProfileResolverTests
{
    private static readonly string[] _fromV1 = new[] { "1.0" };

    private static ReplayComparisonProfile Profile(string id, string version, string[]? projectableFrom = null) =>
        new(
            id,
            version,
            "record-standard",
            ContractGrammar.DefaultVersion,
            "root",
            "default-redaction",
            ReplayComparisonProfile.MatchByAuthorKey,
            ImmutableArray<ComparedNodeRule>.Empty,
            ImmutableArray<ComparedSourceRule>.Empty,
            ImmutableArray<ItemKeyRule>.Empty,
            ImmutableArray<CollectionRule>.Empty,
            ImmutableArray<NormalizationRule>.Empty,
            requireCompleteForScope: true,
            ImmutableArray<ExtensionPolicy>.Empty,
            projectableFrom == null ? ImmutableArray<string>.Empty : ImmutableArray.CreateRange(projectableFrom)
        );

    private sealed class ProjectToSupported : IProfileMigration
    {
        private readonly ReplayComparisonProfile _target;

        internal ProjectToSupported(string sourceProfileId, string sourceVersion, ReplayComparisonProfile target)
        {
            SourceProfileId = sourceProfileId;
            SourceVersion = sourceVersion;
            _target = target;
        }

        public string SourceProfileId { get; }

        public string SourceVersion { get; }

        public ReplayComparisonProfile Project(ReplayComparisonProfile recorded) => _target;
    }

    private sealed class ProjectToWrongVersion : IProfileMigration
    {
        internal ProjectToWrongVersion(string sourceProfileId, string sourceVersion)
        {
            SourceProfileId = sourceProfileId;
            SourceVersion = sourceVersion;
        }

        public string SourceProfileId { get; }

        public string SourceVersion { get; }

        public ReplayComparisonProfile Project(ReplayComparisonProfile recorded) => recorded;
    }

    [Test]
    public void TheSameVersionResolvesToTheSessionDocument()
    {
        var recorded = Profile("strict", "1.0");
        var supported = Profile("strict", "1.0");
        var resolution = ProfileResolver.Resolve(recorded, supported);
        Assert.That(resolution.IsResolved, Is.True);
        Assert.That(resolution.IncomparableReason, Is.Null);
        Assert.That(resolution.Effective, Is.SameAs(recorded), "the embedded document is authoritative — registry drift never rewrites a recording");
    }

    [Test]
    public void ADifferentProfileIdIsUnsupported()
    {
        var resolution = ProfileResolver.Resolve(Profile("other", "1.0"), Profile("strict", "1.0"));
        Assert.That(resolution.IsResolved, Is.False);
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.UnsupportedProfileVersion));
        Assert.That(resolution.Effective, Is.Null);
    }

    [Test]
    public void ANewerRecordedVersionIsUnsupported()
    {
        var resolution = ProfileResolver.Resolve(Profile("strict", "3.0"), Profile("strict", "2.0", _fromV1));
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.UnsupportedProfileVersion));
    }

    [Test]
    public void AnUndeclaredOlderVersionIsUnsupported()
    {
        var resolution = ProfileResolver.Resolve(Profile("strict", "1.0"), Profile("strict", "2.0"));
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.UnsupportedProfileVersion));
    }

    [Test]
    public void ADeclaredVersionWithoutARegisteredMigrationIsMissingMigration()
    {
        var resolution = ProfileResolver.Resolve(Profile("strict", "1.0"), Profile("strict", "2.0", _fromV1));
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.MissingMigration));
    }

    [Test]
    public void ARegisteredMigrationProjectsOntoTheSupportedVersion()
    {
        var recorded = Profile("strict", "1.0");
        var supported = Profile("strict", "2.0", _fromV1);
        var migrations = new IProfileMigration[] { new ProjectToSupported(recorded.ProfileId, recorded.Version, supported) };

        var resolution = ProfileResolver.Resolve(recorded, supported, migrations);
        Assert.That(resolution.IsResolved, Is.True);
        Assert.That(resolution.Effective!.ProfileId, Is.EqualTo(supported.ProfileId));
        Assert.That(resolution.Effective.Version, Is.EqualTo(supported.Version));
    }

    [Test]
    public void AMigrationAnsweringTheWrongVersionIsMissingMigration()
    {
        var recorded = Profile("strict", "1.0");
        var supported = Profile("strict", "2.0", _fromV1);
        var migrations = new IProfileMigration[] { new ProjectToWrongVersion(recorded.ProfileId, recorded.Version) };

        var resolution = ProfileResolver.Resolve(recorded, supported, migrations);
        Assert.That(resolution.IncomparableReason, Is.EqualTo(OutcomeReason.MissingMigration));
    }
}
