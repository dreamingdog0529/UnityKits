using System;
using System.Collections.Generic;
using MasterMemory;
using NUnit.Framework;

namespace MasterSheet.Core.Tests;

public class MasterDataBuilderTests
{
    static List<SampleMaster> CreateSampleRows() =>
        new()
        {
            new SampleMaster
            {
                Id = 1,
                Name = "Alpha",
                Value = 10,
            },
            new SampleMaster
            {
                Id = 2,
                Name = "Bravo",
                Value = 20,
            },
            new SampleMaster
            {
                Id = 3,
                Name = "Charlie",
                Value = 30,
            },
        };

    [Test]
    public void Build_SampleRows_ReturnsNonEmptyBinaryAndValidates()
    {
        var binary = MasterDataBuilder.Build(new DatabaseBuilder(), builder =>
            ((DatabaseBuilder)builder).Append(CreateSampleRows())
        );

        Assert.That(binary, Is.Not.Empty);
        Assert.DoesNotThrow(() =>
            MasterDataBuilder.ValidateOrThrow(() => new MemoryDatabase(binary).Validate())
        );
    }

    [Test]
    public void ValidateOrThrow_DuplicatePrimaryKey_Throws()
    {
        var rows = CreateSampleRows();
        rows.Add(rows[0] with { Name = "Alpha(duplicate)" });
        var binary = MasterDataBuilder.Build(new DatabaseBuilder(), builder =>
            ((DatabaseBuilder)builder).Append(rows)
        );

        Assert.Throws<InvalidOperationException>(() =>
            MasterDataBuilder.ValidateOrThrow(() => new MemoryDatabase(binary).Validate())
        );
    }

    [Test]
    public void RoundTrip_FindById_ReturnsAlpha()
    {
        var binary = MasterDataBuilder.Build(new DatabaseBuilder(), builder =>
            ((DatabaseBuilder)builder).Append(CreateSampleRows())
        );

        var database = new MemoryDatabase(binary);
        var alpha = database.SampleMasterTable.FindById(1);

        Assert.That(alpha.Name, Is.EqualTo("Alpha"));
        Assert.That(alpha.Value, Is.EqualTo(10));
    }

    [Test]
    public void Build_WithBindingList_InvokesEachBindingExactlyOnceAndProducesValidBinary()
    {
        var invocationOrder = new List<string>();
        var sampleRows = new List<SampleMaster>
        {
            new SampleMaster { Id = 1, Name = "Alpha" },
        };

        var noopSchemaA = new MasterSchema(
            "noop_a",
            "Dummy",
            typeof(object),
            new[]
            {
                new MasterColumn(
                    "Id",
                    0,
                    typeof(int),
                    MasterValueType.Int32,
                    "int",
                    true,
                    false,
                    "",
                    "",
                    null,
                    null
                ),
            }
        );
        var sampleSchema = MasterSchemaFactory.FromRecordType<SampleMaster>(
            namespaceName: "Sample"
        );
        var noopSchemaB = new MasterSchema(
            "noop_b",
            "Dummy",
            typeof(object),
            new[]
            {
                new MasterColumn(
                    "Id",
                    0,
                    typeof(int),
                    MasterValueType.Int32,
                    "int",
                    true,
                    false,
                    "",
                    "",
                    null,
                    null
                ),
            }
        );

        var bindings = new[]
        {
            new MasterTableBinding(noopSchemaA, (builder, records) =>
                invocationOrder.Add("noop_a")
            ),
            MasterTableBinding.CreateWithReflection(
                sampleSchema,
                (DatabaseBuilderBase builder, IReadOnlyList<SampleMaster> rows) =>
                {
                    invocationOrder.Add("sample_master");
                    ((DatabaseBuilder)builder).Append(rows);
                }
            ),
            new MasterTableBinding(noopSchemaB, (builder, records) =>
                invocationOrder.Add("noop_b")
            ),
        };

        var binary = MasterDataBuilder.Build(new DatabaseBuilder(), builder =>
        {
            foreach (var binding in bindings)
            {
                if (binding.Schema.TableName == "sample_master")
                {
                    binding.Append(builder, new List<object>(sampleRows));
                }
                else
                {
                    binding.Append(builder, Array.Empty<object>());
                }
            }
        });

        Assert.That(invocationOrder, Is.EqualTo(new[] { "noop_a", "sample_master", "noop_b" }));

        var database = new MemoryDatabase(binary);
        Assert.That(database.SampleMasterTable.FindById(1).Name, Is.EqualTo("Alpha"));
    }
}
