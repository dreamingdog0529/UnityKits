using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace UnityKits.Lifecycle
{
    public sealed partial class UnityAppLifecycleBridge : IDisposable
    {
        private static readonly List<UnityAppLifecycleBridge> _activeBridges = new();

        private readonly AppLifecycle _lifecycle;
        private GameObject? _gameObject;
        private bool _disposed;

        public UnityAppLifecycleBridge(AppLifecycle lifecycle)
        {
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));

            _lifecycle.SetFocused(Application.isFocused);
            Application.focusChanged += OnFocusChanged;
            Application.lowMemory += OnLowMemory;
            Application.quitting += OnQuitting;

            // OnApplicationPause は MonoBehaviour でしか受けられないため、PlayerLoop への差し込みではなく隠し GameObject を使う。
            _gameObject = new GameObject("UnityKits_AppLifecycleBridge") { hideFlags = HideFlags.HideAndDontSave };
            if (Application.isPlaying)
            {
                UnityEngine.Object.DontDestroyOnLoad(_gameObject);
            }

            _gameObject.AddComponent<AppLifecycleBehaviour>().Initialize(_lifecycle);

            _activeBridges.Add(this);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _activeBridges.Remove(this);

            Application.focusChanged -= OnFocusChanged;
            Application.lowMemory -= OnLowMemory;
            Application.quitting -= OnQuitting;

            if (_gameObject != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(_gameObject);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(_gameObject);
                }

                _gameObject = null;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        [OnExitingPlayMode]
        [OnCodeUnloading]
        private static void ResetActiveBridges()
        {
            var bridges = _activeBridges.ToArray();
            foreach (var bridge in bridges)
            {
                bridge.Dispose();
            }

            _activeBridges.Clear();
        }

        private void OnFocusChanged(bool hasFocus)
        {
            _lifecycle.SetFocused(hasFocus);
        }

        private void OnLowMemory()
        {
            _lifecycle.NotifyLowMemory();
        }

        private void OnQuitting()
        {
            _lifecycle.NotifyQuitting();
        }
    }
}
