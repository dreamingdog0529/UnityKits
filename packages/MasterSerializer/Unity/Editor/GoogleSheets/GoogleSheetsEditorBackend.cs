using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityKits.MasterSerializer.GoogleSheets;

namespace UnityKits.MasterSerializer.Editor.GoogleSheets
{
    internal sealed class GoogleSheetsEditorBackend : IGoogleSheetsEditorBackend
    {
        public async Task<IReadOnlyList<TemplateSyncResult>> SyncTemplatesAsync(
            MasterDataImportSettings settings,
            IReadOnlyList<IMasterRegistry> registries,
            TemplateSyncMode mode,
            IProgress<string>? progress,
            CancellationToken cancellationToken
        )
        {
            ValidateDriveSettings(settings);
            var registriesByNamespace = MapByNamespace(registries);

            progress?.Report("Authenticating with Google...");
            var auth = CreateAuthOptions(settings);
            var workspaceOptions = new GoogleWorkspaceOptions(settings.DriveRootFolderId, settings.MasterDataVersion);

            var results = new List<TemplateSyncResult>();
            var settingsChanged = false;

            using var workspace = await GoogleSheetsWorkspace
                .CreateAsync(auth, workspaceOptions, cancellationToken: cancellationToken)
                .ConfigureAwait(true);
            var pipeline = new MasterSyncPipeline();

            for (var i = 0; i < settings.Namespaces.Count; i++)
            {
                var entry = settings.Namespaces[i];
                if (!registriesByNamespace.TryGetValue(entry.NamespaceName, out var registry))
                {
                    throw new InvalidOperationException(
                        $"No IMasterRegistry is registered for namespace '{entry.NamespaceName}'."
                    );
                }

                progress?.Report($"Syncing namespace '{entry.NamespaceName}' ({i + 1}/{settings.Namespaces.Count})...");
                var existingId = string.IsNullOrWhiteSpace(entry.SpreadsheetId) ? null : entry.SpreadsheetId;
                var info = await workspace
                    .EnsureNamespaceAsync(entry.NamespaceName, existingId, cancellationToken)
                    .ConfigureAwait(true);

                if (!string.Equals(info.SpreadsheetId, entry.SpreadsheetId, StringComparison.Ordinal))
                {
                    settings.SetNamespaceSpreadsheetId(entry.NamespaceName, info.SpreadsheetId);
                    settingsChanged = true;
                }

                using var store = workspace.OpenStore(info.SpreadsheetId);
                var synced = await pipeline
                    .SyncTemplatesAsync(new[] { new MasterNamespaceSource(store, registry) }, mode, cancellationToken)
                    .ConfigureAwait(true);
                results.AddRange(synced);
            }

            if (settingsChanged)
            {
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssets();
            }

            return results;
        }

        public async Task<(IReadOnlyList<MasterNamespaceSource> Sources, IDisposable Lease)> CreateSourcesAsync(
            MasterDataImportSettings settings,
            IReadOnlyList<IMasterRegistry> registries,
            CancellationToken cancellationToken
        )
        {
            ValidateOAuthClientSecretPath(settings);
            if (settings.Namespaces.Count == 0)
            {
                throw new InvalidOperationException("No namespaces are configured.");
            }

            var registriesByNamespace = MapByNamespace(registries);
            var auth = CreateAuthOptions(settings);
            var sources = new List<MasterNamespaceSource>(settings.Namespaces.Count);
            var disposables = new CompositeDisposable();

            try
            {
                foreach (var entry in settings.Namespaces)
                {
                    if (string.IsNullOrWhiteSpace(entry.SpreadsheetId))
                    {
                        throw new InvalidOperationException(
                            $"Namespace '{entry.NamespaceName}' has no Spreadsheet Id configured."
                        );
                    }

                    if (!registriesByNamespace.TryGetValue(entry.NamespaceName, out var registry))
                    {
                        throw new InvalidOperationException(
                            $"No IMasterRegistry is registered for namespace '{entry.NamespaceName}'."
                        );
                    }

                    var store = await GoogleSheetsTableStore
                        .CreateAsync(auth, entry.SpreadsheetId, cancellationToken: cancellationToken)
                        .ConfigureAwait(true);
                    disposables.Add(store);
                    sources.Add(new MasterNamespaceSource(store, registry));
                }

                return (sources, disposables);
            }
            catch
            {
                disposables.Dispose();
                throw;
            }
        }

        static Dictionary<string, IMasterRegistry> MapByNamespace(IReadOnlyList<IMasterRegistry> registries)
        {
            var map = new Dictionary<string, IMasterRegistry>(registries.Count, StringComparer.Ordinal);
            for (var i = 0; i < registries.Count; i++)
            {
                map[registries[i].Namespace] = registries[i];
            }

            return map;
        }

        static GoogleAuthOptions CreateAuthOptions(MasterDataImportSettings settings) =>
            GoogleAuthOptions.FromOAuthUser(settings.OAuthClientSecretPath, settings.OAuthTokenStoreDirectory);

        static void ValidateOAuthClientSecretPath(MasterDataImportSettings settings)
        {
            if (string.IsNullOrWhiteSpace(settings.OAuthClientSecretPath))
            {
                throw new InvalidOperationException("OAuth Client Secret Path is not configured.");
            }

            if (!File.Exists(settings.OAuthClientSecretPath))
            {
                throw new FileNotFoundException(
                    "OAuth Client Secret file was not found.",
                    settings.OAuthClientSecretPath
                );
            }
        }

        static void ValidateDriveSettings(MasterDataImportSettings settings)
        {
            ValidateOAuthClientSecretPath(settings);
            if (string.IsNullOrWhiteSpace(settings.DriveRootFolderId))
            {
                throw new InvalidOperationException("Drive Root Folder Id is not configured.");
            }

            if (string.IsNullOrWhiteSpace(settings.MasterDataVersion))
            {
                throw new InvalidOperationException("Master Data Version is not configured.");
            }
        }

        sealed class CompositeDisposable : IDisposable
        {
            readonly List<IDisposable> _items = new();

            public void Add(IDisposable item) => _items.Add(item);

            public void Dispose()
            {
                for (var i = _items.Count - 1; i >= 0; i--)
                {
                    _items[i].Dispose();
                }
            }
        }
    }
}
