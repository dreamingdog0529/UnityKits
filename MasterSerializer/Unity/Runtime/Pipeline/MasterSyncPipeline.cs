using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MasterMemory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer;

public sealed class MasterBuildResult
{
    readonly byte[]? _binary;

    internal MasterBuildResult(byte[]? binary, ValidationReport report, IReadOnlyDictionary<string, int> tableRowCounts)
    {
        _binary = binary;
        Report = report ?? throw new ArgumentNullException(nameof(report));
        TableRowCounts = tableRowCounts ?? throw new ArgumentNullException(nameof(tableRowCounts));
    }

    public bool IsSuccess => _binary != null && Report.IsValid;

    public ValidationReport Report { get; }

    public IReadOnlyDictionary<string, int> TableRowCounts { get; }

    public bool TryGetBinary(out ReadOnlyMemory<byte> binary)
    {
        if (IsSuccess)
        {
            binary = _binary;
            return true;
        }

        binary = ReadOnlyMemory<byte>.Empty;
        return false;
    }

    public ReadOnlyMemory<byte> GetBinaryOrThrow()
    {
        if (!IsSuccess)
        {
            throw new MasterValidationException(Report);
        }

        return _binary;
    }
}

public sealed class MasterSyncPipeline
{
    static readonly Action<ILogger, int, Exception?> _logBuildAborted = LoggerMessage.Define<int>(
        LogLevel.Warning,
        new EventId(1, "BuildAborted"),
        "Master build aborted due to {ProblemCount} validation problem(s)."
    );

    static readonly Action<ILogger, int, int, Exception?> _logBuildSucceeded = LoggerMessage.Define<int, int>(
        LogLevel.Information,
        new EventId(2, "BuildSucceeded"),
        "Built MasterMemory binary ({ByteCount} bytes, {TableCount} table(s))."
    );

    static readonly Action<ILogger, string, TemplateSyncAction, string, Exception?> _logTemplateSynced =
        LoggerMessage.Define<string, TemplateSyncAction, string>(
            LogLevel.Information,
            new EventId(3, "TemplateSynced"),
            "Synced template '{TableName}': {Action} ({Location})."
        );

    readonly IMasterTableStore? _defaultStore;
    readonly ILogger<MasterSyncPipeline> _logger;

    public MasterSyncPipeline(IMasterTableStore store, ILogger<MasterSyncPipeline>? logger = null)
    {
        _defaultStore = store ?? throw new ArgumentNullException(nameof(store));
        _logger = logger ?? NullLogger<MasterSyncPipeline>.Instance;
    }

    public MasterSyncPipeline(ILogger<MasterSyncPipeline>? logger = null)
    {
        _logger = logger ?? NullLogger<MasterSyncPipeline>.Instance;
    }

    public static MasterSyncPipelineBuilder Create() => new();

    public event Action<TemplateSyncResult>? TemplateSynced;

    public event Action<ValidationReport>? ValidationCompleted;

    public event Action<MasterBuildResult>? BuildCompleted;

    public Task<IReadOnlyList<TemplateSyncResult>> SyncTemplatesAsync(
        IMasterRegistry registry,
        TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
        CancellationToken cancellationToken = default
    )
    {
        if (registry == null)
        {
            throw new ArgumentNullException(nameof(registry));
        }

        return SyncTemplatesAsync(
            new[] { new MasterNamespaceSource(RequireDefaultStore(), registry) },
            mode,
            cancellationToken
        );
    }

    public async Task<IReadOnlyList<TemplateSyncResult>> SyncTemplatesAsync(
        IReadOnlyList<MasterSchema> schemas,
        TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
        CancellationToken cancellationToken = default
    )
    {
        if (schemas == null)
        {
            throw new ArgumentNullException(nameof(schemas));
        }

        var store = RequireDefaultStore();
        var results = new List<TemplateSyncResult>(schemas.Count);
        for (var i = 0; i < schemas.Count; i++)
        {
            var schema = schemas[i]
                ?? throw new ArgumentException("Schemas must not contain null entries.", nameof(schemas));
            var result = await store.SyncTemplateAsync(schema, mode, cancellationToken).ConfigureAwait(false);
            results.Add(result);
            LogTemplateSynced(result);
        }

        return results;
    }

