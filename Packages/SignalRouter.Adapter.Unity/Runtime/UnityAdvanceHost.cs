using System;
using System.Diagnostics.CodeAnalysis;
using UnityKits.SignalRouter.AdapterSdk;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public sealed class UnityAdvanceHost : IAdvanceHost
    {
        private const int TurnsPerPhase = 64;

        private readonly IMonotonicClock _clock;
        private readonly IUnityEffectFrameHooks _hooks;
        private readonly int _pumpDeadlineMilliseconds;
        private IAdvanceable _kernel;
        private long _logicalNow;
        private bool _frameOpen;

        public UnityAdvanceHost(IMonotonicClock clock, IUnityEffectFrameHooks hooks = null, int pumpDeadlineMilliseconds = 4)
        {
            this._clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this._hooks = hooks;
            if (pumpDeadlineMilliseconds < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(pumpDeadlineMilliseconds), "The pump deadline is at least one millisecond.");
            }

            this._pumpDeadlineMilliseconds = pumpDeadlineMilliseconds;
        }

        public LogicalTime LogicalNow => new LogicalTime(_logicalNow);

        public bool LastFrameHadWork { get; private set; }

        public bool FrameOpen => _frameOpen;

        [SuppressMessage("Naming", "CA1725", Justification = "引数名は具象クラスの公開 API の一部（名前付き引数と ArgumentNullException.ParamName）であり、互換を保つためインターフェース側の名前には合わせない。")]
        public void Attach(IAdvanceable pumpable) => _kernel = pumpable ?? throw new ArgumentNullException(nameof(pumpable));

        public void Detach() => _kernel = null;

        public void DriveFrame()
        {
            DriveUpdatePhase();
            DriveLateUpdatePhase();
        }

        public void DriveUpdatePhase()
        {
            if (_frameOpen)
            {
                throw new InvalidOperationException("A frame is already open; drive the LateUpdate phase before beginning another frame.");
            }

            _frameOpen = true;
            _logicalNow++;
            LastFrameHadWork = false;
            if (_hooks != null)
            {
                _hooks.OnFrameBegin();
            }

            AdvancePhase(FramePhase.Update);
        }

        public void DriveLateUpdatePhase()
        {
            if (!_frameOpen)
            {
                throw new InvalidOperationException("No frame is open; drive the Update phase before the LateUpdate phase.");
            }

            AdvancePhase(FramePhase.LateUpdate);
            _frameOpen = false;
        }

        private void AdvancePhase(FramePhase phase)
        {
            var pumpable = _kernel ?? throw new InvalidOperationException("The pump host is not attached.");
            var deadline = _clock.Now + UnityMonotonicClock.MillisecondsToTicks(_pumpDeadlineMilliseconds);
            var report = pumpable.Advance(new AdvanceBudget(TurnsPerPhase, deadline, new LogicalTime(_logicalNow), phase));
            LastFrameHadWork |= report.WorkRemaining || report.AwaitingAdapterCompletion;

            if (_hooks != null)
            {
                _hooks.OnPhaseCompleted(phase);
            }
        }
    }
}
