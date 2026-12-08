using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Pooling
{
    public class PrefabPoolPolicy<T> : IPooledObjectPolicy<T>, IDisposable
        where T : Component
    {
        private readonly T _prefab;
        private readonly Transform? _activeParent;
        private Transform _inactiveParent;
        private readonly bool _ownsInactiveParent;
        private readonly string? _inactiveRootName;
        private readonly bool _isPoolable;
        private readonly bool _hasAnimators;
        private readonly List<Animator>? _animatorScratch;
        private bool _disposed;

        public PrefabPoolPolicy(
            T prefab,
            Transform? activeParent = null,
            Transform? inactiveParent = null,
            bool resetAnimators = true,
            string? inactiveRootName = null
        )
        {
            if (prefab == null)
            {
                throw new ArgumentNullException(nameof(prefab));
            }

            _prefab = prefab;
            _activeParent = activeParent;
            _inactiveRootName = inactiveRootName;
            _isPoolable = prefab is IPoolable;

            if (resetAnimators)
            {
                var prefabAnimators = prefab.GetComponentsInChildren<Animator>(true);
                _hasAnimators = prefabAnimators.Length > 0;
                if (_hasAnimators)
                {
                    _animatorScratch = new List<Animator>(prefabAnimators.Length);
                }
            }

            if (inactiveParent != null)
            {
                if (inactiveParent.gameObject.activeSelf || inactiveParent.gameObject.activeInHierarchy)
                {
                    throw new ArgumentException(
                        "The inactive parent must be inactive in the hierarchy.",
                        nameof(inactiveParent)
                    );
                }

                _inactiveParent = inactiveParent;
            }
            else
            {
                _inactiveParent = CreateInactiveRoot(prefab, inactiveRootName);
                _ownsInactiveParent = true;
            }
        }

        public T Create()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(PrefabPoolPolicy<T>));
            }

            if (_prefab == null)
            {
                throw new InvalidOperationException("The prefab reference has been destroyed.");
            }

            if (_inactiveParent == null)
            {
                if (_ownsInactiveParent)
                {
                    _inactiveParent = CreateInactiveRoot(_prefab, _inactiveRootName);
                }
                else
                {
                    throw new InvalidOperationException("The externally owned inactive parent has been destroyed.");
                }
            }

            var instance = InstantiatePrefab(_prefab, _inactiveParent);
            if (instance == null)
            {
                throw new InvalidOperationException("InstantiatePrefab returned null.");
            }

            instance.gameObject.SetActive(false);
            return instance;
        }

        public virtual void OnRent(T item)
        {
            if (item == null)
            {
                throw new InvalidOperationException("The pooled instance has been destroyed.");
            }

            item.transform.SetParent(_activeParent != null ? _activeParent : null, false);
            item.gameObject.SetActive(true);
            if (_isPoolable)
            {
                ((IPoolable)item).OnRent();
            }
        }

        public virtual void OnReturn(T item)
        {
            if (item == null)
            {
                return;
            }

            if (_isPoolable)
            {
                ((IPoolable)item).OnReturn();
            }

            if (_hasAnimators && _animatorScratch is not null)
            {
                _animatorScratch.Clear();
                try
                {
                    item.GetComponentsInChildren(true, _animatorScratch);
                    for (var i = 0; i < _animatorScratch.Count; i++)
                    {
                        var animator = _animatorScratch[i];
                        if (
                            animator != null
                            && animator.isActiveAndEnabled
                            && animator.runtimeAnimatorController != null
                        )
                        {
                            animator.ResetControllerState(true);
                        }
                    }
                }
                finally
                {
                    _animatorScratch.Clear();
                }
            }

            item.gameObject.SetActive(false);
            if (!_disposed && _inactiveParent != null)
            {
                item.transform.SetParent(_inactiveParent, false);
            }
        }

        public virtual void OnDestroy(T item)
        {
            if (item != null)
            {
                DestroyGameObject(item.gameObject);
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (disposing && _ownsInactiveParent && _inactiveParent != null)
            {
                DestroyGameObject(_inactiveParent.gameObject);
            }
        }

        protected virtual T InstantiatePrefab(T prefab, Transform parent)
        {
            return UnityEngine.Object.Instantiate(prefab, parent);
        }

        private static Transform CreateInactiveRoot(T prefab, string? inactiveRootName)
        {
            var rootName = string.IsNullOrWhiteSpace(inactiveRootName) ? $"Pool_{prefab.name}" : inactiveRootName;
            var root = new GameObject(rootName);
            root.SetActive(false);
            return root.transform;
        }

        private static void DestroyGameObject(GameObject gameObject)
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
    }
}
