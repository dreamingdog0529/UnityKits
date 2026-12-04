using System;
using UnityEngine;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class SignalRouterHostBehaviour : MonoBehaviour
    {
        private const int DefaultHttpRequestsPerFrame = 8;

        private UnitySignalRouterHost _host;

        public void Bind(UnitySignalRouterHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        private void Update()
        {
            if (_host != null && _host.IsStarted)
            {
                _host.AdvanceHost.DriveUpdatePhase();
            }
        }

        private void LateUpdate()
        {
            if (_host != null && _host.IsStarted)
            {
                _host.ProcessHttpRequests(DefaultHttpRequestsPerFrame);
                _host.AdvanceHost.DriveLateUpdatePhase();
            }
        }

        private void OnDestroy()
        {
            if (_host != null)
            {
                _host.Dispose();
                _host = null;
            }
        }
    }
}
