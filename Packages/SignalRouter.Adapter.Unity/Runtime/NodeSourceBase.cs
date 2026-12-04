using System;
using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter.Unity
{
    public abstract class NodeSourceBase : INodeSource
    {
        private IRegistry _registry;

        protected IRegistry Registry => _registry ?? throw new InvalidOperationException("The node source is not attached.");

        public void Attach(IRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            OnAttached(registry);
        }

        public virtual void Detach() => _registry = null;

        protected abstract void OnAttached(IRegistry registry);
    }
}
