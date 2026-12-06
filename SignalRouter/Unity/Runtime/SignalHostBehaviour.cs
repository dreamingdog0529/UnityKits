using System;
using UnityEngine;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class SignalHostBehaviour : MonoBehaviour
    {
        private UnitySignalHost? _host;

        public void Bind(UnitySignalHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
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
