using System.IO;
using UnityEngine;

namespace SignalRouter.Adapter.Unity
{
    public abstract class GatewayBehaviour : MonoBehaviour
    {
        [SerializeField]
        private int port;

        [SerializeField]
        private string connectionFileName = "signalrouter.json";

        public GatewayHost Host { get; private set; }

        protected abstract IGatewayWorld CreateWorld();

        protected virtual GatewayOptions CreateOptions()
        {
            return new GatewayOptions
            {
                Port = port,
                ConnectionFilePath = string.IsNullOrEmpty(connectionFileName)
                    ? null
                    : Path.Combine(Application.persistentDataPath, connectionFileName),
            };
        }

        private void Start()
        {
            Host = new GatewayHost(CreateWorld(), CreateOptions());
            Host.Start();
        }

        private void LateUpdate()
        {
            Host?.ProcessPending();
        }

        private void OnDestroy()
        {
            Host?.Dispose();
            Host = null;
        }
    }
}
