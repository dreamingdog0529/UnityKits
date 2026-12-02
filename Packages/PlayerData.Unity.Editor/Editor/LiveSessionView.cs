#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using MemoryPack;
using R3;
using UnityKits.PlayerData.Documents;
using UnityKits.PlayerData.Schema;
using UnityKits.PlayerData.Sessions;

namespace UnityKits.PlayerData.Unity.Editor
{
    public sealed class LiveDocumentDescriptor
    {
        public LiveDocumentDescriptor(string propertyName, bool isCollection, Type entityType, Type? keyType)
        {
            PropertyName = propertyName;
            IsCollection = isCollection;
            EntityType = entityType;
            KeyType = keyType;
        }

        public string PropertyName { get; }

        public bool IsCollection { get; }

        public Type EntityType { get; }

        public Type? KeyType { get; }
    }

    public sealed class LiveSessionView : IDisposable
    {
        private readonly ISaveSession _session;
        private readonly List<LiveDocumentDescriptor> _documents = new List<LiveDocumentDescriptor>();
        private readonly Dictionary<string, Handle> _handles = new Dictionary<string, Handle>(StringComparer.Ordinal);
        private readonly Action _sessionLoadedHandler;
        private readonly Action _sessionCommittedHandler;
        private readonly Action<bool> _sessionDirtyChangedHandler;
        private int _changeFlag;
        private bool _disposed;

        public LiveSessionView(ISaveSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));

            Action notify = SetChangeFlag;
            foreach (PropertyInfo property in session.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Type propertyType = property.PropertyType;
                if (!propertyType.IsGenericType)
                    continue;

                Type definition = propertyType.GetGenericTypeDefinition();
                Type[] arguments = propertyType.GetGenericArguments();
                Handle handle;
                LiveDocumentDescriptor descriptor;
                if (definition == typeof(IDoc<>))
                {
                    descriptor = new LiveDocumentDescriptor(property.Name, isCollection: false, arguments[0], keyType: null);
                    handle = CreateHandle(typeof(SingleHandle<>).MakeGenericType(arguments), session, property, notify);
                }
                else if (definition == typeof(IBag<,>))
                {
                    descriptor = new LiveDocumentDescriptor(property.Name, isCollection: true, arguments[1], arguments[0]);
                    handle = CreateHandle(typeof(CollectionHandle<,>).MakeGenericType(arguments), session, property, notify);
                }
                else
                {
                    continue;
                }

                _documents.Add(descriptor);
                _handles.Add(property.Name, handle);
            }

