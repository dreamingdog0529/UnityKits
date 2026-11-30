using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MasterMemory;
using NUnit.Framework;

namespace MasterSheet.Core.Tests;

public class MasterSyncPipelineTests
{
    [Test]
    public async Task PullAndBuildAsync_WithGeneratedBinding_BuildsValidBinary()
    {
        var table = SheetTable.FromRawRows(
            SampleMasterSheet.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "1", "Alpha", "10" },
                new List<object> { "2", "Bravo", "20" },
            }
        );

        var store = new InMemorySheetStore(
            new Dictionary<string, SheetTable> { [SampleMasterSheet.TableName] = table }
        );

        var registry = MasterRegistry
            .CreateBuilder()
            .Add(
                SampleMasterSheet.CreateBinding(
                    (builder, rows) => ((DatabaseBuilder)builder).Append(rows)
                )
            )
            .Build();

        var pipeline = new MasterSyncPipeline(store, () => new DatabaseBuilder());
        var result = await pipeline.PullAndBuildAsync(registry);

        Assert.That(result.IsValid, Is.True);
        Assert.That(result.Binary, Is.Not.Empty);

        var database = new MemoryDatabase(result.Binary);
        Assert.That(database.SampleMasterTable.FindById(1).Name, Is.EqualTo("Alpha"));
        Assert.That(database.SampleMasterTable.FindById(2).Value, Is.EqualTo(20));
    }

    [Test]
    public async Task PullAndBuildAsync_ExtraHeader_ReturnsInvalidWithoutBinary()
    {
        var table = SheetTable.FromRawRows(
            SampleMasterSheet.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value", "Extra" },
                new List<object> { "1", "Alpha", "10", "x" },
            }
        );

        var store = new InMemorySheetStore(
            new Dictionary<string, SheetTable> { [SampleMasterSheet.TableName] = table }
        );

        var registry = MasterRegistry
            .CreateBuilder()
            .Add(
                SampleMasterSheet.CreateBinding(
                    (builder, rows) => ((DatabaseBuilder)builder).Append(rows)
                )
            )
            .Build();

        var pipeline = new MasterSyncPipeline(store, () => new DatabaseBuilder());
        var result = await pipeline.PullAndBuildAsync(registry);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Binary, Is.Empty);
        Assert.That(
            result.Report.Problems,
            Has.Some.Matches<ValidationProblem>(p => p.Code == "HeaderExtra")
        );
    }

    [Test]
    public async Task PullAndBuildAsync_ReferencedIdMissing_ReturnsInvalidWithReferenceProblem()
    {
        const string parentTableName = "ref_parent_master";
        const string childTableName = "ref_child_master";

        var parentTable = SheetTable.FromRawRows(
            parentTableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
                new List<object> { "1", "Alpha" },
            }
        );
        var childTable = SheetTable.FromRawRows(
            childTableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "ParentId" },
                new List<object> { "10", "999" },
            }
        );

        var store = new InMemorySheetStore(
            new Dictionary<string, SheetTable>
            {
                [parentTableName] = parentTable,
                [childTableName] = childTable,
            }
        );

        var registry = MasterRegistry
            .CreateBuilder()
            .Add(
                MasterTableBinding.CreateWithReflection<RefParentMaster>(null, (builder, rows) =>
                    ((DatabaseBuilder)builder).Append(rows)
                )
            )
            .Add(
                MasterTableBinding.CreateWithReflection<RefChildMaster>(null, (builder, rows) =>
                    ((DatabaseBuilder)builder).Append(rows)
                )
            )
            .Build();

        var pipeline = new MasterSyncPipeline(store, () => new DatabaseBuilder());
        var result = await pipeline.PullAndBuildAsync(registry);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Binary, Is.Empty);
        Assert.That(
            result.Report.Problems,
            Has.Some.Matches<ValidationProblem>(p => p.Code == "Reference")
        );
    }

    sealed class InMemorySheetStore : IMasterSheetStore
    {
        readonly Dictionary<string, SheetTable> _tables;

        public InMemorySheetStore(Dictionary<string, SheetTable> tables)
        {
            this._tables = tables;
        }

        public Task<string> EnsureTemplateAsync(
            MasterSchema schema,
            EnsureTemplateOptions? options = null,
            CancellationToken cancellationToken = default
        ) => Task.FromResult("ok");

        public Task<SheetTable> DownloadAsync(
            MasterSchema schema,
            CancellationToken cancellationToken = default
        )
        {
            if (!_tables.TryGetValue(schema.TableName, out var table))
            {
                throw new KeyNotFoundException(schema.TableName);
            }

            return Task.FromResult(table);
        }
    }
}
