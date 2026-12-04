using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    public interface IValueNormalizer
    {
        string Code { get; }

        FieldValue Normalize(FieldValue value);
    }

    public interface IProfileMigration
    {
        string SourceProfileId { get; }

        string SourceVersion { get; }

        ReplayComparisonProfile Project(ReplayComparisonProfile recorded);
    }
}
