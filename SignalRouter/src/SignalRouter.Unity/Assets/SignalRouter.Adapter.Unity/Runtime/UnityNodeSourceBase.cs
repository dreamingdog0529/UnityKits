using System;
using SignalRouter.AdapterSdk;

namespace SignalRouter.Adapter.Unity
{
    public abstract class UnityNodeSourceBase : INodeSource
    {
        private INodeRegistry registry;

        protected INodeRegistry Registry =>
            registry ?? throw new InvalidOperationException("The node source is not attached.");

        public void Attach(IBootstrapRegistry bootstrap, INodeRegistry nodeRegistry)
        {
            registry = nodeRegistry ?? throw new ArgumentNullException(nameof(nodeRegistry));
            RegisterBootstrap(bootstrap ?? throw new ArgumentNullException(nameof(bootstrap)));
        }

        public virtual void Detach() => registry = null;

        protected abstract void RegisterBootstrap(IBootstrapRegistry bootstrap);
    }
}
