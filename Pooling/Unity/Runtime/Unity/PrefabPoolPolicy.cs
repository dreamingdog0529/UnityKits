using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Pooling.Unity
{
    public static class PrefabPoolPolicy
    {
        public static PrefabPoolPolicyBuilder<T> For<T>(T prefab)
            where T : Component
        {
            if (prefab == null)
            {
                throw new ArgumentNullException(nameof(prefab));
            }

            return new PrefabPoolPolicyBuilder<T>(prefab);
        }
    }

    public sealed class PrefabPoolPolicyBuilder<T>
        where T : Component
    {
        private readonly T _prefab;
        private Transform? _activeParent;
        private Transform? _inactiveParent;
        private bool _resetAnimators = true;
        private string? _inactiveRootName;

        internal PrefabPoolPolicyBuilder(T prefab)
        {
            _prefab = prefab;
        }

        public PrefabPoolPolicyBuilder<T> WithActiveParent(Transform? activeParent)
        {
            _activeParent = activeParent;
            return this;
        }

        public PrefabPoolPolicyBuilder<T> WithInactiveParent(Transform? inactiveParent)
        {
            _inactiveParent = inactiveParent;
            return this;
        }

        public PrefabPoolPolicyBuilder<T> WithResetAnimators(bool resetAnimators = true)
        {
            _resetAnimators = resetAnimators;
            return this;
        }

        public PrefabPoolPolicyBuilder<T> WithInactiveRootName(string inactiveRootName)
        {
            if (string.IsNullOrWhiteSpace(inactiveRootName))
            {
                throw new ArgumentException(
                    "Inactive root name must not be empty or whitespace.",
                    nameof(inactiveRootName)
                );
            }

            _inactiveRootName = inactiveRootName;
            return this;
        }

        public PrefabPoolPolicy<T> Build()
        {
            return new PrefabPoolPolicy<T>(_prefab, _activeParent, _inactiveParent, _resetAnimators, _inactiveRootName);
        }

        public ObjectPoolBuilder<T> CreatePool()
        {
            return ObjectPool.Create<T>(Build());
        }
    }

    public class PrefabPoolPolicy<T> : IPooledObjectPolicy<T>, IDisposable
        where T : Component
    {
        private readonly T _prefab;
        private readonly Transform? _activeParent;
        private readonly Transform _inactiveParent;
        private readonly bool _ownsInactiveParent;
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
                if (inactiveParent.gameObject.activeInHierarchy)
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
                var rootName = string.IsNullOrWhiteSpace(inactiveRootName) ? $"Pool_{prefab.name}" : inactiveRootName;
                var root = new GameObject(rootName);
                root.SetActive(false);
                _inactiveParent = root.transform;
                _ownsInactiveParent = true;
            }
        }

        public T Create()
        {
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
            item.transform.SetParent(_activeParent, false);
            item.gameObject.SetActive(true);
            if (item is IPoolable poolable)
            {
                poolable.OnRent();
            }
        }

        public virtual void OnReturn(T item)
        {
            if (item is IPoolable poolable)
            {
                poolable.OnReturn();
            }

            if (_hasAnimators && _animatorScratch is not null)
            {
                _animatorScratch.Clear();
                item.GetComponentsInChildren(true, _animatorScratch);
                for (var i = 0; i < _animatorScratch.Count; i++)
                {
                    var animator = _animatorScratch[i];
                    if (animator.runtimeAnimatorController != null)
                    {
                        animator.ResetControllerState(true);
                    }
                }

                _animatorScratch.Clear();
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
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_ownsInactiveParent && _inactiveParent != null)
            {
                DestroyGameObject(_inactiveParent.gameObject);
            }
        }

        protected virtual T InstantiatePrefab(T prefab, Transform parent)
        {
            return UnityEngine.Object.Instantiate(prefab, parent);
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
