using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace UnityKits.DebugContracts
{
    public interface IDebugItem
    {
        string Id { get; }
    }

    // 呼び出しはゲームのメインスレッドで行われる前提で、スレッドセーフ化はしない
    public interface IDebugRegistry<T>
        where T : IDebugItem
    {
        IDisposable Register(T item);

        bool TryGet(string id, [NotNullWhen(true)] out T? item);

        IReadOnlyList<T> Items { get; }
    }

    public sealed class DebugRegistry<T> : IDebugRegistry<T>
        where T : IDebugItem
    {
        private readonly Dictionary<string, T> _items = new(StringComparer.Ordinal);

        public IDisposable Register(T item)
        {
            if (item is null)
                throw new ArgumentNullException(nameof(item));

            if (_items.ContainsKey(item.Id))
            {
                throw new InvalidOperationException($"A debug item is already registered: {item.Id}");
            }

            _items.Add(item.Id, item);
            return new Registration(this, item);
        }

        public bool TryGet(string id, [NotNullWhen(true)] out T? item)
        {
            return _items.TryGetValue(id, out item);
        }

        public IReadOnlyList<T> Items
        {
            get
            {
                var list = new List<T>(_items.Values);
                list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                return list;
            }
        }

        private void Unregister(T item)
        {
            // 解除後に同じ ID が別要素で再登録されていた場合は、そちらを消さない
            if (_items.TryGetValue(item.Id, out var current) && ReferenceEquals(current, item))
            {
                _items.Remove(item.Id);
            }
        }

        private sealed class Registration : IDisposable
        {
            private DebugRegistry<T>? _registry;
            private readonly T _item;

            public Registration(DebugRegistry<T> registry, T item)
            {
                _registry = registry;
                _item = item;
            }

            public void Dispose()
            {
                _registry?.Unregister(_item);
                _registry = null;
            }
        }
    }
}
