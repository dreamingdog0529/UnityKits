using System;
using Godot;

namespace UnityKits.Audio.Godot.Internal
{
    internal sealed partial class GodotAudioHostNode : Node
    {
        private const int DefaultProcessPriority = 1000;
        private const float DefaultMaxDeltaTime = 0.25f;
        private const float MinDeltaTime = 0f;
        private const double MicrosecondsPerSecond = 1_000_000d;

        private GodotAudioBackend? _backend;
        private Action? _onPredeleting;
        private ulong _lastTicksUsec;
        private bool _isPredeleting;
        private bool _shouldProcess;

        public GodotAudioHostNode()
        {
            ProcessMode = ProcessModeEnum.Always;
            ProcessPriority = DefaultProcessPriority;
            SetProcess(false);
            SetPhysicsProcess(false);
        }

        public void Initialize(GodotAudioBackend backend, Action onPredeleting)
        {
            _backend = backend;
            _onPredeleting = onPredeleting;
            _shouldProcess = false;
            _lastTicksUsec = Time.GetTicksUsec();
            SyncProcessState();
        }

        public void Detach()
        {
            _backend = null;
            _onPredeleting = null;
            _shouldProcess = false;
            SyncProcessState();
        }

        public void SetProcessingEnabled(bool enabled)
        {
            if (_shouldProcess == enabled)
            {
                return;
            }

            _shouldProcess = enabled;
            if (enabled)
            {
                _lastTicksUsec = Time.GetTicksUsec();
            }

            SyncProcessState();
        }

        public override void _EnterTree()
        {
            _lastTicksUsec = Time.GetTicksUsec();
            SyncProcessState();
        }

        public override void _Ready()
        {
            _lastTicksUsec = Time.GetTicksUsec();
            SyncProcessState();
        }

        public override void _Process(double delta)
        {
            var backend = _backend;
            if (backend is null)
            {
                SetProcessingEnabled(false);
                return;
            }

            var nowTicksUsec = Time.GetTicksUsec();
            var elapsedSeconds =
                nowTicksUsec >= _lastTicksUsec ? (nowTicksUsec - _lastTicksUsec) / MicrosecondsPerSecond : MinDeltaTime;
            _lastTicksUsec = nowTicksUsec;

            var unscaledDelta = SanitizeDelta(elapsedSeconds);
            backend.Tick(unscaledDelta);
        }

        public override void _Notification(int what)
        {
            if (what != NotificationPredelete)
            {
                return;
            }

            _isPredeleting = true;
            _backend = null;
            _shouldProcess = false;

            var handler = _onPredeleting;
            _onPredeleting = null;
            handler?.Invoke();
        }

        private static float SanitizeDelta(double delta)
        {
            if (double.IsNaN(delta) || double.IsInfinity(delta) || delta <= 0d)
            {
                return MinDeltaTime;
            }

            return delta > DefaultMaxDeltaTime ? DefaultMaxDeltaTime : (float)delta;
        }

        private void SyncProcessState()
        {
            if (_isPredeleting || !GodotObject.IsInstanceValid(this) || IsQueuedForDeletion())
            {
                return;
            }

            SetProcess(_shouldProcess && _backend is not null);
        }
    }
}
