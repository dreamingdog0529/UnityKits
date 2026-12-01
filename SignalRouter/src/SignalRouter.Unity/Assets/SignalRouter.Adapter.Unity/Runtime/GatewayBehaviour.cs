using System.IO;
using UnityEngine;
using UnityEngine.Serialization;

namespace SignalRouter.Adapter.Unity
{
    public abstract class GatewayBehaviour : MonoBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("port")]
        private int _port;

        [SerializeField]
        [FormerlySerializedAs("connectionFileName")]
        private string _connectionFileName = "signalrouter.json";

        public GatewayHost Host { get; private set; }

        protected abstract IGatewayWorld CreateWorld();

        protected virtual GatewayOptions CreateOptions()
        {
            return new GatewayOptions
            {
                Port = _port,
                ConnectionFilePath = string.IsNullOrEmpty(_connectionFileName)
                    ? null
                    : Path.Combine(Application.persistentDataPath, _connectionFileName),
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
