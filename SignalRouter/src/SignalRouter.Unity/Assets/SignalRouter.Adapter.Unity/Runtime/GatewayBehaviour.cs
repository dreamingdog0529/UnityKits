using System.IO;
using UnityEngine;

namespace SignalRouter.Adapter.Unity
{
    public abstract class GatewayBehaviour : MonoBehaviour
    {
        [SerializeField]
        private int _port;

        [SerializeField]
        private string _connectionFileName = "signalrouter.json";

        public GatewayHost Host { get; private set; }

        protected abstract IGatewayWorld CreateWorld();

        protected virtual GatewayOptions CreateOptions()
        {
            return new GatewayOptions { Port = _port, ConnectionFilePath = string.IsNullOrEmpty(_connectionFileName) ? null : Path.Combine(Application.persistentDataPath, _connectionFileName) };
        }

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void Start()
        {
            Host = new GatewayHost(CreateWorld(), CreateOptions());
            Host.Start();
        }
#pragma warning restore UNT0021

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void LateUpdate()
        {
            Host?.ProcessPending();
        }
#pragma warning restore UNT0021

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void OnDestroy()
        {
            Host?.Dispose();
            Host = null;
        }
#pragma warning restore UNT0021
    }
}