    public async Task<IReadOnlyList<TemplateSyncResult>> SyncTemplatesAsync(
        IReadOnlyList<MasterNamespaceSource> sources,
        TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
        CancellationToken cancellationToken = default
    )
    {
        if (sources == null)
        {
            throw new ArgumentNullException(nameof(sources));
        }

        var results = new List<TemplateSyncResult>();
        for (var i = 0; i < sources.Count; i++)
        {
            var source = sources[i];
            ValidateSource(source);
            var schemas = source.Registry.Schemas;
            for (var s = 0; s < schemas.Count; s++)
            {
                var result = await source
                    .Store.SyncTemplateAsync(schemas[s], mode, cancellationToken)
                    .ConfigureAwait(false);
                results.Add(result);
                LogTemplateSynced(result);
            }
        }

        return results;
    }

    public Task<ValidationReport> ValidateAsync(IMasterRegistry registry, CancellationToken cancellationToken = default)
    {
        if (registry == null)
        {
            throw new ArgumentNullException(nameof(registry));
        }

        return ValidateAsync(new[] { new MasterNamespaceSource(RequireDefaultStore(), registry) }, cancellationToken);
    }

    public async Task<ValidationReport> ValidateAsync(
        IReadOnlyList<MasterSchema> schemas,
        CancellationToken cancellationToken = default
    )
    {
        if (schemas == null)
        {
            throw new ArgumentNullException(nameof(schemas));
        }

        var store = RequireDefaultStore();
        var problems = new List<ValidationProblem>();
        var tablesByTableName = new Dictionary<string, TableData>(schemas.Count, StringComparer.Ordinal);

        for (var i = 0; i < schemas.Count; i++)
        {
            var schema = schemas[i]
                ?? throw new ArgumentException("Schemas must not contain null entries.", nameof(schemas));
            var table = await store.ReadTableAsync(schema, cancellationToken).ConfigureAwait(false);
            MasterImport.ValidateSchemaOnly(schema, table, problems);
            tablesByTableName[schema.TableName] = table;
        }

        MasterReferenceValidator.Validate(schemas, tablesByTableName, problems);
        var report = problems.Count == 0 ? ValidationReport.Empty : new ValidationReport(problems);
        ValidationCompleted?.Invoke(report);
        return report;
    }

    public async Task<ValidationReport> ValidateAsync(
        IReadOnlyList<MasterNamespaceSource> sources,
        CancellationToken cancellationToken = default
    )
    {
        if (sources == null)
        {
            throw new ArgumentNullException(nameof(sources));
        }

        var (_, report) = await ReadAndValidateAsync(sources, cancellationToken).ConfigureAwait(false);
        ValidationCompleted?.Invoke(report);
        return report;
    }

    public Task<MasterBuildResult> BuildAsync<TBuilder>(
        MasterRegistry<TBuilder> registry,
        Func<TBuilder> createBuilder,
        CancellationToken cancellationToken = default
    )
        where TBuilder : DatabaseBuilderBase
    {
        if (registry == null)
        {
            throw new ArgumentNullException(nameof(registry));
        }

        if (createBuilder == null)
        {
            throw new ArgumentNullException(nameof(createBuilder));
        }

        return BuildAsync(
            new[] { new MasterNamespaceSource(RequireDefaultStore(), registry) },
            () => createBuilder(),
            cancellationToken
        );
    }

    public async Task<MasterBuildResult> BuildAsync(
        IReadOnlyList<MasterNamespaceSource> sources,
        Func<DatabaseBuilderBase> createBuilder,
        CancellationToken cancellationToken = default
    )
    {
        if (sources == null)
        {
            throw new ArgumentNullException(nameof(sources));
        }

        if (createBuilder == null)
        {
            throw new ArgumentNullException(nameof(createBuilder));
        }

        var (parsedTables, report) = await ReadAndValidateAsync(sources, cancellationToken).ConfigureAwait(false);
        var rowCounts = new Dictionary<string, int>(parsedTables.Count, StringComparer.Ordinal);
        for (var i = 0; i < parsedTables.Count; i++)
        {
            rowCounts[parsedTables[i].TableName] = parsedTables[i].RowCount;
        }

        ValidationCompleted?.Invoke(report);
        if (!report.IsValid)
        {
            _logBuildAborted(_logger, report.Problems.Count, null);
            var failed = new MasterBuildResult(binary: null, report, rowCounts);
            BuildCompleted?.Invoke(failed);
            return failed;
        }

        var builder = createBuilder() ?? throw new InvalidOperationException("Database builder factory returned null.");
        for (var i = 0; i < parsedTables.Count; i++)
        {
            parsedTables[i].AppendTo(builder);
        }

        var binary = builder.Build();
        _logBuildSucceeded(_logger, binary.Length, parsedTables.Count, null);
        var succeeded = new MasterBuildResult(binary, report, rowCounts);
        BuildCompleted?.Invoke(succeeded);
        return succeeded;
    }

