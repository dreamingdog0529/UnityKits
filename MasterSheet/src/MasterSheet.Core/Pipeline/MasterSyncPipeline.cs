using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MasterMemory;
using MessagePack;

namespace UnityKits.MasterSheet.Core;

public sealed class MasterBuildResult
{
    public MasterBuildResult(byte[] binary, ValidationReport report)
    {
        Binary = binary ?? throw new ArgumentNullException(nameof(binary));
        Report = report ?? throw new ArgumentNullException(nameof(report));
    }

    public byte[] Binary { get; }

    public ValidationReport Report { get; }

    public bool IsValid => Report.IsValid;

    public void ThrowIfInvalid() => Report.ThrowIfInvalid();
}

public sealed class MasterSyncPipeline
{
    readonly IMasterSheetStore _sheetStore;
    readonly Func<DatabaseBuilderBase> _builderFactory;
    readonly IFormatterResolver? _masterMemoryResolver;

    public MasterSyncPipeline(IMasterSheetStore sheetStore, Func<DatabaseBuilderBase> builderFactory, IFormatterResolver? masterMemoryResolver = null)
    {
        this._sheetStore = sheetStore ?? throw new ArgumentNullException(nameof(sheetStore));
        this._builderFactory = builderFactory ?? throw new ArgumentNullException(nameof(builderFactory));
        this._masterMemoryResolver = masterMemoryResolver;
    }

    public async Task PrepareAllTemplatesAsync(MasterRegistry registry, PrepareTemplateOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (registry == null)
        {
            throw new ArgumentNullException(nameof(registry));
        }

        foreach (var binding in registry.Bindings)
        {
            await _sheetStore.PrepareTemplateAsync(binding.Schema, options, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<ValidationReport> ValidateAsync(MasterRegistry registry, CancellationToken cancellationToken = default)
    {
        var (_, _, merged) = await DownloadAndValidateAsync(registry, cancellationToken).ConfigureAwait(false);
        return merged;
    }

    public async Task<MasterBuildResult> DownloadAndBuildAsync(MasterRegistry registry, CancellationToken cancellationToken = default)
    {
        if (_masterMemoryResolver != null)
        {
            MasterDataResolverSetup.EnsureRegisteredResolvers(_masterMemoryResolver);
        }

        var (parsedByTable, _, merged) = await DownloadAndValidateAsync(registry, cancellationToken).ConfigureAwait(false);
        if (!merged.IsValid)
        {
            return new MasterBuildResult(Array.Empty<byte>(), merged);
        }

        var binary = MasterDataBuilder.Build(_builderFactory(), builder =>
        {
            foreach (var binding in registry.Bindings)
            {
                binding.Append(builder, parsedByTable[binding.Schema.TableName]);
            }
        });

        return new MasterBuildResult(binary, merged);
    }

    async Task<(Dictionary<string, IReadOnlyList<object>> ParsedByTable, Dictionary<string, SheetTable> TablesByTableName, ValidationReport Merged)> DownloadAndValidateAsync(MasterRegistry registry, CancellationToken cancellationToken)
    {
        if (registry == null)
        {
            throw new ArgumentNullException(nameof(registry));
        }

        var reports = new List<ValidationReport>();
        var parsedByTable = new Dictionary<string, IReadOnlyList<object>>(StringComparer.Ordinal);
        var tablesByTableName = new Dictionary<string, SheetTable>(StringComparer.Ordinal);

        foreach (var binding in registry.Bindings)
        {
            var table = await _sheetStore.DownloadAsync(binding.Schema, cancellationToken).ConfigureAwait(false);
            var importResult = binding.TryImport(table, validateHeaders: true);
            reports.Add(importResult.Report);
            parsedByTable[binding.Schema.TableName] = importResult.Records;
            tablesByTableName[binding.Schema.TableName] = table;
        }

        var referenceProblems = MasterReferenceValidator.Validate(registry, tablesByTableName);
        if (referenceProblems.Count > 0)
        {
            reports.Add(new ValidationReport(referenceProblems));
        }

        return (parsedByTable, tablesByTableName, ValidationReport.Merge(reports.ToArray()));
    }
}
