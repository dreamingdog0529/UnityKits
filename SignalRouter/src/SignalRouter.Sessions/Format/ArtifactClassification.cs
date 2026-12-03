using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions
{
    public sealed class ArtifactClassification
    {
        public ArtifactClassification(RecordingOutcome outcome, ImmutableArray<InteractionClassification> interactions, ImmutableArray<RuleViolation> violations, ClosureCheckResult closure, ImmutableArray<StaticReplayHazard> replayHazards)
        {
            Outcome = outcome;
            Interactions = interactions;
            Violations = violations;
            Closure = closure;
            ReplayHazards = replayHazards;
        }

        public RecordingOutcome Outcome { get; }

        public ImmutableArray<InteractionClassification> Interactions { get; }

        public ImmutableArray<RuleViolation> Violations { get; }

        public ClosureCheckResult Closure { get; }

        public ImmutableArray<StaticReplayHazard> ReplayHazards { get; }
    }
}
