using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using MemoryPack;
using Newtonsoft.Json.Linq;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.Unity;

namespace UnityKits.SaveData.Editor
{
    public enum LiveApplyStatus
    {
        Applied = 0,
        AppliedWithNotificationError = 1,
        VersionConflict = 2,
        ValidationError = 3,
        ReadOnly = 4,
        RegistrationExpired = 5,
        Failed = 6,
    }

    public sealed class LiveApplyResult
    {
        public LiveApplyResult(
            LiveApplyStatus status,
            string? error,
            long? currentVersion = null,
            string? currentJson = null
        )
        {
            Status = status;
            Error = error;
            CurrentVersion = currentVersion;
            CurrentJson = currentJson;
        }

        public LiveApplyStatus Status { get; }

        public string? Error { get; }

        public long? CurrentVersion { get; }

        public string? CurrentJson { get; }

        public bool WasApplied => Status is LiveApplyStatus.Applied or LiveApplyStatus.AppliedWithNotificationError;

        public static LiveApplyResult Applied() => new LiveApplyResult(LiveApplyStatus.Applied, error: null);

        public static LiveApplyResult AppliedWithNotificationError(
            long? currentVersion,
            string? currentJson,
            string error
        ) => new LiveApplyResult(LiveApplyStatus.AppliedWithNotificationError, error, currentVersion, currentJson);

        public static LiveApplyResult VersionConflict(long? currentVersion, string? currentJson, string error) =>
            new LiveApplyResult(LiveApplyStatus.VersionConflict, error, currentVersion, currentJson);

        public static LiveApplyResult ValidationError(string error) =>
            new LiveApplyResult(LiveApplyStatus.ValidationError, error);

        public static LiveApplyResult ReadOnly(string? error) =>
            new LiveApplyResult(LiveApplyStatus.ReadOnly, error ?? "Document is read-only.");

        public static LiveApplyResult RegistrationExpired(string error) =>
            new LiveApplyResult(LiveApplyStatus.RegistrationExpired, error);

        public static LiveApplyResult Failed(string error) => new LiveApplyResult(LiveApplyStatus.Failed, error);
    }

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
        private const string UnsupportedAtomicStoreReason =
            "This live store does not support atomic version-checked edits and is view-only.";

        private readonly ISaveSession _session;
        private readonly long? _registrationId;
        private readonly List<LiveDocumentDescriptor> _documents = new List<LiveDocumentDescriptor>();
        private readonly Dictionary<string, Handle> _handles = new Dictionary<string, Handle>(StringComparer.Ordinal);
        private readonly Action _onSessionEvent;
        private readonly Action<bool> _onDirtyChanged;
        private int _changeFlag;
        private bool _disposed;

        public LiveSessionView(ISaveSession session)
            : this(session, registrationId: null) { }

