using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace UnityKits.Debug
{
    // 呼び出しはメインスレッドで行われる前提とし、ロックによる同期は行わない
    public sealed class DebugSectionRegistry
    {
        private readonly Dictionary<string, IDebugSection> _sectionsByName = new(StringComparer.Ordinal);
        private IReadOnlyList<IDebugSection>? _sortedCache;

        public event Action<IDebugSection>? SectionRegistered;

        public event Action<IDebugSection>? SectionUnregistered;

        public event Action? Changed;

        public int Count => _sectionsByName.Count;

        public IReadOnlyList<IDebugSection> Sections
        {
            get
            {
                _sortedCache ??= BuildSortedCache();
                return _sortedCache;
            }
        }

        public bool Contains(string name)
        {
            if (name is null)
                throw new ArgumentNullException(nameof(name));

            return _sectionsByName.ContainsKey(name);
        }

        public IDisposable Register(IDebugSection section)
        {
            if (section is null)
                throw new ArgumentNullException(nameof(section));

            var name = section.Name;
            if (name is null)
                throw new ArgumentException("Section name must not be null.", nameof(section));
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(section));

            if (_sectionsByName.ContainsKey(name))
            {
                throw new ArgumentException(
                    $"A debug section with name '{name}' is already registered.",
                    nameof(section)
                );
            }

            _sectionsByName.Add(name, section);
            _sortedCache = null;
            try
            {
                SectionRegistered?.Invoke(section);
                Changed?.Invoke();
            }
            catch
            {
                if (_sectionsByName.TryGetValue(name, out var current) && ReferenceEquals(current, section))
                {
                    _sectionsByName.Remove(name);
                    _sortedCache = null;
                }

                throw;
            }

            return new Registration(this, name, section);
        }

        public bool TryGet(string name, [NotNullWhen(true)] out IDebugSection? section)
        {
            if (name is null)
                throw new ArgumentNullException(nameof(name));

            return _sectionsByName.TryGetValue(name, out section);
        }

        public IReadOnlyList<DebugSectionSnapshot> CaptureSnapshots()
        {
            var sections = Sections;
            if (sections.Count == 0)
                return Array.Empty<DebugSectionSnapshot>();

            var snapshots = new DebugSectionSnapshot[sections.Count];
            for (var i = 0; i < sections.Count; i++)
            {
                snapshots[i] = DebugSnapshot.CaptureSection(sections[i]);
            }

            return Array.AsReadOnly(snapshots);
        }

        public DebugSectionSnapshot? CaptureSection(string name)
        {
            if (name is null)
                throw new ArgumentNullException(nameof(name));

            return _sectionsByName.TryGetValue(name, out var section) ? DebugSnapshot.CaptureSection(section) : null;
        }

        private IReadOnlyList<IDebugSection> BuildSortedCache()
        {
            if (_sectionsByName.Count == 0)
                return Array.Empty<IDebugSection>();

            var entries = new KeyValuePair<string, IDebugSection>[_sectionsByName.Count];
            var index = 0;
            foreach (var pair in _sectionsByName)
            {
                entries[index++] = pair;
            }

            Array.Sort(entries, static (a, b) => string.CompareOrdinal(a.Key, b.Key));

            var sorted = new IDebugSection[entries.Length];
            for (var i = 0; i < entries.Length; i++)
            {
                sorted[i] = entries[i].Value;
            }

            return Array.AsReadOnly(sorted);
        }

        private void Unregister(string name, IDebugSection section)
        {
            // 解除後に同じ名前で別要素が再登録されていた場合は、そちらを消さない
            if (_sectionsByName.TryGetValue(name, out var current) && ReferenceEquals(current, section))
            {
                _sectionsByName.Remove(name);
                _sortedCache = null;
                SectionUnregistered?.Invoke(section);
                Changed?.Invoke();
            }
        }

        private sealed class Registration : IDisposable
        {
            private DebugSectionRegistry? _registry;
            private readonly string _name;
            private readonly IDebugSection _section;

            public Registration(DebugSectionRegistry registry, string name, IDebugSection section)
            {
                _registry = registry;
                _name = name;
                _section = section;
            }

            public void Dispose()
            {
                var registry = Interlocked.Exchange(ref _registry, null);
                registry?.Unregister(_name, _section);
            }
        }
    }
}
