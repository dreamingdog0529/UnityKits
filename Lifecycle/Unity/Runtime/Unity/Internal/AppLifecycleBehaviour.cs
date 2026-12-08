using UnityEngine;

namespace UnityKits.Lifecycle
{
    internal sealed class AppLifecycleBehaviour : MonoBehaviour
    {
        private AppLifecycle? _lifecycle;

        public void Initialize(AppLifecycle lifecycle)
        {
            _lifecycle = lifecycle;
        }

        internal void Detach() => _lifecycle = null;

        [UnityEngine.Scripting.Preserve]
        private void OnApplicationPause(bool pauseStatus)
        {
            RelayApplicationPause(pauseStatus);
        }

        internal void RelayApplicationPause(bool pauseStatus)
        {
            if (_lifecycle is not null)
            {
                _lifecycle.SetPaused(pauseStatus);
            }
        }
    }
}
