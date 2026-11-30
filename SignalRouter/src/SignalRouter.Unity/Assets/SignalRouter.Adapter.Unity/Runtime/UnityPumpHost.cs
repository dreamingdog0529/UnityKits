using System;
using SignalRouter.AdapterSdk;

namespace SignalRouter.Adapter.Unity
{
    public sealed class UnityPumpHost : IPumpHost
    {
        private const int TurnsPerPhase = 64;

        private readonly IMonotonicClock _clock;
        private readonly IUnityEffectFrameHooks _hooks;
        private readonly int _pumpDeadlineMilliseconds;
        private IPumpable _kernel;
        private long _logicalNow;
        private bool _frameOpen;

        // 締め切りはストップウォッチの tick で計算するので、注入される時計は
        // ストップウォッチベースであることを想定しています（UnityMonotonicClock）。
        public UnityPumpHost(
            IMonotonicClock clock,
            IUnityEffectFrameHooks hooks = null,
            int pumpDeadlineMilliseconds = 4
        )
        {
            this._clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this._hooks = hooks;
            if (pumpDeadlineMilliseconds < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(pumpDeadlineMilliseconds),
                    "The pump deadline is at least one millisecond."
                );
            }

            this._pumpDeadlineMilliseconds = pumpDeadlineMilliseconds;
        }

        public LogicalTime LogicalNow => new LogicalTime(_logicalNow);

        public bool LastFrameHadWork { get; private set; }

        public bool FrameOpen => _frameOpen;

        public void Attach(IPumpable pumpable) =>
            _kernel = pumpable ?? throw new ArgumentNullException(nameof(pumpable));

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
                throw new InvalidOperationException(
                    "A frame is already open; drive the LateUpdate phase before beginning another frame."
                );
            }

            _frameOpen = true;
            _logicalNow++;
            LastFrameHadWork = false;
            if (_hooks != null)
            {
                _hooks.OnFrameBegin();
            }

            PumpPhase(FramePhase.Update);
        }

        public void DriveLateUpdatePhase()
        {
            if (!_frameOpen)
            {
                throw new InvalidOperationException(
                    "No frame is open; drive the Update phase before the LateUpdate phase."
                );
            }

            PumpPhase(FramePhase.LateUpdate);
            _frameOpen = false;
        }

        private void PumpPhase(FramePhase phase)
        {
            var pumpable = _kernel
                ?? throw new InvalidOperationException("The pump host is not attached.");
            var deadline =
                _clock.Now + UnityMonotonicClock.MillisecondsToTicks(_pumpDeadlineMilliseconds);
            var report = pumpable.Pump(
                new PumpBudget(TurnsPerPhase, deadline, new LogicalTime(_logicalNow), phase)
            );
            LastFrameHadWork |= report.WorkRemaining || report.AwaitingAdapterCompletion;

            // このフェーズでのフレームの仕事は、pump が戻った後に走ります：
            // 採用された効果が適用され（フェンスフェーズでは FrameCommitted も報告され）、
            // それは dispatch した pump が終わってからだけです。
            if (_hooks != null)
            {
                _hooks.OnPhaseCompleted(phase);
            }
        }
    }
}
