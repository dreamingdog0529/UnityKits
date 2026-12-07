using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityKits.AssetLoading;
using VContainer;

namespace UnityKits.Pooling.Tests
{
    public sealed class PoolProbe : MonoBehaviour
    {
        public int AwakeCount { get; private set; }

        public int OnEnableCount { get; private set; }

        public int OnDisableCount { get; private set; }

        public bool InjectedBeforeFirstEnable { get; private set; }

        public bool InjectedBeforeAwake { get; private set; }

        [Inject]
        public PoolProbeService? Service { get; set; }

        private void Awake()
        {
            AwakeCount++;
            if (AwakeCount == 1)
                InjectedBeforeAwake = Service != null;
        }

        private void OnEnable()
        {
            OnEnableCount++;
            if (OnEnableCount == 1)
                InjectedBeforeFirstEnable = Service != null;
        }

        private void OnDisable()
        {
            OnDisableCount++;
        }
    }

    public sealed class PoolProbeService { }

    public sealed class FakeComponentAssetBackend : IAssetBackend
    {
        private readonly HashSet<string> _failOnLoad = new(StringComparer.Ordinal);

        public List<string> Events { get; } = new();

        public int ReleaseCount { get; private set; }

        public Type? ComponentToAttach { get; set; }

        public void FailOnLoad(string address)
        {
            _failOnLoad.Add(address);
        }

        public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : class
        {
            if (_failOnLoad.Contains(address))
                throw new InvalidOperationException($"Load failed (injected): {address}");

            cancellationToken.ThrowIfCancellationRequested();

            var asset = CreateAsset<T>(address);
            var released = false;
            return new ValueTask<LoadedAsset<T>>(new LoadedAsset<T>(asset, () =>
                {
                    if (released)
                        return;

                    released = true;
                    ReleaseCount++;
                    Events.Add("Release");
                    if (asset is UnityEngine.Object unityObject && unityObject != null)
                        UnityEngine.Object.DestroyImmediate(unityObject);
                }));
        }

        private T CreateAsset<T>(string address)
            where T : class
        {
            if (typeof(T) == typeof(GameObject))
            {
                var gameObject = new GameObject(address);
                if (ComponentToAttach != null)
                    gameObject.AddComponent(ComponentToAttach);

                return (T)(object)gameObject;
            }

            if (typeof(Component).IsAssignableFrom(typeof(T)))
            {
                var gameObject = new GameObject(address);
                return (T)(object)gameObject.AddComponent(typeof(T));
            }

            var scriptableObject = ScriptableObject.CreateInstance(typeof(T));
            scriptableObject.name = address;
            return (T)(object)scriptableObject;
        }
    }
}
