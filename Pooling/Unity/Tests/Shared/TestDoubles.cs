using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Pooling.Tests
{
    public sealed class PoolProbe : MonoBehaviour
    {
        public int AwakeCount { get; private set; }

        public int OnEnableCount { get; private set; }

        public int OnDisableCount { get; private set; }

        private void Awake()
        {
            AwakeCount++;
        }

        private void OnEnable()
        {
            OnEnableCount++;
        }

        private void OnDisable()
        {
            OnDisableCount++;
        }
    }

    public sealed class PoolableProbe : MonoBehaviour, IPoolable
    {
        public int RentCount { get; private set; }

        public int ReturnCount { get; private set; }

        public bool WasActiveOnRent { get; private set; }

        public bool WasActiveOnReturn { get; private set; }

        public List<string> Events { get; } = new();

        public void OnRent()
        {
            RentCount++;
            WasActiveOnRent = gameObject.activeSelf;
            Events.Add($"OnRent:{gameObject.activeSelf}");
        }

        public void OnReturn()
        {
            ReturnCount++;
            WasActiveOnReturn = gameObject.activeSelf;
            Events.Add($"OnReturn:{gameObject.activeSelf}");
        }
    }
}
