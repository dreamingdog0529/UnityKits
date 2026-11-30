using System;
using SignalRouter.AdapterSdk;

namespace SignalRouter.ReferenceAdapter
{
    public sealed class FrameTickClock : IMonotonicClock
    {
        private long _ticks;

        public long Now => _ticks;

        internal void Advance() => _ticks++;
    }

    public sealed class ReferencePumpHost : IPumpHost
    {
        private const int TurnsPerPhase = 64;

        private readonly ReferenceEffectExecutor _executor;
        private readonly FrameTickClock _clock;
        private IPumpable? _kernel;
        private long _logicalNow;

        public bool LastFrameHadWork { get; private set; }

        public ReferencePumpHost(ReferenceEffectExecutor executor, FrameTickClock clock)
        {
            this._executor = executor ?? throw new ArgumentNullException(nameof(executor));
            this._clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        public LogicalTime LogicalNow => new LogicalTime(_logicalNow);

        public void Attach(IPumpable kernel) =>
            _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));

        public void Detach() => _kernel = null;

        public int DriveFrames(int frames)
        {
            if (frames < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(frames),
                    "Frames must not be negative."
                );
            }

            var pumpable = _kernel
                ?? throw new InvalidOperationException("The pump host is not attached.");
            for (var i = 0; i < frames; i++)
            {
                _logicalNow++;
                LastFrameHadWork = false;
                _executor.OnFrame();
                PumpPhase(pumpable, FramePhase.Update);
                PumpPhase(pumpable, FramePhase.LateUpdate);
            }

            return frames;
        }

        private void PumpPhase(IPumpable pumpable, FramePhase phase)
        {
            _clock.Advance();
            var report = pumpable.Pump(
                new PumpBudget(
                    TurnsPerPhase,
                    deadline: long.MaxValue,
                    new LogicalTime(_logicalNow),
                    phase
                )
            );
            LastFrameHadWork |= report.WorkRemaining || report.AwaitingAdapterCompletion;

            // このフェーズでのエンジンのフレーム仕事は、pump が戻った後に走ります。
            // 採用された効果が適用され（フェンスフェーズでは FrameCommitted も報告され）、
            // それは dispatch した pump が終わってからだけです。
            _executor.AfterPhase(phase);
        }
    }
}
