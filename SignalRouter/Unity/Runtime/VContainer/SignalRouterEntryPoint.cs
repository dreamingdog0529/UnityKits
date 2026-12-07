using System;
using UnityKits.SignalRouter.Unity;
using VContainer.Unity;

namespace UnityKits.SignalRouter
{
    internal sealed class SignalRouterEntryPoint : IStartable, ITickable, ILateTickable, IDisposable
    {
        private readonly UnitySignalHost _unityHost;

        public SignalRouterEntryPoint(UnitySignalHost unityHost)
        {
            _unityHost = unityHost ?? throw new ArgumentNullException(nameof(unityHost));
        }

        public void Start()
        {
            if (!_unityHost.IsStarted)
            {
                _unityHost.Start();
            }
        }

        public void Tick()
        {
            if (_unityHost.IsStarted)
            {
                _unityHost.ProcessFrame();
            }
        }

        public void LateTick()
        {
            if (_unityHost.IsStarted)
            {
                _unityHost.ProcessFrame();
            }
        }

        public void Dispose() => _unityHost.Dispose();
    }
}
