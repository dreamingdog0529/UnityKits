using System.Collections.Generic;
using NUnit.Framework;
using UnityKits.MasterSerializer.Schema;
using UnityKits.MasterSerializer.Tests.Tables;

namespace UnityKits.MasterSerializer.Tests;

public class MasterReferenceValidatorTests
{
    [Test]
    public void Validate_ValidReferencesIncludingBlankAndEquivalentNumericNotation_ReturnsNoProblems()
    {
        var schemas = new MasterSchema[] { RefParentMasterTable.Schema, RefChildMasterTable.Schema };
        var tables = new Dictionary<string, TableData>
        {
            [RefParentMasterTable.TableName] = TableData.FromRawRows(
                RefParentMasterTable.TableName,
                new List<IList<object>>
                {
                    new List<object> { "Id", "Code" },
                    new List<object> { "01", "P-ALPHA" },
                    new List<object> { "2", "P-BRAVO" },
                }
            ),
            [RefChildMasterTable.TableName] = TableData.FromRawRows(
                RefChildMasterTable.TableName,
                new List<IList<object>>
                {
                    new List<object> { "Id", "ParentId", "ParentCode" },
                    new List<object> { "10", "1", "P-ALPHA" },
                    new List<object> { "11", "", "" },
                }
            ),
        };

        var problems = new List<ValidationProblem>();
        MasterReferenceValidator.Validate(schemas, tables, problems);

        Assert.That(problems, Is.Empty);
    }

    [Test]
    public void Validate_MissingPrimaryKeyAndCustomColumnReferences_ReportsBothProblems()
    {
        var schemas = new MasterSchema[] { RefParentMasterTable.Schema, RefChildMasterTable.Schema };
        var tables = new Dictionary<string, TableData>
        {
            [RefParentMasterTable.TableName] = TableData.FromRawRows(
                RefParentMasterTable.TableName,
                new List<IList<object>>
                {
                    new List<object> { "Id", "Code" },
                    new List<object> { "1", "P-ALPHA" },
                }
            ),
            [RefChildMasterTable.TableName] = TableData.FromRawRows(
                RefChildMasterTable.TableName,
                new List<IList<object>>
                {
                    new List<object> { "Id", "ParentId", "ParentCode" },
                    new List<object> { "10", "999", "NO-SUCH-CODE" },
                }
            ),
        };

        var problems = new List<ValidationProblem>();
        MasterReferenceValidator.Validate(schemas, tables, problems);

        Assert.That(problems.Count, Is.EqualTo(2));
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "ParentId" && p.Code == "Reference")
        );
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "ParentCode" && p.Code == "Reference")
        );
    }

    [Test]
    public void Validate_UnregisteredTargetTableAndMissingTargetColumn_ReportsRow1ReferenceProblems()
    {
        var parentSchema = new MasterSchema(
            "parent",
            "Id",
            new[] { new MasterColumn("Id", MasterValueType.Int32, isPrimaryKey: true) }
        );
        var childSchema = new MasterSchema(
            "child",
            "Id",
            new[]
            {
                new MasterColumn("Id", MasterValueType.Int32, isPrimaryKey: true),
                new MasterColumn(
                    "MissingTableRef",
                    MasterValueType.Int32,
                    constraints: new MasterFieldConstraints(ReferenceTable: "unknown_table")
                ),
                new MasterColumn(
                    "MissingColRef",
                    MasterValueType.Int32,
                    constraints: new MasterFieldConstraints(ReferenceTable: "parent", ReferenceColumn: "NoSuchCol")
                ),
            }
        );

        var tables = new Dictionary<string, TableData>
        {
            ["parent"] = TableData.FromRawRows(
                "parent",
                new List<IList<object>>
                {
                    new List<object> { "Id" },
                    new List<object> { "1" },
                }
            ),
            ["child"] = TableData.FromRawRows(
                "child",
                new List<IList<object>>
                {
                    new List<object> { "Id", "MissingTableRef", "MissingColRef" },
                    new List<object> { "10", "1", "1" },
                }
            ),
        };

        var problems = new List<ValidationProblem>();
        MasterReferenceValidator.Validate(new[] { parentSchema, childSchema }, tables, problems);

        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p =>
                p.RowNumber == 1 && p.ColumnName == "MissingTableRef" && p.Code == "Reference"
            )
        );
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p =>
                p.RowNumber == 1 && p.ColumnName == "MissingColRef" && p.Code == "Reference"
            )
        );
    }
}
