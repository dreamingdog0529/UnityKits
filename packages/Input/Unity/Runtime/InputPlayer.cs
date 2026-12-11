using System;

namespace UnityKits.Input
{
    public sealed class InputPlayer
    {
        private bool _isActive = true;

        internal InputPlayer(int playerIndex, InputService input)
        {
            PlayerIndex = playerIndex;
            Input = input ?? throw new ArgumentNullException(nameof(input));
        }

        public int PlayerIndex { get; }

        public InputService Input { get; }

        public bool IsDeviceLost => IsActive && Input.Devices.HasLostDevice;

        public bool IsActive => _isActive && !Input.IsDisposed;

        internal void MarkLeft()
        {
            _isActive = false;
        }
    }
}
