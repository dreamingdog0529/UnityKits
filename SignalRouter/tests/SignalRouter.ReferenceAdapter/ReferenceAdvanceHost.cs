using System;
using UnityKits.SignalRouter.AdapterSdk;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class FrameTickClock : IMonotonicClock
    {
        private long _ticks;

        public long Now => _ticks;

        internal void Advance() => _ticks++;
    }

    public sealed class ReferenceAdvanceHost : IAdvanceHost
    {
        private const int TurnsPerPhase = 64;

        private readonly ReferenceExternalSideEffectExecutor _executor;
        private readonly FrameTickClock _clock;
        private IAdvanceable? _kernel;
        private long _logicalNow;

        public bool LastFrameHadWork { get; private set; }

        public ReferenceAdvanceHost(ReferenceExternalSideEffectExecutor executor, FrameTickClock clock)
        {
            this._executor = executor ?? throw new ArgumentNullException(nameof(executor));
            this._clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        public LogicalTime LogicalNow => new LogicalTime(_logicalNow);

        public void Attach(IAdvanceable kernel) => _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));

        public void Detach() => _kernel = null;

        public int DriveFrames(int frames)
        {
            if (frames < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(frames), "Frames must not be negative.");
            }

            var pumpable = _kernel ?? throw new InvalidOperationException("The pump host is not attached.");
            for (var i = 0; i < frames; i++)
            {
                _logicalNow++;
                LastFrameHadWork = false;
                _executor.OnFrame();
                AdvancePhase(pumpable, FramePhase.Update);
                AdvancePhase(pumpable, FramePhase.LateUpdate);
            }

            return frames;
        }

        private void AdvancePhase(IAdvanceable pumpable, FramePhase phase)
        {
            _clock.Advance();
            var report = pumpable.Advance(new AdvanceBudget(TurnsPerPhase, deadline: long.MaxValue, new LogicalTime(_logicalNow), phase));
            LastFrameHadWork |= report.WorkRemaining || report.AwaitingAdapterCompletion;

            _executor.AfterPhase(phase);
        }
    }
}
