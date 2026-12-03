using System;
using UnityEngine;
using UnityKits.SignalRouter.Hosting;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public sealed class SignalRouterHostBehaviour : MonoBehaviour
    {
        private SignalRouterHost _host;

        public SignalRouterHost Host => _host;

        public void Bind(SignalRouterHost host)
        {
            if (_host != null)
            {
                throw new InvalidOperationException("A SignalRouterHost is already bound to this behaviour.");
            }

            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        public SignalRouterHost StartHost(Action<SignalKernelBuilder> configure, Func<SideEffectRequest, SideEffectResult> execute, SignalRouterHostOptions options = null)
        {
            if (execute == null)
            {
                throw new ArgumentNullException(nameof(execute));
            }

            return StartHost(configure, SideEffectExecutor.Create(execute), options);
        }

        public SignalRouterHost StartHost(Action<SignalKernelBuilder> configure, ISideEffectExecutor executor, SignalRouterHostOptions options = null)
        {
            options ??= new SignalRouterHostOptions();
            options.ConnectionFilePath ??= UnityConnectionFilePath.ResolveDefault();
            var host = SignalRouterHost.StartNew(configure, executor, options);
            Bind(host);
            return host;
        }

        public void Tick()
        {
            if (_host != null)
            {
                _host.Tick();
            }
        }

        private void Update()
        {
            Tick();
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
