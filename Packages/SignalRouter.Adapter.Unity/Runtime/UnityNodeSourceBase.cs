using System;
using System.Diagnostics.CodeAnalysis;
using UnityKits.SignalRouter.AdapterSdk;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public abstract class UnityNodeSourceBase : INodeSource
    {
        private INodeRegistry _registry;

        protected INodeRegistry Registry => _registry ?? throw new InvalidOperationException("The node source is not attached.");

        [SuppressMessage("Naming", "CA1725", Justification = "引数名は具象クラスの公開 API の一部（名前付き引数と ArgumentNullException.ParamName）であり、互換を保つためインターフェース側の名前には合わせない。")]
        public void Attach(IBootstrapRegistry bootstrap, INodeRegistry nodeRegistry)
        {
            _registry = nodeRegistry ?? throw new ArgumentNullException(nameof(nodeRegistry));
            RegisterBootstrap(bootstrap ?? throw new ArgumentNullException(nameof(bootstrap)));
        }

        public virtual void Detach() => _registry = null;

        protected abstract void RegisterBootstrap(IBootstrapRegistry bootstrap);
    }
}
