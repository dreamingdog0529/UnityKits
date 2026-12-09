using System;
using UnityEngine;

namespace UnityKits.Pathfinding
{
    [Serializable]
    public struct NavigationAreaEntry
    {
        public string Name;
        public float DefaultCostMultiplier;
        public Color GizmoColor;
    }

    [CreateAssetMenu(fileName = "NavigationAreaTable", menuName = "UnityKits/Pathfinding/Navigation Area Table")]
    public sealed class NavigationAreaTableAsset : ScriptableObject
    {
        [SerializeField]
        private NavigationAreaEntry[] _entries = CreateDefaultEntries();

        public int AreaCount => AreaCostTable.AreaCount;

        public NavigationAreaEntry GetEntry(byte areaId)
        {
            EnsureInitialized();
            if (areaId >= _entries.Length)
            {
                return new NavigationAreaEntry
                {
                    Name = $"Area {areaId}",
                    DefaultCostMultiplier = 1.0f,
                    GizmoColor = Color.white,
                };
            }

            return _entries[areaId];
        }

        public void SetEntry(byte areaId, string areaName, float defaultCostMultiplier, Color gizmoColor)
        {
            EnsureInitialized();
            if (areaId >= _entries.Length)
            {
                return;
            }

            _entries[areaId] = new NavigationAreaEntry
            {
                Name = string.IsNullOrEmpty(areaName) ? $"Area {areaId}" : areaName,
                DefaultCostMultiplier = SanitizeCost(defaultCostMultiplier),
                GizmoColor = gizmoColor,
            };
        }

        public AreaCostTable ToDefaultCostTable()
        {
            EnsureInitialized();
            var table = default(AreaCostTable);
            for (byte i = 0; i < AreaCostTable.AreaCount && i < _entries.Length; i++)
            {
                table.SetMultiplier(i, _entries[i].DefaultCostMultiplier);
            }

            return table;
        }

        private void OnValidate()
        {
            EnsureInitialized();
            for (var i = 0; i < _entries.Length; i++)
            {
                _entries[i].DefaultCostMultiplier = SanitizeCost(_entries[i].DefaultCostMultiplier);
                if (string.IsNullOrEmpty(_entries[i].Name))
                {
                    _entries[i].Name = i == 0 ? "Default" : $"Area {i}";
                }
            }
        }

        private void EnsureInitialized()
        {
            if (_entries == null || _entries.Length != AreaCostTable.AreaCount)
            {
                var next = CreateDefaultEntries();
                if (_entries != null)
                {
                    var len = Math.Min(_entries.Length, next.Length);
                    Array.Copy(_entries, next, len);
                }

                _entries = next;
            }
        }

        private static float SanitizeCost(float cost) =>
            float.IsNaN(cost) || float.IsInfinity(cost) || cost <= 0f
                ? 1.0f
                : Mathf.Clamp(cost, AreaCostTable.MinMultiplier, AreaCostTable.MaxMultiplier);

        private static NavigationAreaEntry[] CreateDefaultEntries()
        {
            var entries = new NavigationAreaEntry[AreaCostTable.AreaCount];
            for (var i = 0; i < entries.Length; i++)
            {
                entries[i] = new NavigationAreaEntry
                {
                    Name = i == 0 ? "Default" : $"Area {i}",
                    DefaultCostMultiplier = 1.0f,
                    GizmoColor =
                        i == 0 ? new Color(0.2f, 0.8f, 0.3f, 0.35f) : Color.HSVToRGB((i * 0.137f) % 1f, 0.7f, 0.9f),
                };
            }

            return entries;
        }
    }
}
