using System;
using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class UnityAdvanceHost : IAdvanceHost
    {
        public const int DefaultMaxTurnsPerPhase = 64;
        private const int DefaultMaxAdvanceMilliseconds = 4;
        public static readonly TimeSpan DefaultMaxAdvanceDuration = TimeSpan.FromMilliseconds(DefaultMaxAdvanceMilliseconds);

        private readonly IMonotonicClock _clock;
        private readonly IUnityEffectFrameHooks _hooks;
        private readonly int _maxTurnsPerPhase;
        private readonly TimeSpan _maxAdvanceDuration;
        private IAdvanceable _kernel;
        private long _logicalNow;
        private bool _frameOpen;

        public UnityAdvanceHost(IMonotonicClock clock, IUnityEffectFrameHooks hooks = null, TimeSpan? maxAdvanceDuration = null, int maxTurnsPerPhase = DefaultMaxTurnsPerPhase)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _hooks = hooks;
            var duration = maxAdvanceDuration ?? DefaultMaxAdvanceDuration;
            if (duration <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(maxAdvanceDuration), "The advance duration budget must be positive.");
            }

            if (maxTurnsPerPhase < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxTurnsPerPhase), "MaxTurnsPerPhase must be at least one.");
            }

            _maxAdvanceDuration = duration;
            _maxTurnsPerPhase = maxTurnsPerPhase;
        }

        public TimeSpan MaxAdvanceDuration => _maxAdvanceDuration;

        public int MaxTurnsPerPhase => _maxTurnsPerPhase;

        public LogicalTime LogicalNow => new LogicalTime(_logicalNow);

        public bool LastFrameHadWork { get; private set; }

        public bool FrameOpen => _frameOpen;

        public void Attach(IAdvanceable advanceable) => _kernel = advanceable ?? throw new ArgumentNullException(nameof(advanceable));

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
                return;
            }

            AdvancePhase(FramePhase.LateUpdate);
            _frameOpen = false;
        }

        private void AdvancePhase(FramePhase phase)
        {
            var advanceable = _kernel ?? throw new InvalidOperationException("The advance host is not attached.");
            var deadline = _clock.Now + UnityMonotonicClock.TimeSpanToTicks(_maxAdvanceDuration);
            var report = advanceable.Advance(new AdvanceBudget(_maxTurnsPerPhase, deadline, new LogicalTime(_logicalNow), phase));
            LastFrameHadWork |= report.WorkRemaining || report.AwaitingAdapterCompletion;

            if (_hooks != null)
            {
                _hooks.OnPhaseCompleted(phase);
            }
        }
    }
}