        public LiveSessionView(ISaveSession session, long? registrationId)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            if (registrationId.HasValue && registrationId.Value <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(registrationId),
                    registrationId.Value,
                    "Registration id must be positive."
                );
            }

            _registrationId = registrationId;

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

        internal static JsonLoadSettings StrictJsonLoadSettings => MemoryPackJsonConverter.StrictJsonLoadSettings;

        internal static void ValidateNoDuplicateJsonKeys(string json) => MemoryPackJsonConverter.ParseStrictToken(json);

        internal ISaveSession Session => _session;

        internal long? RegistrationId => _registrationId;

        public IReadOnlyList<LiveDocumentDescriptor> Documents => _documents;

        public string GetJson(string propertyName) => GetHandle(propertyName).GetJson();

        public string GetJsonWithVersion(string propertyName, out long version) =>
            GetHandle(propertyName).GetJsonWithVersion(out version);

        public bool CanEdit(string propertyName, out string? failureReason)
        {
            if (_disposed)
            {
                failureReason = "Live session view has been disposed.";
                return false;
            }

            if (_registrationId.HasValue && !LiveSessionRegistry.IsRegistered(_registrationId.Value, _session))
            {
                failureReason = "Live session registration has expired.";
                return false;
            }

            return GetHandle(propertyName).CanEdit(out failureReason);
        }

        public bool ApplyJson(string propertyName, long expectedVersion, string json, out string? error)
        {
            LiveApplyResult result = ApplyJsonDetailed(propertyName, expectedVersion, json);
            error = result.Error;
            return result.WasApplied;
        }

        public LiveApplyResult ApplyJsonDetailed(string propertyName, long expectedVersion, string json)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));

            if (_disposed)
                return LiveApplyResult.RegistrationExpired("Live session view has been disposed.");

            Handle handle = GetHandle(propertyName);
            if (!handle.CanEdit(out string? reason))
                return LiveApplyResult.ReadOnly(reason);

            object prepared;
            try
            {
                prepared = handle.PrepareValue(json);
            }
            catch (Exception ex)
            {
                return LiveApplyResult.ValidationError(ex.Message);
            }

            bool committed;
            Action? notify = null;
            bool registrationExpired = false;
            try
            {
                if (_registrationId.HasValue)
                {
                    // 登録の生存とストアの版照合を同一クリティカルセクションで確定し、失効後の書込を防ぐ。
                    bool alive = LiveSessionRegistry.TryExecuteWhileRegistered(
                        _registrationId.Value,
                        _session,
                        () => handle.TryCommitPrepared(expectedVersion, prepared, out notify),
                        out committed
                    );
                    if (!alive)
                        registrationExpired = true;
                }
                else
                {
                    committed = handle.TryCommitPrepared(expectedVersion, prepared, out notify);
                }
            }
            catch (Exception ex)
            {
                return LiveApplyResult.Failed(ex.Message);
            }

            if (registrationExpired)
            {
                return LiveApplyResult.RegistrationExpired(
                    "Live session registration has expired. Unapplied edits are kept read-only."
                );
            }

            if (!committed)
            {
                string? currentJson = null;
                long? currentVersion = null;
                try
                {
                    currentJson = handle.GetJsonWithVersion(out long v);
                    currentVersion = v;
                }
                catch
                {
                    // 現在値の再取得に失敗しても競合事実自体は返す。
                }

                return LiveApplyResult.VersionConflict(currentVersion, currentJson, handle.ConflictMessage);
            }

            if (notify is not null)
            {
                try
                {
                    notify();
                }
                catch (Exception ex)
                {
                    string? latestJson = null;
                    long? latestVersion = null;
                    try
                    {
                        latestJson = handle.GetJsonWithVersion(out long v);
                        latestVersion = v;
                    }
                    catch
                    {
                        // 反映済み通知失敗の分類自体は維持する。
                    }

                    return LiveApplyResult.AppliedWithNotificationError(
                        latestVersion,
                        latestJson,
                        $"Changes were applied to the live session, but a notification subscriber threw an error: {ex.Message}"
                    );
                }
            }

            return LiveApplyResult.Applied();
        }

        public IReadOnlyList<object> GetEntryKeys(string propertyName) => GetCollection(propertyName).GetEntryKeys();

        public string GetEntryJson(string propertyName, object key) => GetCollection(propertyName).GetEntryJson(key);

        public bool ApplyEntryJson(string propertyName, object key, string json, out string? error)
        {
            if (json is null)
                throw new ArgumentNullException(nameof(json));

            if (_disposed)
            {
                error = "Live session view has been disposed.";
                return false;
            }

            if (_registrationId.HasValue && !LiveSessionRegistry.IsRegistered(_registrationId.Value, _session))
            {
                error = "Live session registration has expired.";
                return false;
            }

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

            if (_disposed)
            {
                error = "Live session view has been disposed.";
                return false;
            }

            if (_registrationId.HasValue && !LiveSessionRegistry.IsRegistered(_registrationId.Value, _session))
            {
                error = "Live session registration has expired.";
                return false;
            }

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

        public bool RemoveEntry(string propertyName, object key)
        {
            if (_disposed)
                return false;
            if (_registrationId.HasValue && !LiveSessionRegistry.IsRegistered(_registrationId.Value, _session))
                return false;
            return GetCollection(propertyName).RemoveEntry(key);
        }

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
            object? store = property.GetValue(session);
            if (store is null)
                throw new InvalidOperationException($"Live document property '{property.Name}' returned null.");
            return (Handle)Activator.CreateInstance(handleType, store, notify)!;
        }

        private static Handle CreateCollectionHandle(
            Type handleType,
            ISaveSession session,
            PropertyInfo property,
            Action notify
        )
        {
            object? store = property.GetValue(session);
            if (store is null)
                throw new InvalidOperationException($"Live document property '{property.Name}' returned null.");
            return (Handle)Activator.CreateInstance(handleType, store, notify)!;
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
            public abstract string ConflictMessage { get; }
            public abstract string GetJson();
            public abstract string GetJsonWithVersion(out long version);
            public abstract bool CanEdit(out string? failureReason);
            public abstract object PrepareValue(string json);
            public abstract bool TryCommitPrepared(long expectedVersion, object prepared, out Action? notify);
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
            private readonly DocStore<T>? _store;
            private readonly Action _notify;
            private readonly Action<DocChange<T>> _onChanged;

            public SingleHandle(IDoc<T> doc, Action notify)
            {
                _doc = doc;
                _store = doc as DocStore<T>;
                _notify = notify;
                _onChanged = OnChanged;
                _doc.Changed += _onChanged;
            }

            public override string ConflictMessage =>
                "Document was modified concurrently. Review the differences or reload the latest value before applying.";

            public override string GetJson() => MemoryPackJsonConverter.ToJson(_doc.Value, typeof(T));

            public override string GetJsonWithVersion(out long version)
            {
                if (_store is not null)
                {
                    EditSnapshot snapshot = _store.CaptureForEdit();
                    version = snapshot.Version;
                    return MemoryPackJsonConverter.ToJson(snapshot.Value, typeof(T));
                }

                version = 0;
                return GetJson();
            }

            public override bool CanEdit(out string? failureReason)
            {
                if (_store is null)
                {
                    failureReason = UnsupportedAtomicStoreReason;
                    return false;
                }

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

            public override object PrepareValue(string json) => MemoryPackJsonConverter.ObjectFromJson(json, typeof(T));

            public override bool TryCommitPrepared(long expectedVersion, object prepared, out Action? notify)
            {
                if (_store is null)
                    throw new InvalidOperationException(UnsupportedAtomicStoreReason);

                return _store.TryReplaceForEdit(expectedVersion, prepared, out notify);
            }

            public override void Dispose() => _doc.Changed -= _onChanged;

            private void OnChanged(DocChange<T> change) => _notify();
        }

        private sealed class CollectionHandle<TKey, T> : CollectionHandleBase
            where TKey : notnull
            where T : class
        {
            private readonly IBag<TKey, T> _bag;
            private readonly BagStore<TKey, T>? _store;
            private readonly Action _notify;
            private readonly Action<BagChange<TKey, T>> _onChanged;

            public CollectionHandle(IBag<TKey, T> bag, Action notify)
            {
                _bag = bag;
                _store = bag as BagStore<TKey, T>;
                _notify = notify;
                _onChanged = OnChanged;
                _bag.Changed += _onChanged;
            }

            public override string ConflictMessage =>
                "Collection was modified concurrently. Review the differences or reload the latest value before applying.";

            public override string GetJson() =>
                MemoryPackJsonConverter.ToJson(CopySnapshot(), typeof(Dictionary<TKey, T>));

            public override string GetJsonWithVersion(out long version)
            {
                if (_store is not null)
                {
                    EditSnapshot snapshot = _store.CaptureForEdit();
                    version = snapshot.Version;
                    return MemoryPackJsonConverter.ToJson(snapshot.Value, typeof(Dictionary<TKey, T>));
                }

                version = 0;
                return GetJson();
            }

            public override bool CanEdit(out string? failureReason)
            {
                if (_store is null)
                {
                    failureReason = UnsupportedAtomicStoreReason;
                    return false;
                }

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

            public override object PrepareValue(string json) =>
                MemoryPackJsonConverter.ObjectFromJson(json, typeof(Dictionary<TKey, T>));

            public override bool TryCommitPrepared(long expectedVersion, object prepared, out Action? notify)
            {
                if (_store is null)
                    throw new InvalidOperationException(UnsupportedAtomicStoreReason);

                return _store.TryReplaceForEdit(expectedVersion, prepared, out notify);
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
                if (_store is null)
                    throw new InvalidOperationException(UnsupportedAtomicStoreReason);

                T entity = (T)MemoryPackJsonConverter.ObjectFromJson(json, typeof(T));
                _store.Set((TKey)key, entity);
            }

            public override void AddEntryJson(string json)
            {
                if (_store is null)
                    throw new InvalidOperationException(UnsupportedAtomicStoreReason);

                T entity = (T)MemoryPackJsonConverter.ObjectFromJson(json, typeof(T));
                _store.Upsert(entity);
            }

            public override bool RemoveEntry(object key)
            {
                if (_store is null)
                    throw new InvalidOperationException(UnsupportedAtomicStoreReason);

                return _store.Remove((TKey)key);
            }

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
