using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Editor
{
    public sealed class SaveLocation
    {
        public SaveLocation(string directory, int? slot)
        {
            Directory = directory;
            Slot = slot;
        }

        public string Directory { get; }

        public int? Slot { get; }
    }

    public enum DocumentState
    {
        Editable,

        ReadOnlyRoundTrip,

        ReadOnlyFormatVersion,

        UnknownKey,

        Unreadable,
    }

    public sealed class DocumentEntry
    {
        public DocumentEntry(
            string storageKey,
            DocumentDescriptor? descriptor,
            byte[] bytes,
            DocumentState state,
            string? stateReason
        )
        {
            StorageKey = storageKey;
            Descriptor = descriptor;
            Bytes = bytes;
            State = state;
            StateReason = stateReason;
        }

        public string StorageKey { get; }

        public DocumentDescriptor? Descriptor { get; }

        public byte[] Bytes { get; }

        public DocumentState State { get; }

        public string? StateReason { get; }

        public int SizeBytes => Bytes.Length;
    }

    public enum SaveLoadStatus
    {
        Loaded = 0,
        NotFound = 1,
        Failed = 2,
    }

    public sealed class SaveLoadResult
    {
        public SaveLoadResult(SaveLocation location, SaveLoadStatus status, LoadedSave? save, string? error)
        {
            Location = location ?? throw new ArgumentNullException(nameof(location));
            Status = status;
            Save = save;
            Error = error;
        }

        public SaveLocation Location { get; }

        public SaveLoadStatus Status { get; }

        public LoadedSave? Save { get; }

        public string? Error { get; }

        public static SaveLoadResult Loaded(SaveLocation location, LoadedSave save) =>
            new SaveLoadResult(location, SaveLoadStatus.Loaded, save, error: null);

        public static SaveLoadResult NotFound(SaveLocation location) =>
            new SaveLoadResult(location, SaveLoadStatus.NotFound, save: null, error: null);

        public static SaveLoadResult Failed(SaveLocation location, string error) =>
            new SaveLoadResult(location, SaveLoadStatus.Failed, save: null, error: error);
    }

    public sealed class LoadedSave
    {
        public LoadedSave(
            SaveLocation location,
            int formatVersion,
            IReadOnlyList<DocumentEntry> documents,
            bool isSealed = false,
            SaveStamp? stamp = null,
            SaveGenerationMetadata? generationMetadata = null
        )
        {
            Location = location;
            FormatVersion = formatVersion;
            Documents = documents;
            IsSealed = isSealed;
            Stamp = stamp;
            GenerationMetadata = generationMetadata;
        }

        public SaveLocation Location { get; }

        public int FormatVersion { get; }

        public IReadOnlyList<DocumentEntry> Documents { get; }

        public bool IsSealed { get; }

        public SaveStamp? Stamp { get; }

        public SaveGenerationMetadata? GenerationMetadata { get; }

        public bool IsFormatVersionCurrent => FormatVersion == SaveSession.CurrentFormatVersion;
    }

    public static class SaveDataStore
    {
        private const string ManifestFileName = "manifest.bin";
        private const string PointerFileName = "current.bin";
        private const string GenerationsDirectoryName = "generations";
        private static readonly TimeSpan _viewerReadLockTimeout = TimeSpan.FromMilliseconds(150);

        public static List<SaveLocation> FindSaves(string rootDirectory, int maxDepth = 3)
        {
            List<SaveLocation> found = new List<SaveLocation>();
            if (string.IsNullOrEmpty(rootDirectory) || !System.IO.Directory.Exists(rootDirectory))
                return found;

            Scan(rootDirectory, 0, maxDepth, found);
            found.Sort(static (left, right) => string.CompareOrdinal(left.Directory, right.Directory));
            return found;
        }

        public static SaveLoadResult Load(SaveLocation location, SessionSchema schema)
        {
            if (location is null)
                throw new ArgumentNullException(nameof(location));
            if (schema is null)
                throw new ArgumentNullException(nameof(schema));

            SaveReadResult readResult;
            try
            {
                // ビューアの読取が保存ロックでエディタのメインスレッドを長時間止めないよう短い待機上限を使う。
                DirectorySaveBackend backend = new DirectorySaveBackend(
                    location.Directory,
                    NullLogger<DirectorySaveBackend>.Instance,
                    _viewerReadLockTimeout
                );
                readResult = backend
                    .ReadVerifiedDetailedAsync(static (_, loadedBundle) => loadedBundle)
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception ex)
            {
                return SaveLoadResult.Failed(location, ex.Message);
            }

            if (readResult.Outcome == SaveReadOutcome.NotFound || readResult.Bundle is null)
                return SaveLoadResult.NotFound(location);

            SaveBundle bundle = readResult.Bundle;
            SaveGenerationMetadata? metadata = readResult.Metadata;
            SaveStamp? stamp = metadata?.Stamp;
            bool formatCurrent = bundle.FormatVersion == SaveSession.CurrentFormatVersion;
            bool isSealed = metadata?.IsSealed ?? false;
            List<DocumentEntry> documents = new List<DocumentEntry>();
            foreach (KeyValuePair<string, byte[]> pair in bundle.Documents)
                documents.Add(Classify(pair.Key, pair.Value, schema, formatCurrent, isSealed));

            LoadedSave loaded = new LoadedSave(location, bundle.FormatVersion, documents, isSealed, stamp, metadata);
            return SaveLoadResult.Loaded(location, loaded);
        }

        public static LoadedSave? TryLoad(SaveLocation location, SessionSchema schema, out string? error)
        {
            SaveLoadResult result = Load(location, schema);
            error = result.Error;
            return result.Save;
        }

        public static LoadedSave WriteDocument(
            LoadedSave save,
            string storageKey,
            byte[] newBytes,
            SessionSchema schema
        )
        {
            if (save is null)
                throw new ArgumentNullException(nameof(save));
            if (storageKey is null)
                throw new ArgumentNullException(nameof(storageKey));
            if (newBytes is null)
                throw new ArgumentNullException(nameof(newBytes));
            if (schema is null)
                throw new ArgumentNullException(nameof(schema));

            if (save.IsSealed)
                throw new InvalidOperationException("Sealed saves are read-only in the viewer.");

            if (!save.Stamp.HasValue)
                throw new InvalidOperationException("Loaded save has no generation metadata; reload before writing.");

            DocumentEntry? target = null;
            foreach (DocumentEntry entry in save.Documents)
            {
                if (string.Equals(entry.StorageKey, storageKey, StringComparison.Ordinal))
                {
                    target = entry;
                    break;
                }
            }

            if (target is null)
                throw new InvalidOperationException($"Document '{storageKey}' does not exist in this save.");
            if (target.State != DocumentState.Editable)
                throw new InvalidOperationException(
                    $"Document '{storageKey}' is not editable ({target.State}): {target.StateReason}"
                );

            Dictionary<string, byte[]> documents = new Dictionary<string, byte[]>(
                save.Documents.Count,
                StringComparer.Ordinal
            );
            foreach (DocumentEntry entry in save.Documents)
                documents[entry.StorageKey] = string.Equals(entry.StorageKey, storageKey, StringComparison.Ordinal)
                    ? newBytes
                    : entry.Bytes;

            SaveBundle bundle = new SaveBundle(save.FormatVersion, documents);
            // 読込世代を条件に書込を行い、外部更新があった古い束の無条件上書きを防ぐ。
            new DirectorySaveBackend(save.Location.Directory, NullLogger<DirectorySaveBackend>.Instance)
                .WriteConditionalAsync(bundle, save.Stamp.Value.Generation)
                .AsTask()
                .GetAwaiter()
                .GetResult();

            LoadedSave? reloaded = TryLoad(save.Location, schema, out string? reloadError);
            if (reloaded is null)
                throw new InvalidOperationException($"Reload after write failed: {reloadError ?? "save disappeared"}");
            return reloaded;
        }

        private static void Scan(string directory, int depth, int maxDepth, List<SaveLocation> found)
        {
            if (
                File.Exists(Path.Combine(directory, PointerFileName))
                || File.Exists(Path.Combine(directory, ManifestFileName))
                || HasPublishedV2Generation(directory)
            )
            {
                found.Add(new SaveLocation(directory, ParseSlot(directory)));
            }

            if (depth >= maxDepth)
                return;

            string[] children;
            try
            {
                children = System.IO.Directory.GetDirectories(directory);
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            catch (IOException)
            {
                return;
            }

            foreach (string child in children)
            {
                string name = Path.GetFileName(child);
                if (name is ".staging" or "docs" or "generations")
                    continue;

                try
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                        continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                catch (IOException)
                {
                    continue;
                }

                Scan(child, depth + 1, maxDepth, found);
            }
        }

        private static bool HasPublishedV2Generation(string directory)
        {
            string generationsDir = Path.Combine(directory, GenerationsDirectoryName);
            if (!System.IO.Directory.Exists(generationsDir))
                return false;

            string[] entries;
            try
            {
                entries = System.IO.Directory.GetDirectories(generationsDir);
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }

            foreach (string entry in entries)
            {
                string name = Path.GetFileName(entry);
                if (DirectorySaveBackend.IsCanonicalV2GenerationName(name, out _))
                    return true;
            }

            return false;
        }

        private static int? ParseSlot(string directory)
        {
            string name = Path.GetFileName(directory);
            if (
                name.StartsWith("slot_", StringComparison.Ordinal)
                && int.TryParse(name.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out int slot)
            )
            {
                return slot;
            }

            return null;
        }

        private static DocumentEntry Classify(
            string storageKey,
            byte[] bytes,
            SessionSchema schema,
            bool formatCurrent,
            bool isSealed
        )
        {
            DocumentDescriptor? descriptor = null;
            foreach (DocumentDescriptor candidate in schema.Documents)
            {
                if (string.Equals(candidate.StorageKey, storageKey, StringComparison.Ordinal))
                {
                    descriptor = candidate;
                    break;
                }
            }

            if (descriptor is null)
            {
                return new DocumentEntry(
                    storageKey,
                    null,
                    bytes,
                    DocumentState.UnknownKey,
                    "Key is not declared on the selected session type."
                );
            }

            if (isSealed)
            {
                return new DocumentEntry(
                    storageKey,
                    descriptor,
                    bytes,
                    DocumentState.ReadOnlyRoundTrip,
                    "Save is sealed and read-only in the viewer."
                );
            }

            try
            {
                MemoryPackSerializer.Deserialize(descriptor.PayloadType, bytes);
            }
            catch (Exception ex)
            {
                return new DocumentEntry(
                    storageKey,
                    descriptor,
                    bytes,
                    DocumentState.Unreadable,
                    $"MemoryPack deserialization failed: {ex.Message}"
                );
            }

            if (!formatCurrent)
            {
                return new DocumentEntry(
                    storageKey,
                    descriptor,
                    bytes,
                    DocumentState.ReadOnlyFormatVersion,
                    $"Save FormatVersion differs from SaveSession.CurrentFormatVersion ({SaveSession.CurrentFormatVersion}); run migrations in game code first."
                );
            }

            if (!MemoryPackJsonConverter.CanRoundTrip(bytes, descriptor.PayloadType, out string? reason))
                return new DocumentEntry(storageKey, descriptor, bytes, DocumentState.ReadOnlyRoundTrip, reason);

            return new DocumentEntry(storageKey, descriptor, bytes, DocumentState.Editable, null);
        }
    }
}
