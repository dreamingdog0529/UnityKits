using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace UnityKits.Lifecycle
{
    /// <summary>Unity のアプリケーションイベントを <see cref="AppLifecycle"/> へ中継するブリッジ</summary>
    public sealed partial class UnityAppLifecycleBridge : IDisposable
    {
        private static readonly List<UnityAppLifecycleBridge> _activeBridges = new();

        private readonly AppLifecycle _lifecycle;
        private GameObject? _gameObject;
        private AppLifecycleBehaviour? _behaviour;
        private bool _disposed;

        /// <summary>指定した <see cref="AppLifecycle"/> へ Unity のアプリケーションイベントを接続するブリッジを生成</summary>
        /// <param name="lifecycle">イベントの中継先となるライフサイクル実装</param>
        /// <exception cref="ArgumentNullException"><paramref name="lifecycle"/> が <see langword="null"/> の場合</exception>
        public UnityAppLifecycleBridge(AppLifecycle lifecycle)
        {
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));

            GameObject? gameObject = null;
            try
            {
                // OnApplicationPause は MonoBehaviour でしか受けられないため、PlayerLoop への差し込みではなく隠し GameObject を使う。
                gameObject = new GameObject("UnityKits_AppLifecycleBridge") { hideFlags = HideFlags.HideAndDontSave };
                if (Application.isPlaying)
                {
                    UnityEngine.Object.DontDestroyOnLoad(gameObject);
                }

                var behaviour = gameObject.AddComponent<AppLifecycleBehaviour>();
                behaviour.Initialize(_lifecycle);
                _gameObject = gameObject;
                _behaviour = behaviour;
            }
            catch
            {
                if (gameObject != null)
                {
                    if (Application.isPlaying)
                    {
                        UnityEngine.Object.Destroy(gameObject);
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(gameObject);
                    }
                }

                throw;
            }

            Application.focusChanged += OnFocusChanged;
            Application.lowMemory += OnLowMemory;
            Application.quitting += OnQuitting;
            _lifecycle.SetFocused(Application.isFocused);
            _activeBridges.Add(this);
        }

        /// <summary>Unity イベントの購読を解除し、内部の隠し GameObject を破棄</summary>
        public void Dispose()
        {
            DisposeCore(immediate: false);
        }

        private void DisposeCore(bool immediate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            Application.focusChanged -= OnFocusChanged;
            Application.lowMemory -= OnLowMemory;
            Application.quitting -= OnQuitting;
            _activeBridges.Remove(this);

            if (_behaviour != null)
            {
                _behaviour.Detach();
            }

            if (_gameObject != null)
            {
                if (immediate || !Application.isPlaying)
                {
                    UnityEngine.Object.DestroyImmediate(_gameObject);
                }
                else
                {
                    UnityEngine.Object.Destroy(_gameObject);
                }
            }

            _behaviour = null;
            _gameObject = null;
        }

        [OnExitingPlayMode]
        [OnCodeUnloading]
        internal static void ResetActiveBridges()
        {
            Exception? firstException = null;
            try
            {
                for (var i = _activeBridges.Count - 1; i >= 0; i--)
                {
                    if (i >= _activeBridges.Count)
                    {
                        continue;
                    }

                    var bridge = _activeBridges[i];
                    try
                    {
                        bridge.DisposeCore(immediate: true);
                    }
                    catch (Exception ex)
                    {
                        firstException ??= ex;
                    }
                }
            }
            finally
            {
                _activeBridges.Clear();
            }

            if (firstException is not null)
            {
                ExceptionDispatchInfo.Capture(firstException).Throw();
            }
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
