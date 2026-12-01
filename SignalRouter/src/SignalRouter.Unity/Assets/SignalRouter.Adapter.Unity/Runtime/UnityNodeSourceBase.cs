using System;
using SignalRouter.AdapterSdk;

namespace SignalRouter.Adapter.Unity
{
    public abstract class UnityNodeSourceBase : INodeSource
    {
        private INodeRegistry _registry;

        protected INodeRegistry Registry => _registry ?? throw new InvalidOperationException("The node source is not attached.");

        public void Attach(IBootstrapRegistry bootstrap, INodeRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            RegisterBootstrap(bootstrap ?? throw new ArgumentNullException(nameof(bootstrap)));
        }

        public virtual void Detach() => _registry = null;

        protected abstract void RegisterBootstrap(IBootstrapRegistry bootstrap);
    }
}
