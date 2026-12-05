using UnityEngine;

namespace UnityKits.Lifecycle.Unity
{
    internal sealed class AppLifecycleBehaviour : MonoBehaviour
    {
        private AppLifecycle? _lifecycle;

        public void Initialize(AppLifecycle lifecycle)
        {
            _lifecycle = lifecycle;
        }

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
