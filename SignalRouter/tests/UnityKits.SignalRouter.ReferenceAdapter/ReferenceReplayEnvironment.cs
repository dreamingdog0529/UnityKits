using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceReplayEnvironmentFactory : IReplayEnvironmentFactory
    {
        public IReplayEnvironment Create(EvidenceCheckpoint opened, ISessionRecorder recorder)
        {
            if (opened == null)
            {
                throw new ArgumentNullException(nameof(opened));
            }

            if (recorder == null)
            {
                throw new ArgumentNullException(nameof(recorder));
            }

            return new ReferenceReplayEnvironment(ReferenceAdapterHost.Create(decorateExecutor: null, recorder));
        }

        private sealed class ReferenceReplayEnvironment : IReplayEnvironment
        {
            private readonly ReferenceAdapterHost _host;

            internal ReferenceReplayEnvironment(ReferenceAdapterHost host)
            {
                _host = host;
            }

            public SignalRouterKernel Kernel => _host.Kernel;

            public bool Advance()
            {
                _host.AdvanceHost.DriveFrames(1);
                return _host.AdvanceHost.LastFrameHadWork;
            }

            public void AdvanceAdmissionOnly()
            {
                _host.Kernel.Advance(new AdvanceBudget(1, long.MaxValue, _host.AdvanceHost.LogicalNow, FramePhase.Update));
            }

            public void Dispose() => _host.TearDown();
        }
    }
}
