using System;
using UnityEngine;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public sealed class SignalRouterHostBehaviour : MonoBehaviour
    {
        private UnityAdapterHost _host;

        public void Bind(UnityAdapterHost adapterHost)
        {
            _host = adapterHost ?? throw new ArgumentNullException(nameof(adapterHost));
        }

        private void Update()
        {
            if (_host != null)
            {
                _host.AdvanceHost.DriveUpdatePhase();
            }
        }

        private void LateUpdate()
        {
            if (_host != null)
            {
                _host.AdvanceHost.DriveLateUpdatePhase();
            }
        }

        private void OnDestroy()
        {
            if (_host != null)
            {
                _host.TearDown();
                _host = null;
            }
        }
    }
}
