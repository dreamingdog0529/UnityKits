using System.Collections.Generic;
using MasterMemory;
using NUnit.Framework;

namespace MasterSheet.Core.Tests;

public class MasterTableBindingTests
{
    [Test]
    public void Append_InvokesConfiguredDelegateWithTypedRecords()
    {
        DatabaseBuilderBase? capturedBuilder = null;
        IReadOnlyList<SampleMaster>? captured = null;
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>(namespaceName: "Sample");
        var binding = MasterTableBinding.CreateWithReflection<SampleMaster>(
            schema,
            (builder, rows) =>
            {
                capturedBuilder = builder;
                captured = rows;
            }
        );

        var actualBuilder = new DatabaseBuilder();
        var records = new List<object>
        {
            new SampleMaster
            {
                Id = 1,
                Name = "Alpha",
                Value = 10,
            },
        };
        binding.Append(actualBuilder, records);

        Assert.That(binding.Schema.TableName, Is.EqualTo("sample_master"));
        Assert.That(binding.Schema.NamespaceName, Is.EqualTo("Sample"));
        Assert.That(capturedBuilder, Is.SameAs(actualBuilder));
        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Count, Is.EqualTo(1));
        Assert.That(captured[0].Name, Is.EqualTo("Alpha"));
    }
}
