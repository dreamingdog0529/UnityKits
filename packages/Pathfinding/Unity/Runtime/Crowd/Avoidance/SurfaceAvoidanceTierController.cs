using System;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Crowd.Avoidance
{
    // Gap #1 auto-switching controller between Surface Tier 0 (ORCA) and Tier 1 (Soft Repulsion)
    // with rolling CPU window, hysteresis recovery threshold, exponential cooldown backoff, and 3rd-oscillation lockout.
    internal sealed class SurfaceAvoidanceTierController
    {
        public const int RapidRetriggerWindowFrames = 120;
        public const int MaxCooldownFrames = 1200;
        public const int MaxOscillationsBeforeLockout = 3;
        public const float RecoveryCpuHysteresisScale = 0.85f;

        private readonly CrowdWorldSettings _settings;
        private readonly double[] _cpuWindow;
        private int _windowCursor;
        private int _windowCount;
        private double _windowSum;

        private CrowdSurfaceAvoidanceTier _activeTier = CrowdSurfaceAvoidanceTier.Orca;
        private int _cooldownRemaining;
        private int _currentCooldownDuration;
        private int _framesSinceLastRecovery = int.MaxValue;
        private int _oscillationCount;
        private int _switchCount;
        private bool _lockedToSoftRepulsion;

        public CrowdSurfaceAvoidanceTier ActiveTier => _activeTier;
        public int SwitchCount => _switchCount;
        public bool IsLockedToSoftRepulsion => _lockedToSoftRepulsion;
        public double RollingAverageCpuMs => _windowCount > 0 ? _windowSum / _windowCount : 0.0;

        public SurfaceAvoidanceTierController(CrowdWorldSettings settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _cpuWindow = new double[math.max(5, settings.SurfaceAutoSwitchWindowFrames)];
            _currentCooldownDuration = settings.SurfaceAutoSwitchCooldownFrames;
        }

        public void Reset()
        {
            Array.Clear(_cpuWindow, 0, _cpuWindow.Length);
            _windowCursor = 0;
            _windowCount = 0;
            _windowSum = 0.0;
            _activeTier = CrowdSurfaceAvoidanceTier.Orca;
            _cooldownRemaining = 0;
            _currentCooldownDuration = _settings.SurfaceAutoSwitchCooldownFrames;
            _framesSinceLastRecovery = int.MaxValue;
            _oscillationCount = 0;
            _switchCount = 0;
            _lockedToSoftRepulsion = false;
        }

        // Pre-step check: immediate agent-count threshold check before executing the frame's Surface avoidance job.
        public CrowdSurfaceAvoidanceTier EvaluateBeforeStep(int surfaceAgentCount)
        {
            if (
                _activeTier == CrowdSurfaceAvoidanceTier.Orca
                && surfaceAgentCount >= _settings.SurfaceAutoSwitchAgentThreshold
            )
            {
                TriggerDowngradeToSoftRepulsion();
            }

            return _activeTier;
        }

        // Post-step update: feeds measured Surface CPU ms into the rolling window and handles hysteresis recovery.
        public void RecordFrameAndEvaluate(int surfaceAgentCount, double surfaceStepMs)
        {
            if (_windowCount == _cpuWindow.Length)
            {
                _windowSum -= _cpuWindow[_windowCursor];
            }
            else
            {
                _windowCount++;
            }

            _cpuWindow[_windowCursor] = surfaceStepMs;
            _windowSum += surfaceStepMs;
            _windowCursor = (_windowCursor + 1) % _cpuWindow.Length;

            if (_framesSinceLastRecovery < int.MaxValue)
            {
                _framesSinceLastRecovery++;
            }

            if (_cooldownRemaining > 0)
            {
                _cooldownRemaining--;
            }

            var avgMs = RollingAverageCpuMs;
            if (_activeTier == CrowdSurfaceAvoidanceTier.Orca)
            {
                var countExceeded = surfaceAgentCount >= _settings.SurfaceAutoSwitchAgentThreshold;
                var cpuExceeded =
                    _windowCount >= _cpuWindow.Length && avgMs > _settings.SurfaceAutoSwitchCpuThresholdMs;
                if (countExceeded || cpuExceeded)
                {
                    TriggerDowngradeToSoftRepulsion();
                }

                return;
            }

            // Recovery from SoftRepulsion -> Orca requires non-lockout, cooldown elapsed, low count, and CPU margin
            if (_lockedToSoftRepulsion || _cooldownRemaining > 0)
            {
                return;
            }

            var countRecovered = surfaceAgentCount <= _settings.SurfaceAutoSwitchRecoveryAgentThreshold;
            var cpuRecovered =
                _windowCount < _cpuWindow.Length
                || avgMs <= _settings.SurfaceAutoSwitchCpuThresholdMs * RecoveryCpuHysteresisScale;
            if (countRecovered && cpuRecovered)
            {
                _activeTier = CrowdSurfaceAvoidanceTier.Orca;
                _switchCount++;
                _framesSinceLastRecovery = 0;
            }
        }

        private void TriggerDowngradeToSoftRepulsion()
        {
            if (_activeTier == CrowdSurfaceAvoidanceTier.SoftRepulsion)
            {
                return;
            }

            if (_framesSinceLastRecovery <= RapidRetriggerWindowFrames)
            {
                _oscillationCount++;
                if (_oscillationCount >= MaxOscillationsBeforeLockout)
                {
                    // Lock to SoftRepulsion after 3 rapid re-triggers to prevent quality ping-pong
                    _lockedToSoftRepulsion = true;
                }
                else
                {
                    _currentCooldownDuration = math.min(MaxCooldownFrames, _currentCooldownDuration * 2);
                }
            }

            _activeTier = CrowdSurfaceAvoidanceTier.SoftRepulsion;
            _cooldownRemaining = _currentCooldownDuration;
            _switchCount++;
        }
    }
}
