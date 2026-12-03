using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityKits.MasterSheet.Core;
using UnityKits.MasterSheet.Csv;
using UnityKits.MasterSheet.GoogleSync;

namespace UnityKits.MasterSheet.Unity.Editor
{
    public static class MasterDataImporter
    {
        public static async Task<string> PrepareTemplatesAsync(MasterDataImportSettings settings, IMasterTableRegistryProvider tableRegistry, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            return settings.StoreKind == MasterDataStoreKind.Csv ? await EnsureCsvTemplatesAsync(settings, tableRegistry, progress, cancellationToken).ConfigureAwait(true) : await EnsureGoogleTemplatesAsync(settings, tableRegistry.GetRegistriesByNamespace(), progress, cancellationToken).ConfigureAwait(true);
        }

        public static async Task<ValidationReport> ValidateAsync(MasterDataImportSettings settings, IMasterTableRegistryProvider tableRegistry, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            var (reports, _) = await ImportAllAsync(settings, tableRegistry, progress, cancellationToken).ConfigureAwait(true);
            return ValidationReport.Merge(reports.ToArray());
        }

        public static async Task BuildAsync(MasterDataImportSettings settings, IMasterTableRegistryProvider tableRegistry, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            var (reports, importedByBinding) = await ImportAllAsync(settings, tableRegistry, progress, cancellationToken).ConfigureAwait(true);
            ValidationReport.Merge(reports.ToArray()).ThrowIfInvalid();

            progress?.Report("Building MasterMemory binary...");
            var binary = MasterDataBuilder.Build(tableRegistry.CreateBuilder(), builder =>
            {
                foreach (var (binding, records) in importedByBinding)
                {
                    binding.Append(builder, records);
                }
            });
            MasterDataBuilder.ValidateOrThrow(() => tableRegistry.Validate(binary));

            progress?.Report("Writing and registering the asset...");
            MasterDataAddressableRegistrar.WriteAndRegister(binary, settings.TargetAssetPath, settings.Address);
        }

        public static MasterSchema? FindSchema(IMasterTableRegistryProvider tableRegistry, string tableName) => tableRegistry.GetRegistriesByNamespace().Values.SelectMany(registry => registry.Bindings).Select(binding => binding.Schema).FirstOrDefault(schema => schema.TableName == tableName);

        public static string GetCsvPath(MasterDataImportSettings settings, MasterSchema schema) => new CsvMasterSheetStore(settings.CsvRootDirectory).GetPath(schema);

        public static int ComputeColumnOffset(string path, int lineNumber, MasterSchema schema, string columnName)
        {
            var columnIndex = -1;
            for (var i = 0; i < schema.Columns.Count; i++)
            {
                if (schema.Columns[i].Name == columnName)
                {
                    columnIndex = i;
                    break;
                }
            }

            if (columnIndex <= 0)
            {
                return 1;
            }

            string? line;
            try
            {
                line = File.ReadLines(path).Skip(lineNumber - 1).FirstOrDefault();
            }
            catch (IOException)
            {
                return 1;
            }

            if (line == null)
            {
                return 1;
            }

            var cells = CsvIO.ParseLine(line);
            var offset = 1;
            for (var i = 0; i < columnIndex && i < cells.Count; i++)
            {
                offset += CsvIO.Escape(cells[i]).Length + 1;
            }

            return offset;
        }

        static async Task<string> EnsureCsvTemplatesAsync(MasterDataImportSettings settings, IMasterTableRegistryProvider tableRegistry, IProgress<string>? progress, CancellationToken cancellationToken)
        {
            var store = new CsvMasterSheetStore(settings.CsvRootDirectory);
            var bindings = tableRegistry.GetRegistriesByNamespace().Values.SelectMany(registry => registry.Bindings).ToList();
            var messages = new List<string>();
            for (var i = 0; i < bindings.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var binding = bindings[i];
                progress?.Report($"Ensuring template '{binding.Schema.TableName}' ({i + 1}/{bindings.Count})...");
                var message = await store.PrepareTemplateAsync(binding.Schema, PrepareTemplateOptions.AppendMissing, cancellationToken).ConfigureAwait(true);
                messages.Add(message);
            }

            return string.Join("\n", messages);
        }

