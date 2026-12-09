using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MessagePack;
using MessagePack.Resolvers;
using NUnit.Framework;
using UnityKits.MasterSerializer.Schema;
using UnityKits.MasterSerializer.Tests.Tables;

namespace UnityKits.MasterSerializer.Tests;

public class MasterSyncPipelineTests
{
    static readonly IFormatterResolver _resolver = CompositeResolver.Create(
        MasterMemoryResolver.Instance,
        StandardResolver.Instance
    );

    [Test]
    public async Task BuildAsync_ValidSingleStore_ProducesLoadableBinaryAndRowCounts()
    {
        var store = new InMemoryTableStore();
        store.Seed(
            SampleMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "1", "Alpha", "10" },
                new List<object> { "2", "Bravo", "20" },
            }
        );

        var registry = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("Game")
            .Add(SampleMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();
        var pipeline = new MasterSyncPipeline(store);

        var result = await pipeline.BuildAsync(registry, () => new DatabaseBuilder(_resolver));

        Assert.That(result.IsSuccess, Is.True);
        Assert.That(result.Report.IsValid, Is.True);
        Assert.That(result.TableRowCounts[SampleMasterTable.TableName], Is.EqualTo(2));
        Assert.That(result.TryGetBinary(out var binary), Is.True);
        Assert.That(binary.Length, Is.GreaterThan(0));

        var db = new MemoryDatabase(
            result.GetBinaryOrThrow().ToArray(),
            internString: true,
            formatterResolver: _resolver
        );
        Assert.That(db.SampleMasterTable.FindById(2).Name, Is.EqualTo("Bravo"));
    }

    [Test]
    public async Task BuildAsync_InvalidData_ReturnsFailureWithoutBinaryAndThrowsOnGetBinaryOrThrow()
    {
        var store = new InMemoryTableStore();
        store.Seed(
            SampleMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "1", "", "9999" },
            }
        );

        var registry = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("Game")
            .Add(SampleMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();
        var pipeline = new MasterSyncPipeline(store);

        var result = await pipeline.BuildAsync(registry, () => new DatabaseBuilder(_resolver));

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.TryGetBinary(out var binary), Is.False);
        Assert.That(binary.IsEmpty, Is.True);
        var ex = Assert.Throws<MasterValidationException>(() => result.GetBinaryOrThrow());
        Assert.That(ex!.Report.Problems.Count, Is.EqualTo(2));
    }

    [Test]
    public async Task BuildAsync_CrossNamespaceReferences_ValidatesAcrossMultipleStoresAndBuildsSingleBinary()
    {
        var parentStore = new InMemoryTableStore();
        parentStore.Seed(
            RefParentMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Code" },
                new List<object> { "100", "P-100" },
            }
        );

        var childStore = new InMemoryTableStore();
        childStore.Seed(
            RefChildMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "ParentId", "ParentCode" },
                new List<object> { "1", "100", "P-100" },
            }
        );

        var parentRegistry = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("Core")
            .Add(RefParentMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();
        var childRegistry = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("Feature")
            .Add(RefChildMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();

        var sources = new[]
        {
            new MasterNamespaceSource(parentStore, parentRegistry),
            new MasterNamespaceSource(childStore, childRegistry),
        };

        var pipeline = new MasterSyncPipeline();
        var result = await pipeline.BuildAsync(sources, () => new DatabaseBuilder(_resolver));

        Assert.That(result.IsSuccess, Is.True);
        var db = new MemoryDatabase(
            result.GetBinaryOrThrow().ToArray(),
            internString: true,
            formatterResolver: _resolver
        );
        Assert.That(db.RefParentMasterTable.FindById(100).Code, Is.EqualTo("P-100"));
        Assert.That(db.RefChildMasterTable.FindById(1).ParentId, Is.EqualTo(100));
    }

    [Test]
    public async Task ValidateAsync_CrossNamespaceBrokenReference_ReportsReferenceProblem()
    {
        var parentStore = new InMemoryTableStore();
        parentStore.Seed(
            RefParentMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Code" },
                new List<object> { "100", "P-100" },
            }
        );

        var childStore = new InMemoryTableStore();
        childStore.Seed(
            RefChildMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "ParentId", "ParentCode" },
                new List<object> { "1", "999", "P-100" },
            }
        );

        var parentRegistry = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("Core")
            .Add(RefParentMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();
        var childRegistry = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("Feature")
            .Add(RefChildMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();

        var pipeline = new MasterSyncPipeline();
        var report = await pipeline.ValidateAsync(
            new[]
            {
                new MasterNamespaceSource(parentStore, parentRegistry),
                new MasterNamespaceSource(childStore, childRegistry),
            }
        );

        Assert.That(report.IsValid, Is.False);
        Assert.That(
            report.Problems,
            Has.Some.Matches<ValidationProblem>(p =>
                p.TableName == RefChildMasterTable.TableName && p.ColumnName == "ParentId" && p.Code == "Reference"
            )
        );
    }

    [Test]
    public async Task SyncTemplatesAsync_DelegatesToStoreAndReturnsResults()
    {
        var store = new InMemoryTableStore();
        var registry = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("Game")
            .Add(SampleMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();
        var pipeline = new MasterSyncPipeline(store);

        var results = await pipeline.SyncTemplatesAsync(registry, TemplateSyncMode.AppendMissing);

        Assert.That(results.Count, Is.EqualTo(1));
        Assert.That(results[0].TableName, Is.EqualTo(SampleMasterTable.TableName));
        Assert.That(results[0].Action, Is.EqualTo(TemplateSyncAction.Created));
    }

    [Test]
    public async Task ValidateAsync_HeaderMismatchTable_IsNotPassedToReferenceValidator()
    {
        var store = new InMemoryTableStore();
        store.Seed(
            RefParentMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Code" },
                new List<object> { "100", "P-100" },
            }
        );
        // Child table has wrong headers; should report header error only and not spurious Reference errors
        store.Seed(
            RefChildMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "WrongCol1", "WrongCol2", "WrongCol3" },
                new List<object> { "1", "999", "NO-SUCH" },
            }
        );

        var pipeline = new MasterSyncPipeline(store);
        var report = await pipeline.ValidateAsync(new[] { RefParentMasterTable.Schema, RefChildMasterTable.Schema });

        Assert.That(report.IsValid, Is.False);
        Assert.That(
            report.Problems,
            Has.Some.Matches<ValidationProblem>(p =>
                p.TableName == RefChildMasterTable.TableName && p.ColumnName == "(header)"
            )
        );
        Assert.That(
            report.Problems,
            Has.None.Matches<ValidationProblem>(p =>
                p.TableName == RefChildMasterTable.TableName && p.Code == "Reference"
            )
        );
    }

    [Test]
    public void ValidateAsync_DuplicateTableName_ThrowsArgumentException()
    {
        var store = new InMemoryTableStore();
        store.Seed(
            SampleMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "1", "Alpha", "10" },
            }
        );

        var pipeline = new MasterSyncPipeline(store);
        Assert.ThrowsAsync<ArgumentException>(() =>
            pipeline.ValidateAsync(new[] { SampleMasterTable.Schema, SampleMasterTable.Schema })
        );

        var reg1 = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("Ns1")
            .Add(SampleMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();
        var reg2 = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("Ns2")
            .Add(SampleMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();

        var multiPipeline = new MasterSyncPipeline();
        Assert.ThrowsAsync<ArgumentException>(() =>
            multiPipeline.ValidateAsync(
                new[] { new MasterNamespaceSource(store, reg1), new MasterNamespaceSource(store, reg2) }
            )
        );
    }

    sealed class InMemoryTableStore : IMasterTableStore
    {
        readonly Dictionary<string, TableData> _tables = new(StringComparer.Ordinal);

        public void Seed(string tableName, IList<IList<object>> rawRows) =>
            _tables[tableName] = TableData.FromRawRows(tableName, rawRows);

        public Task<TemplateSyncResult> SyncTemplateAsync(
            MasterSchema schema,
            TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
            CancellationToken cancellationToken = default
        ) =>
            Task.FromResult(
                new TemplateSyncResult(
                    schema.TableName,
                    TemplateSyncAction.Created,
                    "memory://" + schema.TableName,
                    schema.Columns.Count
                )
            );

        public Task<TableData> ReadTableAsync(MasterSchema schema, CancellationToken cancellationToken = default) =>
            Task.FromResult(_tables[schema.TableName]);
    }
}
