using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MasterMemory;
using MessagePack.Resolvers;
using NUnit.Framework;
using UnityKits.MasterSerializer.Schema;
using UnityKits.MasterSerializer.SourceGenerator.IntegrationTests.Tables;

namespace UnityKits.MasterSerializer.SourceGenerator.IntegrationTests;

[MemoryTable("pack_sample")]
public sealed partial record PackSampleMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterRequired]
    public string Name { get; init; } = string.Empty;
}

public class GeneratedTableFromPackageTests
{
    [Test]
    public async Task PackedAnalyzer_GeneratesTableHelperAndBuildsBinary()
    {
        Assert.That(PackSampleMasterTable.TableName, Is.EqualTo("pack_sample"));
        Assert.That(PackSampleMasterTable.Schema.Columns.Count, Is.EqualTo(2));
        Assert.That(PackSampleMasterTable.Schema.Columns[0].IsPrimaryKey, Is.True);

        var row = new TableRow(2, new[] { new CellValue("3"), new CellValue("FromPackage") });
        var problems = new List<ValidationProblem>();
        Assert.That(PackSampleMasterTable.TryParseRow(in row, out var parsed, problems), Is.True);
        Assert.That(problems, Is.Empty);
        Assert.That(parsed.Name, Is.EqualTo("FromPackage"));

        var store = new SingleTableStore(
            TableData.FromRawRows(
                PackSampleMasterTable.TableName,
                new List<IList<object>>
                {
                    new List<object> { "Id", "Name" },
                    new List<object> { "3", "FromPackage" },
                }
            )
        );
        var resolver = CompositeResolver.Create(MasterMemoryResolver.Instance, StandardResolver.Instance);
        var registry = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("PackTest")
            .Add(PackSampleMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();
        var pipeline = new MasterSyncPipeline(store);
        var result = await pipeline.BuildAsync(registry, () => new DatabaseBuilder(resolver));

        Assert.That(result.IsSuccess, Is.True);
        var db = new MemoryDatabase(
            result.GetBinaryOrThrow().ToArray(),
            internString: true,
            formatterResolver: resolver
        );
        Assert.That(db.PackSampleMasterTable.FindById(3).Name, Is.EqualTo("FromPackage"));
    }

    sealed class SingleTableStore : IMasterTableStore
    {
        readonly TableData _table;

        public SingleTableStore(TableData table) => _table = table;

        public Task<TemplateSyncResult> SyncTemplateAsync(
            MasterSchema schema,
            TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new TemplateSyncResult(schema.TableName, TemplateSyncAction.Skipped, "memory"));

        public Task<TableData> ReadTableAsync(MasterSchema schema, CancellationToken cancellationToken = default) =>
            Task.FromResult(_table);
    }
}
