using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public enum InteractionOutcome
    {
        Succeeded,

        Rejected,

        Faulted,

        Cancelled,

        OutcomeUnknown,
    }

    public enum PredicateResolution
    {
        Satisfied,
        TimedOut,
        Cancelled,
        Faulted,
        Unknown,
    }

    public enum PostconditionResult
    {
        Satisfied,
        False,
        TimedOut,
        Unknown,
    }

    public enum CancellationPhase
    {
        BeforeEffect,
        DuringEffect,
        AfterEffect,
    }

    public enum RecordingControlOutcome
    {
        Succeeded,
        Failed,
    }
}