        static async Task<string> EnsureGoogleTemplatesAsync(MasterDataImportSettings settings, IReadOnlyDictionary<string, MasterRegistry> registriesByNamespace, IProgress<string>? progress, CancellationToken cancellationToken)
        {
            ValidateDriveSettings(settings);

            progress?.Report("Authenticating with Google...");
            var authOptions = CreateAuthOptions(settings);
            var driveService = await GoogleDriveService.CreateAsync(authOptions, cancellationToken);
            var layoutManager = new DriveLayoutManager(driveService);
            var report = new StringBuilder();
            var settingsChanged = false;

            // Reports the actually-running UnityKits.MasterSheet.GoogleSync.dll path/timestamp as a diagnostic,
            // to quickly rule out "still running an old DLL despite the fix" (a real incident hit before).
            var assemblyLocation = typeof(MasterSheetTemplateGenerator).Assembly.GetLoadedAssemblyPath();
            report.AppendLine($"[diagnostics] UnityKits.MasterSheet.GoogleSync.dll: {assemblyLocation} (last write: {File.GetLastWriteTime(assemblyLocation):yyyy-MM-dd HH:mm:ss})");

            var namespaceIndex = 0;
            foreach (var entry in settings.Namespaces)
            {
                if (!registriesByNamespace.TryGetValue(entry.NamespaceName, out var registry))
                {
                    throw new InvalidOperationException($"No MasterRegistry is registered for namespace '{entry.NamespaceName}'.");
                }

                namespaceIndex++;
                progress?.Report($"Syncing namespace '{entry.NamespaceName}' ({namespaceIndex}/{settings.Namespaces.Count})...");

                string placedSpreadsheetId;
                bool wasNewlyCreatedSpreadsheet;
                if (string.IsNullOrWhiteSpace(entry.SpreadsheetId))
                {
                    (placedSpreadsheetId, wasNewlyCreatedSpreadsheet) = await layoutManager.EnsureNamespaceSpreadsheetAsync(settings.DriveRootFolderId, settings.MasterDataVersion, previousVersion: null, entry.NamespaceName, cancellationToken);
                    settings.SetNamespaceSpreadsheetId(entry.NamespaceName, placedSpreadsheetId);
                    settingsChanged = true;
                }
                else
                {
                    bool wasRecreatedBecauseSourceMissing;
                    (placedSpreadsheetId, wasNewlyCreatedSpreadsheet, wasRecreatedBecauseSourceMissing) = await layoutManager.MigrateExistingSpreadsheetAsync(settings.DriveRootFolderId, settings.MasterDataVersion, entry.NamespaceName, entry.SpreadsheetId, cancellationToken);

                    if (wasRecreatedBecauseSourceMissing)
                    {
                        Debug.LogWarning($"[MasterSheet] The spreadsheet (ID: {entry.SpreadsheetId}) for namespace '{entry.NamespaceName}' " + "was not found (it may have been permanently deleted). Recreated it as a new empty spreadsheet.");
                    }

                    if (placedSpreadsheetId != entry.SpreadsheetId)
                    {
                        settings.SetNamespaceSpreadsheetId(entry.NamespaceName, placedSpreadsheetId);
                        settingsChanged = true;
                        report.AppendLine($"[{entry.NamespaceName}] Could not place the original file; created a replacement spreadsheet and updated the settings' Spreadsheet Id.");
                    }
                }

                var schemasByTableName = registry.Schemas.ToDictionary(s => s.TableName);
                foreach (var schema in registry.Schemas)
                {
                    if (await MasterSheetTemplateGenerator.SheetExistsAsync(authOptions, placedSpreadsheetId, schema.TableName, cancellationToken))
                    {
                        continue;
                    }

                    progress?.Report($"[{entry.NamespaceName}] Creating sheet '{schema.TableName}'...");
                    await MasterSheetTemplateGenerator.CreateSheetAsync(authOptions, placedSpreadsheetId, schema, cancellationToken, schemasByTableName);
                    report.AppendLine($"[{entry.NamespaceName}] Created sheet '{schema.TableName}'.");
                }

                if (wasNewlyCreatedSpreadsheet)
                {
                    await MasterSheetTemplateGenerator.RemoveEmptyDefaultSheetsAsync(authOptions, placedSpreadsheetId, cancellationToken);
                }

                // Also report the actual v<version>/<namespace> folder the code resolved, so a "success"
                // result that doesn't match what's visible can be compared against what the code sees.
                var versionFolderId = await driveService.FindChildFolderAsync(settings.DriveRootFolderId, $"v{settings.MasterDataVersion}", cancellationToken);
                var namespaceFolderId = versionFolderId == null ? null : await driveService.FindChildFolderAsync(versionFolderId, entry.NamespaceName, cancellationToken);
                report.AppendLine($"[{entry.NamespaceName}] namespace folder: https://drive.google.com/drive/folders/{namespaceFolderId ?? "(not found)"}");

                var info = await driveService.GetFileInfoAsync(placedSpreadsheetId, cancellationToken);
                report.AppendLine($"[{entry.NamespaceName}] owner={info.OwnerEmail ?? "(unavailable)"} " + $"sharedDriveId={info.SharedDriveId ?? "(not in a shared drive)"} trashed={info.IsTrashed} parents={string.Join(",", info.ParentIds)}");
                report.AppendLine($"  https://drive.google.com/file/d/{placedSpreadsheetId}/view");
            }

            if (settingsChanged)
            {
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssets();
            }

            return report.ToString();
        }

