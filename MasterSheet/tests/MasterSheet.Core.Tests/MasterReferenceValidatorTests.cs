using System.Collections.Generic;
using MasterMemory;
using NUnit.Framework;

namespace MasterSheet.Core.Tests;

public class MasterReferenceValidatorTests
{
    const string ParentTableName = "ref_parent_master";
    const string ChildTableName = "ref_child_master";

    [Test]
    public void Validate_ReferencedIdExists_ReturnsNoProblems()
    {
        var registry = BuildRegistry();
        var tablesByTableName = new Dictionary<string, SheetTable>
        {
            [ParentTableName] = ParentTable(("1", "Alpha"), ("2", "Bravo")),
            [ChildTableName] = ChildTable(("10", "1"), ("11", "2")),
        };

        var problems = MasterReferenceValidator.Validate(registry, tablesByTableName);

        Assert.That(problems, Is.Empty);
    }

    [Test]
    public void Validate_ReferencedIdMissing_ReturnsReferenceProblem()
    {
        var registry = BuildRegistry();
        var tablesByTableName = new Dictionary<string, SheetTable>
        {
            [ParentTableName] = ParentTable(("1", "Alpha")),
            [ChildTableName] = ChildTable(("10", "999")),
        };

        var problems = MasterReferenceValidator.Validate(registry, tablesByTableName);

        Assert.That(problems.Count, Is.EqualTo(1));
        Assert.That(problems[0].Code, Is.EqualTo("Reference"));
        Assert.That(problems[0].Table, Is.EqualTo(ChildTableName));
        Assert.That(problems[0].Column, Is.EqualTo(nameof(RefChildMaster.ParentId)));
    }

    [Test]
    public void Validate_BlankReferenceCell_IsSkipped()
    {
        var registry = BuildRegistry();
        var tablesByTableName = new Dictionary<string, SheetTable>
        {
            [ParentTableName] = ParentTable(("1", "Alpha")),
            [ChildTableName] = ChildTable(("10", "")),
        };

        var problems = MasterReferenceValidator.Validate(registry, tablesByTableName);

        Assert.That(problems, Is.Empty);
    }

    [Test]
    public void Validate_ReferencedTableNotInRegistry_ThrowsKeyNotFoundException()
    {
        var registry = MasterRegistry
            .CreateBuilder()
            .Add(
                MasterTableBinding.CreateWithReflection<RefChildMaster>(null, (builder, rows) =>
                    ((DatabaseBuilder)builder).Append(rows)
                )
            )
            .Build();

        var tablesByTableName = new Dictionary<string, SheetTable>
        {
            [ChildTableName] = ChildTable(("10", "1")),
        };

        Assert.Throws<KeyNotFoundException>(() =>
            MasterReferenceValidator.Validate(registry, tablesByTableName)
        );
    }

    static MasterRegistry BuildRegistry() =>
        MasterRegistry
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

    static SheetTable ParentTable(params (string Id, string Name)[] rows)
    {
        var rawRows = new List<IList<object>>
        {
            new List<object> { "Id", "Name" },
        };
        foreach (var (id, name) in rows)
        {
            rawRows.Add(new List<object> { id, name });
        }

        return SheetTable.FromRawRows(ParentTableName, rawRows);
    }

    static SheetTable ChildTable(params (string Id, string ParentId)[] rows)
    {
        var rawRows = new List<IList<object>>
        {
            new List<object> { "Id", "ParentId" },
        };
        foreach (var (id, parentId) in rows)
        {
            rawRows.Add(new List<object> { id, parentId });
        }

        return SheetTable.FromRawRows(ChildTableName, rawRows);
    }
}
