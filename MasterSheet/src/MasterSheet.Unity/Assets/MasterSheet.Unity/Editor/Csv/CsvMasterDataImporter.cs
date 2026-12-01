using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterSheet.Core;
using MasterSheet.Csv;
using MasterSheet.Unity.Editor;

namespace MasterSheet.Unity.Editor.Csv
{
    public static class CsvMasterDataImporter
    {
        public static async Task<string> EnsureTemplatesAsync(
            CsvMasterDataImportSettings settings,
            IMasterTableRegistryProvider tableRegistry,
            EnsureTemplateOptions? options = null,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default
        )
        {
            var store = new CsvMasterSheetStore(settings.CsvRootDirectory);
            var bindings = tableRegistry
                .GetRegistriesByNamespace()
                .Values.SelectMany(registry => registry.Bindings)
                .ToList();
            var messages = new List<string>();
            for (var i = 0; i < bindings.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var binding = bindings[i];
                progress?.Report(
                    $"Ensuring template '{binding.Schema.TableName}' ({i + 1}/{bindings.Count})..."
                );
                var message = await store
                    .EnsureTemplateAsync(
                        binding.Schema,
                        options ?? EnsureTemplateOptions.Headers,
                        cancellationToken
                    )
                    .ConfigureAwait(true);
                messages.Add(message);
            }

            return string.Join("\n", messages);
        }

        public static async Task<ValidationReport> ValidateAsync(
            CsvMasterDataImportSettings settings,
            IMasterTableRegistryProvider tableRegistry,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default
        )
        {
            var (reports, _) = await ImportAllAsync(
                    settings,
                    tableRegistry,
                    progress,
                    cancellationToken
                )
                .ConfigureAwait(true);
            return ValidationReport.Merge(reports.ToArray());
        }

        public static async Task BuildAsync(
            CsvMasterDataImportSettings settings,
            IMasterTableRegistryProvider tableRegistry,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default
        )
        {
            var (reports, importedByBinding) = await ImportAllAsync(
                    settings,
                    tableRegistry,
                    progress,
                    cancellationToken
                )
                .ConfigureAwait(true);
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

        public static string GetCsvPath(
            CsvMasterDataImportSettings settings,
            MasterSchema schema
        ) => new CsvMasterSheetStore(settings.CsvRootDirectory).GetPath(schema);

        public static MasterSchema? FindSchema(
            IMasterTableRegistryProvider tableRegistry,
            string tableName
        ) =>
            tableRegistry
                .GetRegistriesByNamespace()
                .Values.SelectMany(registry => registry.Bindings)
                .Select(binding => binding.Schema)
                .FirstOrDefault(schema => schema.TableName == tableName);

        /// <summary>
        /// Best-effort 1-based character column for <see cref="UnityEditorInternal.InternalEditorUtility.OpenFileAtLineExternal"/>.
        /// Re-reads the reported line and sums escaped field widths ahead of the target column; falls back
        /// to column 1 for row/header-level problems or if the file changed since validation.
        /// </summary>
        public static int ComputeColumnOffset(
            string path,
            int lineNumber,
            MasterSchema schema,
            string columnName
        )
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

        static async Task<(
            List<ValidationReport> Reports,
            List<(MasterTableBinding Binding, IReadOnlyList<object> Records)> ImportedByBinding
        )> ImportAllAsync(
            CsvMasterDataImportSettings settings,
            IMasterTableRegistryProvider tableRegistry,
            IProgress<string>? progress,
            CancellationToken cancellationToken
        )
        {
            var store = new CsvMasterSheetStore(settings.CsvRootDirectory);
            var reports = new List<ValidationReport>();
            var importedByBinding =
                new List<(MasterTableBinding Binding, IReadOnlyList<object> Records)>();
            var registriesByNamespace = tableRegistry.GetRegistriesByNamespace();
            var tableCount = registriesByNamespace.Values.Sum(registry => registry.Bindings.Count);
            var tableIndex = 0;

            foreach (var registry in registriesByNamespace.Values)
            {
                var tablesByTableName = new Dictionary<string, SheetTable>();
                foreach (var binding in registry.Bindings)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    tableIndex++;
                    progress?.Report(
                        $"Reading '{binding.Schema.TableName}' ({tableIndex}/{tableCount})..."
                    );
                    var table = await store
                        .DownloadAsync(binding.Schema, cancellationToken)
                        .ConfigureAwait(true);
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

            return (reports, importedByBinding);
        }
    }
}
