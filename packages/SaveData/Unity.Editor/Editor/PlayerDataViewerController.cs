using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Editor
{
    public enum ConflictDiffKind
    {
        AddedInDraft = 0,
        Modified = 1,
        RemovedByDraft = 2,
        ChangedExternally = 3,
    }

    public sealed class ConflictDiffEntry
    {
        public ConflictDiffEntry(
            string path,
            ConflictDiffKind kind,
            string? baseValue,
            string? currentValue,
            string? draftValue,
            bool isDeletionCandidate
        )
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Kind = kind;
            BaseValue = baseValue;
            CurrentValue = currentValue;
            DraftValue = draftValue;
            IsDeletionCandidate = isDeletionCandidate;
        }

        public string Path { get; }

        public ConflictDiffKind Kind { get; }

        public string? BaseValue { get; }

        public string? CurrentValue { get; }

        public string? DraftValue { get; }

        public bool IsDeletionCandidate { get; }
    }

    public sealed class DocumentConflictInfo
    {
        public DocumentConflictInfo(
            bool isLive,
            string documentLabel,
            long expectedVersion,
            long? currentVersion,
            string? baseJson,
            string? currentJson,
            string draftJson,
            IReadOnlyList<ConflictDiffEntry> entries,
            string message
        )
        {
            IsLive = isLive;
            DocumentLabel = documentLabel ?? string.Empty;
            ExpectedVersion = expectedVersion;
            CurrentVersion = currentVersion;
            BaseJson = baseJson;
            CurrentJson = currentJson;
            DraftJson = draftJson ?? string.Empty;
            Entries = entries ?? Array.Empty<ConflictDiffEntry>();
            Message = message ?? string.Empty;

            List<ConflictDiffEntry> deletions = new List<ConflictDiffEntry>();
            foreach (ConflictDiffEntry entry in Entries)
            {
                if (entry.IsDeletionCandidate)
                    deletions.Add(entry);
            }

            DeletionCandidates = deletions;
        }

        public bool IsLive { get; }

        public string DocumentLabel { get; }

        public long ExpectedVersion { get; }

        public long? CurrentVersion { get; }

        public string? BaseJson { get; }

        public string? CurrentJson { get; }

        public string DraftJson { get; }

        public IReadOnlyList<ConflictDiffEntry> Entries { get; }

        public IReadOnlyList<ConflictDiffEntry> DeletionCandidates { get; }

        public string Message { get; }

        public static DocumentConflictInfo Build(
            bool isLive,
            string documentLabel,
            long expectedVersion,
            long? currentVersion,
            string? baseJson,
            string? currentJson,
            string draftJson,
            string message
        )
        {
            List<ConflictDiffEntry> entries = ComputeDiffEntries(baseJson, currentJson, draftJson);
            return new DocumentConflictInfo(
                isLive,
                documentLabel,
                expectedVersion,
                currentVersion,
                baseJson,
                currentJson,
                draftJson,
                entries,
                message
            );
        }

        private static List<ConflictDiffEntry> ComputeDiffEntries(
            string? baseJson,
            string? currentJson,
            string draftJson
        )
        {
            List<ConflictDiffEntry> result = new List<ConflictDiffEntry>();
            JObject? baseObj = TryParseObject(baseJson);
            JObject? currentObj = TryParseObject(currentJson);
            JObject? draftObj = TryParseObject(draftJson);

            if (currentObj is null || draftObj is null)
            {
                if (!string.Equals(currentJson, draftJson, StringComparison.Ordinal))
                {
                    result.Add(
                        new ConflictDiffEntry(
                            path: "(root)",
                            ConflictDiffKind.Modified,
                            baseJson,
                            currentJson,
                            draftJson,
                            isDeletionCandidate: false
                        )
                    );
                }

                return result;
            }

            SortedSet<string> keys = new SortedSet<string>(StringComparer.Ordinal);
            if (baseObj is not null)
            {
                foreach (JProperty p in baseObj.Properties())
                    keys.Add(p.Name);
            }

            foreach (JProperty p in currentObj.Properties())
                keys.Add(p.Name);
            foreach (JProperty p in draftObj.Properties())
                keys.Add(p.Name);

            foreach (string key in keys)
            {
                JToken? baseToken = baseObj?[key];
                JToken? currentToken = currentObj[key];
                JToken? draftToken = draftObj[key];

                if (currentToken is null && draftToken is null)
                    continue;

                if (currentToken is not null && draftToken is null)
                {
                    result.Add(
                        new ConflictDiffEntry(
                            key,
                            ConflictDiffKind.RemovedByDraft,
                            FormatToken(baseToken),
                            FormatToken(currentToken),
                            draftValue: null,
                            isDeletionCandidate: true
                        )
                    );
                    continue;
                }

                if (currentToken is null && draftToken is not null)
                {
                    result.Add(
                        new ConflictDiffEntry(
                            key,
                            ConflictDiffKind.AddedInDraft,
                            FormatToken(baseToken),
                            currentValue: null,
                            FormatToken(draftToken),
                            isDeletionCandidate: false
                        )
                    );
                    continue;
                }

                if (!JToken.DeepEquals(currentToken, draftToken))
                {
                    bool unchangedFromBase = baseToken is not null && JToken.DeepEquals(baseToken, draftToken);
                    result.Add(
                        new ConflictDiffEntry(
                            key,
                            unchangedFromBase ? ConflictDiffKind.ChangedExternally : ConflictDiffKind.Modified,
                            FormatToken(baseToken),
                            FormatToken(currentToken),
                            FormatToken(draftToken),
                            isDeletionCandidate: false
                        )
                    );
                }
            }

            return result;
        }

        private static JObject? TryParseObject(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;
            try
            {
                return MemoryPackJsonConverter.ParseStrictToken(json!) as JObject;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string? FormatToken(JToken? token) => token?.ToString(Formatting.None);
    }

    public enum OfflineApplyStatus
    {
        Applied = 0,
        GenerationConflict = 1,
        ValidationError = 2,
        NotEditable = 3,
        Failed = 4,
    }

    public sealed class OfflineApplyResult
    {
        public OfflineApplyResult(
            OfflineApplyStatus status,
            string? error,
            long? expectedGeneration = null,
            long? actualGeneration = null,
            string? currentJson = null
        )
        {
            Status = status;
            Error = error;
            ExpectedGeneration = expectedGeneration;
            ActualGeneration = actualGeneration;
            CurrentJson = currentJson;
        }

        public OfflineApplyStatus Status { get; }

        public string? Error { get; }

        public long? ExpectedGeneration { get; }

        public long? ActualGeneration { get; }

        public string? CurrentJson { get; }

        public bool WasApplied => Status == OfflineApplyStatus.Applied;

        public static OfflineApplyResult Applied() => new OfflineApplyResult(OfflineApplyStatus.Applied, error: null);

        public static OfflineApplyResult GenerationConflict(
            long expectedGeneration,
            long actualGeneration,
            string? currentJson,
            string error
        ) =>
            new OfflineApplyResult(
                OfflineApplyStatus.GenerationConflict,
                error,
                expectedGeneration,
                actualGeneration,
                currentJson
            );

        public static OfflineApplyResult ValidationError(string error) =>
            new OfflineApplyResult(OfflineApplyStatus.ValidationError, error);

        public static OfflineApplyResult NotEditable(string error) =>
            new OfflineApplyResult(OfflineApplyStatus.NotEditable, error);

        public static OfflineApplyResult Failed(string error) =>
            new OfflineApplyResult(OfflineApplyStatus.Failed, error);
    }

    public sealed class DocumentView
    {
        public DocumentView(DocumentEntry entry, string? json, string? jsonError)
        {
            Entry = entry;
            Json = json;
            JsonError = jsonError;
        }

        public DocumentEntry Entry { get; }

        public string? Json { get; }

        public string? JsonError { get; }

        public bool CanEdit => Entry.State == DocumentState.Editable;
    }

    public sealed class PlayerDataViewerController
    {
        public IReadOnlyList<Type> SessionTypes { get; private set; } = Array.Empty<Type>();

        public SessionSchema? Schema { get; private set; }

        public IReadOnlyList<SaveLocation> Saves { get; private set; } = Array.Empty<SaveLocation>();

        public SaveLocation? SelectedSave { get; private set; }

        public LoadedSave? CurrentSave { get; private set; }

        public string? LoadError { get; private set; }

        public SaveLoadStatus LastLoadStatus { get; private set; } = SaveLoadStatus.NotFound;

        public void RefreshSessionTypes()
        {
            List<Type> discovered = SessionSchemaResolver.FindSessionTypes();
            List<Type> result = new List<Type>(discovered.Count);
            foreach (Type type in discovered)
            {
                if (!IsFromTestAssembly(type))
                    result.Add(type);
            }

            SessionTypes = result;
        }

        private static bool IsFromTestAssembly(Type type)
        {
            foreach (AssemblyName referenced in type.Assembly.GetReferencedAssemblies())
            {
                if (string.Equals(referenced.Name, "nunit.framework", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        public void SelectSession(Type sessionType)
        {
            if (sessionType is null)
                throw new ArgumentNullException(nameof(sessionType));

            Schema = SessionSchemaResolver.Resolve(sessionType);

            if (SelectedSave is not null)
                LoadSelected();
        }

        public void Scan(string rootPath)
        {
            Saves = SaveDataStore.FindSaves(rootPath);
            SelectedSave = null;
            CurrentSave = null;
            LoadError = null;
            LastLoadStatus = SaveLoadStatus.NotFound;
        }

        internal void ScanRootOnly(string rootPath)
        {
            Saves = SaveDataStore.FindSaves(rootPath);
        }

        public IReadOnlyList<SaveLoadResult> LoadScannedSavesDetailed()
        {
            List<SaveLoadResult> result = new List<SaveLoadResult>(Saves.Count);
            if (Schema is null)
                return result;

            foreach (SaveLocation location in Saves)
                result.Add(SaveDataStore.Load(location, Schema));

            return result;
        }

        public IReadOnlyList<LoadedSave> LoadScannedSaves()
        {
            IReadOnlyList<SaveLoadResult> detailed = LoadScannedSavesDetailed();
            List<LoadedSave> result = new List<LoadedSave>(detailed.Count);
            foreach (SaveLoadResult item in detailed)
            {
                if (item.Status == SaveLoadStatus.Loaded && item.Save is not null)
                    result.Add(item.Save);
            }

            return result;
        }

        public void SelectSave(SaveLocation location)
        {
            SelectedSave = location ?? throw new ArgumentNullException(nameof(location));
            LoadSelected();
        }

        public void Reload()
        {
            if (SelectedSave is not null)
                LoadSelected();
        }

        public DocumentView? GetDocumentView(string storageKey)
        {
            if (CurrentSave is null)
                return null;

            return GetDocumentViewFromSave(CurrentSave, storageKey);
        }

        public bool ApplyJson(string storageKey, string json, out string? error)
        {
            OfflineApplyResult result = ApplyJsonDetailed(storageKey, json);
            error = result.Error;
            return result.WasApplied;
        }

        public OfflineApplyResult ApplyJsonDetailed(string storageKey, string json)
        {
            if (CurrentSave is null || Schema is null)
                return OfflineApplyResult.NotEditable("No save is loaded.");

            DocumentEntry? target = null;
            foreach (DocumentEntry entry in CurrentSave.Documents)
            {
                if (string.Equals(entry.StorageKey, storageKey, StringComparison.Ordinal))
                {
                    target = entry;
                    break;
                }
            }

            if (target is null)
                return OfflineApplyResult.NotEditable($"Document '{storageKey}' does not exist in this save.");

            if (target.State != DocumentState.Editable)
                return OfflineApplyResult.NotEditable($"Document '{storageKey}' is not editable ({target.State}).");

            byte[] newBytes;
            try
            {
                newBytes = MemoryPackJsonConverter.FromJson(json, target.Descriptor!.PayloadType);
            }
            catch (Exception ex)
            {
                return OfflineApplyResult.ValidationError($"JSON error: {ex.Message}");
            }

            try
            {
                CurrentSave = SaveDataStore.WriteDocument(CurrentSave, storageKey, newBytes, Schema);
                return OfflineApplyResult.Applied();
            }
            catch (SaveGenerationConflictException ex)
            {
                // 競合時に CurrentSave の世代を自動で付け替えず、現在値の比較材料だけを別読取で取得する。
                string? currentJson = null;
                SaveLoadResult latest = SaveDataStore.Load(CurrentSave.Location, Schema);
                if (latest.Status == SaveLoadStatus.Loaded && latest.Save is not null)
                    currentJson = GetDocumentViewFromSave(latest.Save, storageKey)?.Json;

                return OfflineApplyResult.GenerationConflict(
                    ex.ExpectedGeneration,
                    ex.ActualGeneration,
                    currentJson,
                    ex.Message
                );
            }
            catch (Exception ex)
            {
                return OfflineApplyResult.Failed(ex.Message);
            }
        }

        private static DocumentView? GetDocumentViewFromSave(LoadedSave save, string storageKey)
        {
            foreach (DocumentEntry entry in save.Documents)
            {
                if (!string.Equals(entry.StorageKey, storageKey, StringComparison.Ordinal))
                    continue;

                if (entry.Descriptor is null || entry.State == DocumentState.Unreadable)
                    return new DocumentView(entry, json: null, jsonError: null);

                try
                {
                    string json = MemoryPackJsonConverter.ToJson(entry.Bytes, entry.Descriptor.PayloadType);
                    return new DocumentView(entry, json, jsonError: null);
                }
                catch (Exception ex)
                {
                    return new DocumentView(entry, json: null, jsonError: ex.Message);
                }
            }

            return null;
        }

        private void LoadSelected()
        {
            if (Schema is null)
            {
                CurrentSave = null;
                LoadError = "Select a session type first.";
                LastLoadStatus = SaveLoadStatus.Failed;
                return;
            }

            SaveLoadResult result = SaveDataStore.Load(SelectedSave!, Schema);
            LastLoadStatus = result.Status;
            CurrentSave = result.Save;
            LoadError = result.Status switch
            {
                SaveLoadStatus.Loaded => null,
                SaveLoadStatus.Failed => result.Error ?? "Failed to read save data.",
                _ => "No save found (manifest.bin is missing).",
            };
        }
    }
}
