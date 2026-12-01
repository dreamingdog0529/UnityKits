using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using MasterSheet.Core;
using MasterSheet.GoogleDrive;
using MasterSheet.GoogleSync;
using UnityEditor;
using UnityEngine;

namespace MasterSheet.Unity.Editor
{
    public static class MasterDataImporter
    {
        public static async UniTask<string> SyncNamespaceSpreadsheetsAsync(
            MasterDataImportSettings settings,
            IReadOnlyDictionary<string, MasterRegistry> registriesByNamespace,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default
        )
        {
            ValidateDriveSettings(settings);

            progress?.Report("Authenticating with Google...");
            var authOptions = CreateAuthOptions(settings);
            var driveService = await GoogleDriveService.CreateAsync(authOptions, cancellationToken);
            var layoutManager = new DriveLayoutManager(driveService);
            var report = new StringBuilder();
            var settingsChanged = false;

            // Reports the actually-running MasterSheet.GoogleSync.dll path/timestamp as a diagnostic,
            // to quickly rule out "still running an old DLL despite the fix" (a real incident hit before).
            var assemblyLocation = typeof(MasterSheetTemplateGenerator).Assembly.Location;
            report.AppendLine(
                $"[diagnostics] MasterSheet.GoogleSync.dll: {assemblyLocation} (last write: {File.GetLastWriteTime(assemblyLocation):yyyy-MM-dd HH:mm:ss})"
            );

            var namespaceIndex = 0;
            foreach (var entry in settings.Namespaces)
            {
                if (!registriesByNamespace.TryGetValue(entry.NamespaceName, out var registry))
                {
                    throw new InvalidOperationException(
                        $"No MasterRegistry is registered for namespace '{entry.NamespaceName}'."
                    );
                }

                namespaceIndex++;
                progress?.Report(
                    $"Syncing namespace '{entry.NamespaceName}' ({namespaceIndex}/{settings.Namespaces.Count})..."
                );

                string placedSpreadsheetId;
                bool wasNewlyCreatedSpreadsheet;
                if (string.IsNullOrWhiteSpace(entry.SpreadsheetId))
                {
                    (placedSpreadsheetId, wasNewlyCreatedSpreadsheet) =
                        await layoutManager.EnsureNamespaceSpreadsheetAsync(
                            settings.DriveRootFolderId,
                            settings.MasterDataVersion,
                            previousVersion: null,
                            entry.NamespaceName,
                            cancellationToken
                        );
                    settings.SetNamespaceSpreadsheetId(entry.NamespaceName, placedSpreadsheetId);
                    settingsChanged = true;
                }
                else
                {
                    bool wasRecreatedBecauseSourceMissing;
                    (
                        placedSpreadsheetId,
                        wasNewlyCreatedSpreadsheet,
                        wasRecreatedBecauseSourceMissing
                    ) = await layoutManager.MigrateExistingSpreadsheetAsync(
                        settings.DriveRootFolderId,
                        settings.MasterDataVersion,
                        entry.NamespaceName,
                        entry.SpreadsheetId,
                        cancellationToken
                    );

                    if (wasRecreatedBecauseSourceMissing)
                    {
                        // Fully deleted (not just trashed) — unlike the trash fallback, this state change
                        // is easy to miss, so it's logged as a warning separate from the success dialog.
                        Debug.LogWarning(
                            $"[MasterSheet] The spreadsheet (ID: {entry.SpreadsheetId}) for namespace '{entry.NamespaceName}' "
                                + "was not found (it may have been permanently deleted). Recreated it as a new empty spreadsheet."
                        );
                    }

                    if (placedSpreadsheetId != entry.SpreadsheetId)
                    {
                        settings.SetNamespaceSpreadsheetId(
                            entry.NamespaceName,
                            placedSpreadsheetId
                        );
                        settingsChanged = true;
                        report.AppendLine(
                            $"[{entry.NamespaceName}] Could not place the original file; created a replacement spreadsheet and updated the settings' Spreadsheet Id."
                        );
                    }
                }

                var schemasByTableName = registry.Schemas.ToDictionary(s => s.TableName);
                foreach (var schema in registry.Schemas)
                {
                    if (
                        await MasterSheetTemplateGenerator.SheetExistsAsync(
                            authOptions,
                            placedSpreadsheetId,
                            schema.TableName,
                            cancellationToken
                        )
                    )
                    {
                        continue;
                    }

                    progress?.Report(
                        $"[{entry.NamespaceName}] Creating sheet '{schema.TableName}'..."
                    );
                    await MasterSheetTemplateGenerator.CreateSheetAsync(
                        authOptions,
                        placedSpreadsheetId,
                        schema,
                        cancellationToken,
                        schemasByTableName
                    );
                    report.AppendLine(
                        $"[{entry.NamespaceName}] Created sheet '{schema.TableName}'."
                    );
                }

                if (wasNewlyCreatedSpreadsheet)
                {
                    // A newly created spreadsheet still has Google's auto-generated default sheet
                    // (e.g. "Sheet1"); remove it after the table sheets above have been added.
                    await MasterSheetTemplateGenerator.RemoveEmptyDefaultSheetsAsync(
                        authOptions,
                        placedSpreadsheetId,
                        cancellationToken
                    );
                }

                // Also report the actual v<version>/<namespace> folder the code resolved, so a "success"
                // result that doesn't match what's visible can be compared against what the code sees.
                var versionFolderId = await driveService.FindChildFolderAsync(
                    settings.DriveRootFolderId,
                    $"v{settings.MasterDataVersion}",
                    cancellationToken
                );
                var namespaceFolderId =
                    versionFolderId == null
                        ? null
                        : await driveService.FindChildFolderAsync(
                            versionFolderId,
                            entry.NamespaceName,
                            cancellationToken
                        );
                report.AppendLine(
                    $"[{entry.NamespaceName}] namespace folder: https://drive.google.com/drive/folders/{namespaceFolderId ?? "(not found)"}"
                );

                var info = await driveService.GetFileInfoAsync(
                    placedSpreadsheetId,
                    cancellationToken
                );
                report.AppendLine(
                    $"[{entry.NamespaceName}] owner={info.OwnerEmail ?? "(unavailable)"} "
                        + $"sharedDriveId={info.SharedDriveId ?? "(not in a shared drive)"} trashed={info.IsTrashed} parents={string.Join(",", info.ParentIds)}"
                );
                report.AppendLine($"  https://drive.google.com/file/d/{placedSpreadsheetId}/view");
            }

            if (settingsChanged)
            {
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssets();
            }

            return report.ToString();
        }

