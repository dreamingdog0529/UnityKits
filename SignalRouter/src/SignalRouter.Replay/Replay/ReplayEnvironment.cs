using System;
using UnityKits.SignalRouter.Contracts;
using UnityKits.SignalRouter.Kernel;

namespace UnityKits.SignalRouter.Replay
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