    async Task<(List<IParsedTable> ParsedTables, ValidationReport Report)> ReadAndValidateAsync(
        IReadOnlyList<MasterNamespaceSource> sources,
        CancellationToken cancellationToken
    )
    {
        var problems = new List<ValidationProblem>();
        var parsedTables = new List<IParsedTable>();
        var allSchemas = new List<MasterSchema>();
        var tablesByTableName = new Dictionary<string, TableData>(StringComparer.Ordinal);

        for (var i = 0; i < sources.Count; i++)
        {
            var source = sources[i];
            ValidateSource(source);
            var internalRegistry = AsInternalRegistry(source.Registry);
            var bindings = internalRegistry.Bindings;

            for (var b = 0; b < bindings.Count; b++)
            {
                var binding = bindings[b];
                var table = await source.Store.ReadTableAsync(binding.Schema, cancellationToken).ConfigureAwait(false);
                var parsed = binding.ParseAndValidate(table, problems);
                parsedTables.Add(parsed);
                allSchemas.Add(binding.Schema);
                tablesByTableName[binding.Schema.TableName] = table;
            }
        }

        MasterReferenceValidator.Validate(allSchemas, tablesByTableName, problems);
        var report = problems.Count == 0 ? ValidationReport.Empty : new ValidationReport(problems);
        return (parsedTables, report);
    }

    IMasterTableStore RequireDefaultStore() =>
        _defaultStore
        ?? throw new InvalidOperationException(
            "This pipeline was created without a default store. Use the MasterNamespaceSource overload or pass an IMasterTableStore to the constructor."
        );

    static void ValidateSource(MasterNamespaceSource source)
    {
        if (source.Store == null)
        {
            throw new ArgumentException("MasterNamespaceSource.Store must not be null.", nameof(source));
        }

        if (source.Registry == null)
        {
            throw new ArgumentException("MasterNamespaceSource.Registry must not be null.", nameof(source));
        }
    }

    static IMasterRegistryInternal AsInternalRegistry(IMasterRegistry registry) =>
        registry as IMasterRegistryInternal
        ?? throw new InvalidOperationException(
            $"Unsupported IMasterRegistry implementation '{registry.GetType().FullName}'. Create registries with MasterRegistry.CreateBuilder<TBuilder>(namespace)."
        );

    void LogTemplateSynced(TemplateSyncResult result)
    {
        _logTemplateSynced(_logger, result.TableName, result.Action, result.Location, null);
        TemplateSynced?.Invoke(result);
    }
}

public sealed class MasterSyncPipelineBuilder
{
    IMasterTableStore? _defaultStore;
    ILogger<MasterSyncPipeline>? _logger;
    Action<TemplateSyncResult>? _onTemplateSynced;
    Action<ValidationReport>? _onValidationCompleted;
    Action<MasterBuildResult>? _onBuildCompleted;

    internal MasterSyncPipelineBuilder() { }

    public MasterSyncPipelineBuilder WithDefaultStore(IMasterTableStore store)
    {
        _defaultStore = store ?? throw new ArgumentNullException(nameof(store));
        return this;
    }

    public MasterSyncPipelineBuilder WithLogger(ILogger<MasterSyncPipeline>? logger)
    {
        _logger = logger;
        return this;
    }

    public MasterSyncPipelineBuilder OnTemplateSynced(Action<TemplateSyncResult> handler)
    {
        if (handler == null)
        {
            throw new ArgumentNullException(nameof(handler));
        }

        _onTemplateSynced += handler;
        return this;
    }

    public MasterSyncPipelineBuilder OnValidationCompleted(Action<ValidationReport> handler)
    {
        if (handler == null)
        {
            throw new ArgumentNullException(nameof(handler));
        }

        _onValidationCompleted += handler;
        return this;
    }

    public MasterSyncPipelineBuilder OnBuildCompleted(Action<MasterBuildResult> handler)
    {
        if (handler == null)
        {
            throw new ArgumentNullException(nameof(handler));
        }

        _onBuildCompleted += handler;
        return this;
    }

    public MasterSyncPipeline Build()
    {
        var pipeline =
            _defaultStore != null ? new MasterSyncPipeline(_defaultStore, _logger) : new MasterSyncPipeline(_logger);
        if (_onTemplateSynced != null)
        {
            pipeline.TemplateSynced += _onTemplateSynced;
        }

        if (_onValidationCompleted != null)
        {
            pipeline.ValidationCompleted += _onValidationCompleted;
        }

        if (_onBuildCompleted != null)
        {
            pipeline.BuildCompleted += _onBuildCompleted;
        }

        return pipeline;
    }
}
