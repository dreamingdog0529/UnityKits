using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.MasterSerializer.Csv;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.Editor
{
    public sealed class MasterDataImporter
    {
        static readonly Action<ILogger, string, int, Exception?> _logExportedManifest = LoggerMessage.Define<
            string,
            int
        >(
            LogLevel.Information,
            new EventId(1, "ManifestExported"),
            "Exported schema manifest to '{Path}' ({TableCount} table(s))."
        );

        readonly MasterDataImportSettings _settings;
        readonly IMasterTableRegistryProvider _registryProvider;
        readonly ILogger<MasterDataImporter> _logger;

        public MasterDataImporter(
            MasterDataImportSettings settings,
            IMasterTableRegistryProvider registryProvider,
            ILogger<MasterDataImporter>? logger = null
        )
        {
            _settings = settings != null ? settings : throw new ArgumentNullException(nameof(settings));
            _registryProvider = registryProvider ?? throw new ArgumentNullException(nameof(registryProvider));
            _logger = logger ?? NullLogger<MasterDataImporter>.Instance;
        }

        public static MasterDataImporterBuilder Create(MasterDataImportSettings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            return new MasterDataImporterBuilder(settings);
        }

        public static MasterDataImporter CreateDefault(
            MasterDataImportSettings settings,
            ILogger<MasterDataImporter>? logger = null
        )
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            return new MasterDataImporter(settings, EditorProviderResolver.Resolve(), logger);
        }

        public Task<IReadOnlyList<TemplateSyncResult>> SyncTemplatesAsync(
            TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
            CancellationToken cancellationToken = default
        ) => SyncTemplatesInternalAsync(mode, progress: null, cancellationToken);

        internal async Task<IReadOnlyList<TemplateSyncResult>> SyncTemplatesInternalAsync(
            TemplateSyncMode mode,
            IProgress<string>? progress,
            CancellationToken cancellationToken
        )
        {
            var registries = _registryProvider.GetRegistries();
            if (_settings.StoreKind == MasterStoreKind.Csv)
            {
                var store = new CsvTableStore(_settings.CsvRootDirectory);
                var sources = CreateCsvSources(store, registries);
                progress?.Report("Syncing CSV templates...");
                var pipeline = new MasterSyncPipeline();
                return await pipeline.SyncTemplatesAsync(sources, mode, cancellationToken).ConfigureAwait(true);
            }

            var backend = EditorProviderResolver.ResolveGoogleSheetsBackend();
            return await backend
                .SyncTemplatesAsync(_settings, registries, mode, progress, cancellationToken)
                .ConfigureAwait(true);
        }

        public Task<ValidationReport> ValidateAsync(CancellationToken cancellationToken = default) =>
            ValidateInternalAsync(progress: null, cancellationToken);

        internal async Task<ValidationReport> ValidateInternalAsync(
            IProgress<string>? progress,
            CancellationToken cancellationToken
        )
        {
            progress?.Report("Validating tables...");
            var (sources, lease) = await CreateSourcesAsync(cancellationToken).ConfigureAwait(true);
            using (lease)
            {
                var pipeline = new MasterSyncPipeline();
                return await pipeline.ValidateAsync(sources, cancellationToken).ConfigureAwait(true);
            }
        }

        public Task<MasterBuildResult> BuildAsync(CancellationToken cancellationToken = default) =>
            BuildInternalAsync(progress: null, cancellationToken);

        internal async Task<MasterBuildResult> BuildInternalAsync(
            IProgress<string>? progress,
            CancellationToken cancellationToken
        )
        {
            progress?.Report("Reading and validating tables...");
            var (sources, lease) = await CreateSourcesAsync(cancellationToken).ConfigureAwait(true);
            MasterBuildResult buildResult;
            using (lease)
            {
                var pipeline = new MasterSyncPipeline();
                buildResult = await pipeline
                    .BuildAsync(sources, _registryProvider.CreateDatabaseBuilder, cancellationToken)
                    .ConfigureAwait(true);
            }

            if (!buildResult.IsSuccess)
            {
                return buildResult;
            }

            var binary = buildResult.GetBinaryOrThrow();
            progress?.Report("Validating MasterMemory binary...");
            _registryProvider.ValidateBinary(binary);

            progress?.Report("Writing and registering the asset...");
            MasterDataAddressableRegistrar.WriteAndRegister(binary, _settings.TargetAssetPath, _settings.Address);
            return buildResult;
        }

        public async Task<string> ExportSchemaManifestAsync(
            string? outputPath = null,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var targetPath = string.IsNullOrWhiteSpace(outputPath) ? _settings.SchemaManifestPath : outputPath!;
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new InvalidOperationException("Schema Manifest Path is not configured.");
            }

            var schemas = new List<MasterSchema>();
            foreach (var registry in _registryProvider.GetRegistries())
            {
                schemas.AddRange(registry.Schemas);
            }

            var json = MasterSchemaManifest.Serialize(schemas);
            var dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllTextAsync(
                    targetPath,
                    json,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                    cancellationToken
                )
                .ConfigureAwait(true);
            _logExportedManifest(_logger, targetPath, schemas.Count, null);
            return targetPath;
        }

        public bool TryFindSchema(string tableName, [NotNullWhen(true)] out MasterSchema? schema)
        {
            if (!string.IsNullOrEmpty(tableName))
            {
                foreach (var registry in _registryProvider.GetRegistries())
                {
                    if (registry.TryGetSchema(tableName, out schema))
                    {
                        return true;
                    }
                }
            }

            schema = null;
            return false;
        }

        public string GetCsvPath(string tableName) =>
            new CsvTableStore(_settings.CsvRootDirectory).GetTablePath(tableName);

        internal IReadOnlyList<IMasterRegistry> GetRegistries() => _registryProvider.GetRegistries();

        async Task<(IReadOnlyList<MasterNamespaceSource> Sources, IDisposable Lease)> CreateSourcesAsync(
            CancellationToken cancellationToken
        )
        {
            var registries = _registryProvider.GetRegistries();
            if (_settings.StoreKind == MasterStoreKind.Csv)
            {
                var store = new CsvTableStore(_settings.CsvRootDirectory);
                return (CreateCsvSources(store, registries), EmptyDisposable.Instance);
            }

            var backend = EditorProviderResolver.ResolveGoogleSheetsBackend();
            return await backend.CreateSourcesAsync(_settings, registries, cancellationToken).ConfigureAwait(true);
        }

        static MasterNamespaceSource[] CreateCsvSources(CsvTableStore store, IReadOnlyList<IMasterRegistry> registries)
        {
            var sources = new MasterNamespaceSource[registries.Count];
            for (var i = 0; i < registries.Count; i++)
            {
                sources[i] = new MasterNamespaceSource(store, registries[i]);
            }

            return sources;
        }

        sealed class EmptyDisposable : IDisposable
        {
            public static EmptyDisposable Instance { get; } = new();

            public void Dispose() { }
        }
    }

    public sealed class MasterDataImporterBuilder
    {
        readonly MasterDataImportSettings _settings;
        IMasterTableRegistryProvider? _registryProvider;
        ILogger<MasterDataImporter>? _logger;

        internal MasterDataImporterBuilder(MasterDataImportSettings settings)
        {
            _settings = settings;
        }

        public MasterDataImporterBuilder WithRegistryProvider(IMasterTableRegistryProvider registryProvider)
        {
            _registryProvider = registryProvider ?? throw new ArgumentNullException(nameof(registryProvider));
            return this;
        }

        public MasterDataImporterBuilder WithLogger(ILogger<MasterDataImporter>? logger)
        {
            _logger = logger;
            return this;
        }

        public MasterDataImporter Build()
        {
            var provider = _registryProvider ?? EditorProviderResolver.Resolve();
            return new MasterDataImporter(_settings, provider, _logger);
        }
    }
}
