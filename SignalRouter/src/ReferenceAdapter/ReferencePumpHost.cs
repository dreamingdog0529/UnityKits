using System;
using SignalRouter.AdapterSdk;

namespace SignalRouter.ReferenceAdapter
{
    public sealed class FrameTickClock : IMonotonicClock
    {
        private long ticks;

        public long Now => ticks;

        internal void Advance() => ticks++;
    }

    public sealed class ReferencePumpHost : IPumpHost
    {
        private const int TurnsPerPhase = 64;

        private readonly ReferenceEffectExecutor executor;
        private readonly FrameTickClock clock;
        private IPumpable? kernel;
        private long logicalNow;

        public bool LastFrameHadWork { get; private set; }

        public ReferencePumpHost(ReferenceEffectExecutor executor, FrameTickClock clock)
        {
            this.executor = executor ?? throw new ArgumentNullException(nameof(executor));
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        public LogicalTime LogicalNow => new LogicalTime(logicalNow);

        public void Attach(IPumpable pumpable) =>
            kernel = pumpable ?? throw new ArgumentNullException(nameof(pumpable));

        public void Detach() => kernel = null;

        public int DriveFrames(int frames)
        {
            if (frames < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(frames),
                    "Frames must not be negative."
                );
            }

            var pumpable = kernel
                ?? throw new InvalidOperationException("The pump host is not attached.");
            for (var i = 0; i < frames; i++)
            {
                logicalNow++;
                LastFrameHadWork = false;
                executor.OnFrame();
                PumpPhase(pumpable, FramePhase.Update);
                PumpPhase(pumpable, FramePhase.LateUpdate);
            }

            return frames;
        }

        private void PumpPhase(IPumpable pumpable, FramePhase phase)
        {
            clock.Advance();
            var report = pumpable.Pump(
                new PumpBudget(
                    TurnsPerPhase,
                    deadline: long.MaxValue,
                    new LogicalTime(logicalNow),
                    phase
                )
            );
            LastFrameHadWork |= report.WorkRemaining || report.AwaitingAdapterCompletion;

            // このフェーズでのエンジンのフレーム仕事は、pump が戻った後に走ります。
            // 採用された効果が適用され（フェンスフェーズでは FrameCommitted も報告され）、
            // それは dispatch した pump が終わってからだけです。
            executor.AfterPhase(phase);
        }
    }
}
