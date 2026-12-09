using System;
using UnityEngine;

namespace UnityKits.Debug.Unity
{
    public sealed class DebugHostBehaviour : MonoBehaviour
    {
        private UnityDebugHost? _host;

        public void Bind(UnityDebugHost host)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (_host is not null)
            {
                throw new InvalidOperationException("A UnityDebugHost is already bound to this DebugHostBehaviour.");
            }

            _host = host;
        }

        private void Update()
        {
            if (_host is not null && _host.IsStarted)
            {
                _host.ProcessFrame();
            }
        }

        private void LateUpdate()
        {
            if (_host is not null && _host.IsStarted)
            {
                _host.ProcessFrame();
            }
        }

        private void OnDestroy()
        {
            if (_host is not null)
            {
                _host.Dispose();
                _host = null;
            }
        }
    }
}
