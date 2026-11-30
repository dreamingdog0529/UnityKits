using System;
using UnityEngine;

namespace SignalRouter.Adapter.Unity
{
    public sealed class SignalRouterHostBehaviour : MonoBehaviour
    {
        private UnityAdapterHost host;

        public void Bind(UnityAdapterHost adapterHost)
        {
            host = adapterHost ?? throw new ArgumentNullException(nameof(adapterHost));
        }

        private void Update()
        {
            if (host != null)
            {
                host.PumpHost.DriveUpdatePhase();
            }
        }

        private void LateUpdate()
        {
            if (host != null)
            {
                host.PumpHost.DriveLateUpdatePhase();
            }
        }

        private void OnDestroy()
        {
            if (host != null)
            {
                host.TearDown();
                host = null;
            }
        }
    }
}
