using System;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;
using SignalRouter.Kernel;
using SignalRouter.Replay;

namespace SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceReplayEnvironmentFactory : IReplayEnvironmentFactory
    {
        public IReplayEnvironment Create(RecordingOpened opened, IEvidenceCoordinator evidence)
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
                _host.PumpHost.DriveFrames(1);
                return _host.PumpHost.LastFrameHadWork;
            }

            public void AdvanceAdmissionOnly()
            {
                _host.Runtime.Pump(new PumpBudget(1, long.MaxValue, _host.PumpHost.LogicalNow, FramePhase.Update));
            }

            public void Dispose() => _host.TearDown();
        }
    }
}
