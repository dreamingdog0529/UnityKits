using System;
using UnityEngine;

namespace UnityKits.Pooling.Unity
{
    public class PrefabPoolPolicy<T> : IPooledObjectPolicy<T>, IDisposable
        where T : Component
    {
        private readonly T _prefab;
        private readonly Transform? _activeParent;
        private readonly Transform _inactiveParent;
        private readonly bool _ownsInactiveParent;
#if UNITY_6000_3_OR_NEWER
        private readonly bool _hasAnimators;
        private readonly System.Collections.Generic.List<Animator>? _animatorScratch;
#endif
        private bool _disposed;

        public PrefabPoolPolicy(T prefab, Transform? activeParent = null, Transform? inactiveParent = null)
        {
            if (prefab == null)
                throw new ArgumentNullException(nameof(prefab));

            _prefab = prefab;
            _activeParent = activeParent;
#if UNITY_6000_3_OR_NEWER
            var prefabAnimators = prefab.GetComponentsInChildren<Animator>(true);
            _hasAnimators = prefabAnimators.Length > 0;
            if (_hasAnimators)
                _animatorScratch = new System.Collections.Generic.List<Animator>(prefabAnimators.Length);
#endif

            if (inactiveParent != null)
            {
                if (inactiveParent.gameObject.activeInHierarchy)
                    throw new ArgumentException("The inactive parent must be inactive in the hierarchy.", nameof(inactiveParent));

                _inactiveParent = inactiveParent;
            }
            else
            {
                var root = new GameObject($"Pool_{prefab.name}");
                root.SetActive(false);
                _inactiveParent = root.transform;
                _ownsInactiveParent = true;
            }
        }

        public T Create()
        {
            var instance = InstantiatePrefab(_prefab, _inactiveParent);
            if (instance == null)
                throw new InvalidOperationException("InstantiatePrefab returned null.");

            instance.gameObject.SetActive(false);
            return instance;
        }

        public virtual void OnRent(T item)
        {
            item.transform.SetParent(_activeParent, false);
            item.gameObject.SetActive(true);
        }

        public virtual void OnReturn(T item)
        {
#if UNITY_6000_3_OR_NEWER
            if (_hasAnimators && _animatorScratch is not null)
            {
                _animatorScratch.Clear();
                item.GetComponentsInChildren(true, _animatorScratch);
                for (var i = 0; i < _animatorScratch.Count; i++)
                {
                    var animator = _animatorScratch[i];
                    if (animator.runtimeAnimatorController != null)
                        animator.ResetControllerState(true);
                }

                _animatorScratch.Clear();
            }
#endif
            item.gameObject.SetActive(false);
            if (!_disposed && _inactiveParent != null)
                item.transform.SetParent(_inactiveParent, false);
        }

        public virtual void OnDestroy(T item)
        {
            if (item != null)
                DestroyGameObject(item.gameObject);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            if (_ownsInactiveParent && _inactiveParent != null)
                DestroyGameObject(_inactiveParent.gameObject);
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
