using System;
using SignalRouter.Contracts;
using SignalRouter.Kernel;

namespace SignalRouter.Replay
{
    public interface IReplayEnvironment : IDisposable
    {
        KernelRuntime Runtime { get; }

        bool Advance();

        void AdvanceAdmissionOnly();
    }

    public interface IReplayEnvironmentFactory
    {
        IReplayEnvironment Create(RecordingOpened opened, IEvidenceCoordinator evidence);
    }

    public interface ISecretReferenceResolver
    {
        bool CanResolve(SecretReference reference);

        bool TryResolve(
            SecretReference reference,
            ArgumentDigest expectedDigest,
            out FieldValue value
        );
    }
}
