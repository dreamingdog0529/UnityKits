using System;

namespace UnityKits.Lifecycle
{
    public sealed class AppLifecycle : IAppLifecycle
    {
        private bool _isPaused;
        private bool _isFocused;
        private bool _isQuitting;

        public AppLifecycle(bool initialPaused = false, bool initialFocused = true)
        {
            _isPaused = initialPaused;
            _isFocused = initialFocused;
        }

        public bool IsPaused => _isPaused;

        public bool IsFocused => _isFocused;

        public bool IsQuitting => _isQuitting;

        public event Action<bool>? IsPausedChanged;

        public event Action<bool>? IsFocusedChanged;

        public event Action? Quitting;

        public void SetPaused(bool isPaused)
        {
            if (_isPaused == isPaused)
            {
                return;
            }

            _isPaused = isPaused;
            IsPausedChanged?.Invoke(isPaused);
        }

        public void SetFocused(bool isFocused)
        {
            if (_isFocused == isFocused)
            {
                return;
            }

            _isFocused = isFocused;
            IsFocusedChanged?.Invoke(isFocused);
        }

        public void NotifyQuitting()
        {
            if (_isQuitting)
            {
                return;
            }

            _isQuitting = true;
            Quitting?.Invoke();
        }
    }
}
