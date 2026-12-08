using System;
using UnityEngine;

namespace UnityKits.SignalRouter.Unity
{
    /// <summary>
    /// Drives a bound <see cref="UnitySignalHost"/> on Unity <c>Update</c> and <c>LateUpdate</c> callbacks
    /// and disposes the bound host when this <see cref="MonoBehaviour"/> is destroyed (<c>OnDestroy</c>).
    /// </summary>
    public sealed class SignalHostBehaviour : MonoBehaviour
    {
        private UnitySignalHost? _host;

        /// <summary>
        /// Binds a <see cref="UnitySignalHost"/> to this behaviour.
        /// </summary>
        /// <remarks>
        /// Calling <see cref="Bind"/> when a host is already bound throws <see cref="InvalidOperationException"/>.
        /// When this component is destroyed (<c>OnDestroy</c>), the bound <see cref="UnitySignalHost"/> is disposed automatically.
        /// </remarks>
        /// <param name="host">The <see cref="UnitySignalHost"/> to drive and own.</param>
        /// <exception cref="ArgumentNullException"><paramref name="host"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">A <see cref="UnitySignalHost"/> is already bound to this behaviour.</exception>
        public void Bind(UnitySignalHost host)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (_host is not null)
            {
                throw new InvalidOperationException("A UnitySignalHost is already bound to this SignalHostBehaviour.");
            }

            _host = host;
        }

        private void Update()
        {
            if (_host is not null && _host.IsStarted)
            {
                _host.ProcessFrame();
            }
        }

        private void LateUpdate()
        {
            if (_host is not null && _host.IsStarted)
            {
                _host.ProcessFrame();
            }
        }

        private void OnDestroy()
        {
            if (_host is not null)
            {
                _host.Dispose();
                _host = null;
            }
        }
    }
}
