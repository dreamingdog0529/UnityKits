using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceReplayEnvironmentFactory : IReplayEnvironmentFactory
    {
        public IReplayEnvironment Create(EvidenceCut opened, IEvidenceCoordinator evidence)
        {
            if (opened == null)
            {
                throw new ArgumentNullException(nameof(opened));
            }

            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            return new ReferenceReplayEnvironment(ReferenceAdapterHost.Create(decorateExecutor: null, evidence));
        }

        private sealed class ReferenceReplayEnvironment : IReplayEnvironment
        {
            private readonly ReferenceAdapterHost _host;

            internal ReferenceReplayEnvironment(ReferenceAdapterHost host)
            {
                this._host = host;
            }

            public KernelRuntime Runtime => _host.Runtime;

            public bool Advance()
            {
                _host.AdvanceHost.DriveFrames(1);
                return _host.AdvanceHost.LastFrameHadWork;
            }

            public void AdvanceAdmissionOnly()
            {
                _host.Runtime.Advance(new AdvanceBudget(1, long.MaxValue, _host.AdvanceHost.LogicalNow, FramePhase.Update));
            }

            public void Dispose() => _host.TearDown();
        }
    }
}
