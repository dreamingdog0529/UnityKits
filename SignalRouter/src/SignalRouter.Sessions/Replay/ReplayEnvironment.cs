using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    public interface IReplayEnvironment : IDisposable
    {
        KernelRuntime Runtime { get; }

        bool Advance();

        void AdvanceAdmissionOnly();
    }

    public interface IReplayEnvironmentFactory
    {
        IReplayEnvironment Create(EvidenceCut opened, IEvidenceCoordinator evidence);
    }

    public interface ISecretReferenceResolver
    {
        bool CanResolve(SecretReference reference);

        bool TryResolve(SecretReference reference, ArgumentDigest expectedDigest, out FieldValue value);
    }
}
