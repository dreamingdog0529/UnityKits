using System;
using SignalRouter.AdapterSdk;

namespace SignalRouter.Adapter.Unity
{
    public sealed class UnityPumpHost : IPumpHost
    {
        private const int TurnsPerPhase = 64;

        private readonly IMonotonicClock clock;
        private readonly IUnityEffectFrameHooks hooks;
        private readonly int pumpDeadlineMilliseconds;
        private IPumpable kernel;
        private long logicalNow;
        private bool frameOpen;

        // 締め切りはストップウォッチの tick で計算するので、注入される時計は
        // ストップウォッチベースであることを想定しています（UnityMonotonicClock）。
        public UnityPumpHost(
            IMonotonicClock clock,
            IUnityEffectFrameHooks hooks = null,
            int pumpDeadlineMilliseconds = 4
        )
        {
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this.hooks = hooks;
            if (pumpDeadlineMilliseconds < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(pumpDeadlineMilliseconds),
                    "The pump deadline is at least one millisecond."
                );
            }

            this.pumpDeadlineMilliseconds = pumpDeadlineMilliseconds;
        }

        public LogicalTime LogicalNow => new LogicalTime(logicalNow);

        public bool LastFrameHadWork { get; private set; }

        public bool FrameOpen => frameOpen;

        public void Attach(IPumpable pumpable) =>
            kernel = pumpable ?? throw new ArgumentNullException(nameof(pumpable));

        public void Detach() => kernel = null;

        public void DriveFrame()
        {
            DriveUpdatePhase();
            DriveLateUpdatePhase();
        }

        public void DriveUpdatePhase()
        {
            if (frameOpen)
            {
                throw new InvalidOperationException(
                    "A frame is already open; drive the LateUpdate phase before beginning another frame."
                );
            }

            frameOpen = true;
            logicalNow++;
            LastFrameHadWork = false;
            if (hooks != null)
            {
                hooks.OnFrameBegin();
            }

            PumpPhase(FramePhase.Update);
        }

        public void DriveLateUpdatePhase()
        {
            if (!frameOpen)
            {
                throw new InvalidOperationException(
                    "No frame is open; drive the Update phase before the LateUpdate phase."
                );
            }

            PumpPhase(FramePhase.LateUpdate);
            frameOpen = false;
        }

        private void PumpPhase(FramePhase phase)
        {
            var pumpable = kernel
                ?? throw new InvalidOperationException("The pump host is not attached.");
            var deadline =
                clock.Now + UnityMonotonicClock.MillisecondsToTicks(pumpDeadlineMilliseconds);
            var report = pumpable.Pump(
                new PumpBudget(TurnsPerPhase, deadline, new LogicalTime(logicalNow), phase)
            );
            LastFrameHadWork |= report.WorkRemaining || report.AwaitingAdapterCompletion;

            // このフェーズでのフレームの仕事は、pump が戻った後に走ります：
            // 採用された効果が適用され（フェンスフェーズでは FrameCommitted も報告され）、
            // それは dispatch した pump が終わってからだけです。
            if (hooks != null)
            {
                hooks.OnPhaseCompleted(phase);
            }
        }
    }
}