        // MasterSyncPipeline is not used here because it is scoped to a single store; this import
        // spans one store per namespace (Google) or one store for all namespaces (Csv), so
        // downloading/parsing per binding and building once at the end is done directly instead.
        static async Task<(List<ValidationReport> Reports, List<(MasterTableBinding Binding, IReadOnlyList<object> Records)> ImportedByBinding)> ImportAllAsync(MasterDataImportSettings settings, IMasterTableRegistryProvider tableRegistry, IProgress<string>? progress, CancellationToken cancellationToken)
        {
            var sources = CreateSources(settings, tableRegistry);
            var reports = new List<ValidationReport>();
            var importedByBinding = new List<(MasterTableBinding Binding, IReadOnlyList<object> Records)>();
            var tableCount = sources.Sum(source => source.Registry.Bindings.Count);
            var tableIndex = 0;

            foreach (var (registry, store) in sources)
            {
                var tablesByTableName = new Dictionary<string, SheetTable>();
                foreach (var binding in registry.Bindings)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    tableIndex++;
                    progress?.Report($"Reading '{binding.Schema.TableName}' ({tableIndex}/{tableCount})...");
                    var table = await store.DownloadAsync(binding.Schema, cancellationToken).ConfigureAwait(true);
                    var importResult = binding.TryImport(table);
                    reports.Add(importResult.Report);
                    importedByBinding.Add((binding, importResult.Records));
                    tablesByTableName[binding.Schema.TableName] = table;
                }

                var referenceProblems = MasterReferenceValidator.Validate(registry, tablesByTableName);
                if (referenceProblems.Count > 0)
                {
                    reports.Add(new ValidationReport(referenceProblems));
                }
            }

            return (reports, importedByBinding);
        }

        static List<(MasterRegistry Registry, IMasterSheetStore Store)> CreateSources(MasterDataImportSettings settings, IMasterTableRegistryProvider tableRegistry)
        {
            var registriesByNamespace = tableRegistry.GetRegistriesByNamespace();
            var sources = new List<(MasterRegistry Registry, IMasterSheetStore Store)>();

            if (settings.StoreKind == MasterDataStoreKind.Csv)
            {
                var store = new CsvMasterSheetStore(settings.CsvRootDirectory);
                foreach (var registry in registriesByNamespace.Values)
                {
                    sources.Add((registry, store));
                }

                return sources;
            }

            ValidateOAuthClientSecretPath(settings);
            if (settings.Namespaces.Count == 0)
            {
                throw new InvalidOperationException("No namespaces are configured.");
            }

            var authOptions = CreateAuthOptions(settings);
            foreach (var entry in settings.Namespaces)
            {
                if (string.IsNullOrWhiteSpace(entry.SpreadsheetId))
                {
                    throw new InvalidOperationException($"Namespace '{entry.NamespaceName}' has no Spreadsheet Id configured.");
                }

                if (!registriesByNamespace.TryGetValue(entry.NamespaceName, out var registry))
                {
                    throw new InvalidOperationException($"No MasterRegistry is registered for namespace '{entry.NamespaceName}'.");
                }

                sources.Add((registry, new GoogleSheetsStore(authOptions, entry.SpreadsheetId)));
            }

            return sources;
        }

        static GoogleAuthOptions CreateAuthOptions(MasterDataImportSettings settings) => GoogleAuthOptions.FromOAuthUser(settings.OAuthClientSecretPath, settings.OAuthTokenStoreDirectory);

        static void ValidateOAuthClientSecretPath(MasterDataImportSettings settings)
        {
            if (string.IsNullOrWhiteSpace(settings.OAuthClientSecretPath))
            {
                throw new InvalidOperationException("OAuth Client Secret Path is not configured.");
            }
            if (!File.Exists(settings.OAuthClientSecretPath))
            {
                throw new InvalidOperationException($"OAuth Client Secret file was not found: '{settings.OAuthClientSecretPath}'");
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
    }
}
