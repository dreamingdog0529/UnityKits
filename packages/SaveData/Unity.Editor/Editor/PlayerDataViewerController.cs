using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityKits.SaveData.Editor
{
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
        }

        public IReadOnlyList<LoadedSave> LoadScannedSaves()
        {
            List<LoadedSave> result = new List<LoadedSave>();
            if (Schema is null)
                return result;

            foreach (SaveLocation location in Saves)
            {
                LoadedSave? save = SaveDataStore.TryLoad(location, Schema, out _);
                if (save is not null)
                    result.Add(save);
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

            foreach (DocumentEntry entry in CurrentSave.Documents)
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

        public bool ApplyJson(string storageKey, string json, out string? error)
        {
            error = null;
            if (CurrentSave is null || Schema is null)
            {
                error = "No save is loaded.";
                return false;
            }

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
            {
                error = $"Document '{storageKey}' does not exist in this save.";
                return false;
            }

            if (target.State != DocumentState.Editable)
            {
                error = $"Document '{storageKey}' is not editable ({target.State}).";
                return false;
            }

            byte[] newBytes;
            try
            {
                LiveSessionView.ValidateNoDuplicateJsonKeys(json);
                newBytes = MemoryPackJsonConverter.FromJson(json, target.Descriptor!.PayloadType);
            }
            catch (Exception ex)
            {
                error = $"JSON error: {ex.Message}";
                return false;
            }

            try
            {
                CurrentSave = SaveDataStore.WriteDocument(CurrentSave, storageKey, newBytes, Schema);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }

            return true;
        }

        private void LoadSelected()
        {
            if (Schema is null)
            {
                CurrentSave = null;
                LoadError = "Select a session type first.";
                return;
            }

            CurrentSave = SaveDataStore.TryLoad(SelectedSave!, Schema, out string? error);
            LoadError = CurrentSave is null ? (error ?? "No save found (manifest.bin is missing).") : null;
        }
    }
}
