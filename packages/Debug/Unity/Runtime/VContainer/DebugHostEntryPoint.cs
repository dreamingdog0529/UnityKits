using System;
using UnityKits.Debug.Unity;
using VContainer.Unity;

namespace UnityKits.Debug.VContainer
{
    internal sealed class DebugHostEntryPoint : IStartable, ITickable, ILateTickable
    {
        private readonly UnityDebugHost _unityHost;

        public DebugHostEntryPoint(UnityDebugHost unityHost)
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
    }
}
