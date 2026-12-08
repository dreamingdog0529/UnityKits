using System;
using UnityEngine;

namespace UnityKits.SignalRouter.Unity
{
    /// <summary>
    /// Unity の <c>Update</c> と <c>LateUpdate</c> コールバックでバインドされた <see cref="UnitySignalHost"/> を駆動し、この <see cref="MonoBehaviour"/> が破棄されたとき (<c>OnDestroy</c>) にバインドされたホストを破棄
    /// </summary>
    public sealed class SignalHostBehaviour : MonoBehaviour
    {
        private UnitySignalHost? _host;

        /// <summary>
        /// <see cref="UnitySignalHost"/> のこのビヘイビアへのバインド
        /// </summary>
        /// <remarks>
        /// ホストが既にバインドされているときに <see cref="Bind"/> を呼び出すと <see cref="InvalidOperationException"/> をスローし、このコンポーネントが破棄されたとき (<c>OnDestroy</c>) にバインドされた <see cref="UnitySignalHost"/> は自動的に破棄
        /// </remarks>
        /// <param name="host">駆動し、所有する <see cref="UnitySignalHost"/></param>
        /// <exception cref="ArgumentNullException"><paramref name="host"/> が <see langword="null"/> の場合</exception>
        /// <exception cref="InvalidOperationException"><see cref="UnitySignalHost"/> がこのビヘイビアに既にバインドされている場合</exception>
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