        /// <summary>
        /// Downloads every table across all configured namespaces (each namespace is its own spreadsheet,
        /// so its own <see cref="GoogleSheetsStore"/>), then builds a single MasterMemory binary from all
        /// of them at once. MasterSyncPipeline is not used here because it is scoped to a single store;
        /// this project spans multiple spreadsheets, so downloading/parsing per binding and building once
        /// at the end is done directly instead.
        /// </summary>
        public static async UniTask RunImportAsync(
            MasterDataImportSettings settings,
            IMasterTableRegistryProvider tableRegistry,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default
        )
        {
            ValidateOAuthClientSecretPath(settings);
            if (settings.Namespaces.Count == 0)
            {
                throw new InvalidOperationException("No namespaces are configured.");
            }

            var authOptions = CreateAuthOptions(settings);
            var registriesByNamespace = tableRegistry.GetRegistriesByNamespace();
            var importedByBinding =
                new List<(MasterTableBinding Binding, IReadOnlyList<object> Records)>();
            var reports = new List<ValidationReport>();
            var tableCount = settings.Namespaces.Sum(entry =>
                registriesByNamespace.TryGetValue(entry.NamespaceName, out var r)
                    ? r.Bindings.Count
                    : 0
            );
            var tableIndex = 0;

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
                        $"No MasterRegistry is registered for namespace '{entry.NamespaceName}'."
                    );
                }

                var store = new GoogleSheetsStore(authOptions, entry.SpreadsheetId);
                var tablesByTableName = new Dictionary<string, SheetTable>();
                foreach (var binding in registry.Bindings)
                {
                    tableIndex++;
                    progress?.Report(
                        $"[{entry.NamespaceName}] Downloading '{binding.Schema.TableName}' ({tableIndex}/{tableCount})..."
                    );
                    var table = await store.DownloadAsync(binding.Schema, cancellationToken);
                    var importResult = binding.TryImport(table);
                    reports.Add(importResult.Report);
                    importedByBinding.Add((binding, importResult.Records));
                    tablesByTableName[binding.Schema.TableName] = table;
                }

                var referenceProblems = MasterReferenceValidator.Validate(
                    registry,
                    tablesByTableName
                );
                if (referenceProblems.Count > 0)
                {
                    reports.Add(new ValidationReport(referenceProblems));
                }
            }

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
            MasterDataAddressableRegistrar.WriteAndRegister(
                binary,
                settings.TargetAssetPath,
                settings.Address
            );
        }

        static GoogleAuthOptions CreateAuthOptions(MasterDataImportSettings settings) =>
            GoogleAuthOptions.FromOAuthUser(
                settings.OAuthClientSecretPath,
                settings.OAuthTokenStoreDirectory
            );

        static void ValidateOAuthClientSecretPath(MasterDataImportSettings settings)
        {
            if (string.IsNullOrWhiteSpace(settings.OAuthClientSecretPath))
            {
                throw new InvalidOperationException("OAuth Client Secret Path is not configured.");
            }
            if (!File.Exists(settings.OAuthClientSecretPath))
            {
                throw new InvalidOperationException(
                    $"OAuth Client Secret file was not found: '{settings.OAuthClientSecretPath}'"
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
    }
}
