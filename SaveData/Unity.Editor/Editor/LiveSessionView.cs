using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using MemoryPack;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Schema;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Editor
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
        private readonly Action _onSessionEvent;
        private readonly Action<bool> _onDirtyChanged;
        private int _changeFlag;
        private bool _disposed;

        public LiveSessionView(ISaveSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));

            Action notify = SetChangeFlag;
            try
            {
                foreach (
                    PropertyInfo property in session
                        .GetType()
                        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                )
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
                        descriptor = new LiveDocumentDescriptor(
                            property.Name,
                            isCollection: false,
                            arguments[0],
                            keyType: null
                        );
                        handle = CreateHandle(
                            typeof(SingleHandle<>).MakeGenericType(arguments),
                            session,
                            property,
                            notify
                        );
                    }
                    else if (definition == typeof(IBag<,>))
                    {
                        descriptor = new LiveDocumentDescriptor(
                            property.Name,
                            isCollection: true,
                            arguments[1],
                            arguments[0]
                        );
                        handle = CreateCollectionHandle(
                            typeof(CollectionHandle<,>).MakeGenericType(arguments),
                            session,
                            property,
                            notify
                        );
                    }
                    else
                    {
                        continue;
                    }

                    _documents.Add(descriptor);
                    _handles.Add(property.Name, handle);
                }
            }
            catch
            {
                foreach (KeyValuePair<string, Handle> pair in _handles)
                    pair.Value.Dispose();
                _handles.Clear();
                _documents.Clear();
                throw;
            }

            _onSessionEvent = SetChangeFlag;
            _onDirtyChanged = OnDirtyChanged;
            _session.Loaded += _onSessionEvent;
            _session.Committed += _onSessionEvent;
            _session.DirtyChanged += _onDirtyChanged;
        }

        public IReadOnlyList<LiveDocumentDescriptor> Documents => _documents;

        public string GetJson(string propertyName) => GetHandle(propertyName).GetJson();

        public bool CanEdit(string propertyName, out string? failureReason) =>
            GetHandle(propertyName).CanEdit(out failureReason);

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
            if (!handle.CanEdit(out string? reason))
            {
                error = reason;
                return false;
            }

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
            if (!handle.CanEdit(out string? reason))
            {
                error = reason;
                return false;
            }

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

            _session.Loaded -= _onSessionEvent;
            _session.Committed -= _onSessionEvent;
            _session.DirtyChanged -= _onDirtyChanged;
            foreach (KeyValuePair<string, Handle> pair in _handles)
                pair.Value.Dispose();
        }

        private void OnDirtyChanged(bool isDirty) => SetChangeFlag();

        private void SetChangeFlag() => Interlocked.Exchange(ref _changeFlag, 1);

        private static Handle CreateHandle(Type handleType, ISaveSession session, PropertyInfo property, Action notify)
        {
            object store = property.GetValue(session);
            if (store is null)
                throw new InvalidOperationException($"Live document property '{property.Name}' returned null.");
            return (Handle)Activator.CreateInstance(handleType, store, notify);
        }

        private static Handle CreateCollectionHandle(
            Type handleType,
            ISaveSession session,
            PropertyInfo property,
            Action notify
        )
        {
            object store = property.GetValue(session);
            if (store is null)
                throw new InvalidOperationException($"Live document property '{property.Name}' returned null.");
            return (Handle)Activator.CreateInstance(handleType, store, notify, session);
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
            private readonly Action<DocChange<T>> _onChanged;

            public SingleHandle(IDoc<T> doc, Action notify)
            {
                _doc = doc;
                _notify = notify;
                _onChanged = OnChanged;
                _doc.Changed += _onChanged;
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

            public override void Dispose() => _doc.Changed -= _onChanged;

            private void OnChanged(DocChange<T> change) => _notify();
        }

        private sealed class CollectionHandle<TKey, T> : CollectionHandleBase
            where TKey : notnull
            where T : class
        {
            private static readonly Func<T, TKey>? _keySelector = BuildKeySelector();

            private readonly IBag<TKey, T> _bag;
            private readonly Action _notify;
            private readonly ISaveSession _session;
            private readonly Action<BagChange<TKey, T>> _onChanged;

            public CollectionHandle(IBag<TKey, T> bag, Action notify, ISaveSession session)
            {
                _bag = bag;
                _notify = notify;
                _session = session;
                _onChanged = OnChanged;
                _bag.Changed += _onChanged;
            }

            public override string GetJson() =>
                MemoryPackJsonConverter.ToJson(CopySnapshot(), typeof(Dictionary<TKey, T>));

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
                Dictionary<TKey, T>? desired = (Dictionary<TKey, T>?)
                    MemoryPackJsonConverter.ObjectFromJson(json, typeof(Dictionary<TKey, T>));
                if (desired is null)
                    throw new InvalidOperationException("The JSON must be an object with one entry per key.");

                foreach (KeyValuePair<TKey, T> pair in desired)
                {
                    if (pair.Value is null)
                        throw new InvalidOperationException($"Collection entry '{pair.Key}' must not be null.");
                    if (_keySelector is not null)
                    {
                        TKey entityKey = _keySelector(pair.Value);
                        if (!EqualityComparer<TKey>.Default.Equals(pair.Key, entityKey))
                            throw new InvalidOperationException(
                                $"Entity key '{entityKey}' does not match the provided key '{pair.Key}'."
                            );
                    }
                }

                List<TKey> removed = new List<TKey>();
                foreach (KeyValuePair<TKey, T> pair in _bag.Snapshot)
                {
                    if (!desired.ContainsKey(pair.Key))
                        removed.Add(pair.Key);
                }

                using (_session.SuppressNotifications())
                {
                    foreach (KeyValuePair<TKey, T> pair in desired)
                        _bag.Set(pair.Key, pair.Value);

                    foreach (TKey key in removed)
                        _bag.Remove(key);
                }
            }

            private static Func<T, TKey>? BuildKeySelector()
            {
                const BindingFlags declaredInstance =
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                foreach (PropertyInfo property in typeof(T).GetProperties(declaredInstance))
                {
                    if (
                        property.IsDefined(typeof(PlayerDataKeyAttribute), inherit: false)
                        && property.GetMethod is not null
                    )
                        return entity => (TKey)property.GetValue(entity);
                }

                foreach (FieldInfo field in typeof(T).GetFields(declaredInstance))
                {
                    if (field.IsDefined(typeof(PlayerDataKeyAttribute), inherit: false))
                        return entity => (TKey)field.GetValue(entity);
                }

                return null;
            }

            public override IReadOnlyList<object> GetEntryKeys()
            {
                List<object> keys = new List<object>(_bag.Count);
                foreach (KeyValuePair<TKey, T> pair in _bag.Snapshot)
                    keys.Add(pair.Key);
                return keys;
            }

            public override string GetEntryJson(object key) =>
                MemoryPackJsonConverter.ToJson(_bag[(TKey)key], typeof(T));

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

            public override void Dispose() => _bag.Changed -= _onChanged;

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
