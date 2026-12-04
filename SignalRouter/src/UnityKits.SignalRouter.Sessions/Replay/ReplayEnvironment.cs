using System;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    public interface IReplayEnvironment : IDisposable
    {
        SignalRouterKernel Kernel { get; }

        bool Advance();

        void AdvanceAdmissionOnly();
    }

    public interface IReplayEnvironmentFactory
    {
        IReplayEnvironment Create(EvidenceCheckpoint opened, ISessionRecorder recorder);
    }

    public interface ISecretReferenceResolver
    {
        bool CanResolve(SecretReference reference);

        bool TryResolve(SecretReference reference, Digest expectedDigest, out FieldValue value);
    }
}