            _sessionLoadedHandler = SetChangeFlag;
            _sessionCommittedHandler = SetChangeFlag;
            _sessionDirtyChangedHandler = OnSessionDirtyChanged;
            _session.Loaded += _sessionLoadedHandler;
            _session.Committed += _sessionCommittedHandler;
            _session.DirtyChanged += _sessionDirtyChangedHandler;
        }

        public IReadOnlyList<LiveDocumentDescriptor> Documents => _documents;

        public string GetJson(string propertyName) => GetHandle(propertyName).GetJson();

        public bool CanEdit(string propertyName, out string? failureReason) => GetHandle(propertyName).CanEdit(out failureReason);

        public bool ApplyJson(string propertyName, string json, out string? error)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));

            Handle handle = GetHandle(propertyName);
            if (!handle.CanEdit(out string? reason))
            {
                error = reason;
                return false;
            }

            try
            {
                handle.ApplyJson(json);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public IReadOnlyList<object> GetEntryKeys(string propertyName) => GetCollection(propertyName).GetEntryKeys();

        public string GetEntryJson(string propertyName, object key) => GetCollection(propertyName).GetEntryJson(key);

        public bool ApplyEntryJson(string propertyName, object key, string json, out string? error)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));

            CollectionHandleBase handle = GetCollection(propertyName);
            try
            {
                handle.ApplyEntryJson(key, json);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public bool AddEntryJson(string propertyName, string json, out string? error)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));

            CollectionHandleBase handle = GetCollection(propertyName);
            try
            {
                handle.AddEntryJson(json);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public bool RemoveEntry(string propertyName, object key) => GetCollection(propertyName).RemoveEntry(key);

        public bool ConsumeChangeFlag() => Interlocked.Exchange(ref _changeFlag, 0) != 0;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _session.Loaded -= _sessionLoadedHandler;
            _session.Committed -= _sessionCommittedHandler;
            _session.DirtyChanged -= _sessionDirtyChangedHandler;
            foreach (KeyValuePair<string, Handle> pair in _handles)
                pair.Value.Dispose();
        }

        private void SetChangeFlag() => Interlocked.Exchange(ref _changeFlag, 1);

        private void OnSessionDirtyChanged(bool dirty) => SetChangeFlag();

        private static Handle CreateHandle(Type handleType, ISaveSession session, PropertyInfo property, Action notify)
        {
            object store = property.GetValue(session);
            if (store is null)
                throw new InvalidOperationException($"Live document property '{property.Name}' returned null.");
            return (Handle)Activator.CreateInstance(handleType, store, notify);
        }

        private CollectionHandleBase GetCollection(string propertyName)
        {
            if (GetHandle(propertyName) is CollectionHandleBase collection)
                return collection;
            throw new InvalidOperationException($"Document '{propertyName}' is a single document, not a collection.");
        }

        private Handle GetHandle(string propertyName)
        {
            if (propertyName is null)
                throw new ArgumentNullException(nameof(propertyName));
            if (_handles.TryGetValue(propertyName, out Handle handle))
                return handle;
            throw new KeyNotFoundException($"No live document property named '{propertyName}' exists on this session.");
        }

        private abstract class Handle : IDisposable
        {
            public abstract string GetJson();
            public abstract bool CanEdit(out string? failureReason);
            public abstract void ApplyJson(string json);
            public abstract void Dispose();
        }

        private abstract class CollectionHandleBase : Handle
        {
            public abstract IReadOnlyList<object> GetEntryKeys();
            public abstract string GetEntryJson(object key);
            public abstract void ApplyEntryJson(object key, string json);
            public abstract void AddEntryJson(string json);
            public abstract bool RemoveEntry(object key);
        }

        private sealed class SingleHandle<T> : Handle
            where T : class
        {
            private readonly IDoc<T> _doc;
            private readonly Action _notify;
            private readonly IDisposable _subscription;

            public SingleHandle(IDoc<T> doc, Action notify)
            {
                _doc = doc;
                _notify = notify;
                _subscription = _doc.Changed.Subscribe(OnChanged);
            }

            public override string GetJson() => MemoryPackJsonConverter.ToJson(_doc.Value, typeof(T));

            public override bool CanEdit(out string? failureReason)
            {
                byte[] bytes;
                try
                {
                    bytes = MemoryPackSerializer.Serialize(typeof(T), _doc.Value);
                }
                catch (Exception ex)
                {
                    failureReason = ex.Message;
                    return false;
                }

                return MemoryPackJsonConverter.CanRoundTrip(bytes, typeof(T), out failureReason);
            }

            public override void ApplyJson(string json)
            {
                T value = (T)MemoryPackJsonConverter.ObjectFromJson(json, typeof(T));
                _doc.Replace(value);
            }

            public override void Dispose() => _subscription.Dispose();

            private void OnChanged(DocChange<T> change) => _notify();
        }

        private sealed class CollectionHandle<TKey, T> : CollectionHandleBase
            where TKey : notnull
            where T : class
        {
            private readonly IBag<TKey, T> _bag;
            private readonly Action _notify;
            private readonly IDisposable _subscription;

            public CollectionHandle(IBag<TKey, T> bag, Action notify)
            {
                _bag = bag;
                _notify = notify;
                _subscription = _bag.Changed.Subscribe(OnChanged);
            }

            public override string GetJson() => MemoryPackJsonConverter.ToJson(CopySnapshot(), typeof(Dictionary<TKey, T>));

            public override bool CanEdit(out string? failureReason)
            {
                byte[] bytes;
                try
                {
                    bytes = MemoryPackSerializer.Serialize(typeof(Dictionary<TKey, T>), CopySnapshot());
                }
                catch (Exception ex)
                {
                    failureReason = ex.Message;
                    return false;
                }

                return MemoryPackJsonConverter.CanRoundTrip(bytes, typeof(Dictionary<TKey, T>), out failureReason);
            }

            public override void ApplyJson(string json)
            {
                Dictionary<TKey, T>? desired = (Dictionary<TKey, T>?)MemoryPackJsonConverter.ObjectFromJson(json, typeof(Dictionary<TKey, T>));
                if (desired is null)
                    throw new InvalidOperationException("The JSON must be an object with one entry per key.");

                foreach (KeyValuePair<TKey, T> pair in desired)
                    _bag.Set(pair.Key, pair.Value);

                List<TKey> removed = new List<TKey>();
                foreach (KeyValuePair<TKey, T> pair in _bag.Snapshot)
                {
                    if (!desired.ContainsKey(pair.Key))
                        removed.Add(pair.Key);
                }

                foreach (TKey key in removed)
                    _bag.Remove(key);
            }

            public override IReadOnlyList<object> GetEntryKeys()
            {
                List<object> keys = new List<object>(_bag.Count);
                foreach (KeyValuePair<TKey, T> pair in _bag.Snapshot)
                    keys.Add(pair.Key);
                return keys;
            }

            public override string GetEntryJson(object key) => MemoryPackJsonConverter.ToJson(_bag.Get((TKey)key), typeof(T));

            public override void ApplyEntryJson(object key, string json)
            {
                T entity = (T)MemoryPackJsonConverter.ObjectFromJson(json, typeof(T));
                _bag.Set((TKey)key, entity);
            }

            public override void AddEntryJson(string json)
            {
                T entity = (T)MemoryPackJsonConverter.ObjectFromJson(json, typeof(T));
                _bag.Upsert(entity);
            }

            public override bool RemoveEntry(object key) => _bag.Remove((TKey)key);

            public override void Dispose() => _subscription.Dispose();

            private Dictionary<TKey, T> CopySnapshot()
            {
                Dictionary<TKey, T> copy = new Dictionary<TKey, T>(_bag.Count);
                foreach (KeyValuePair<TKey, T> pair in _bag.Snapshot)
                    copy[pair.Key] = pair.Value;
                return copy;
            }

            private void OnChanged(BagChange<TKey, T> change) => _notify();
        }
    }
}
