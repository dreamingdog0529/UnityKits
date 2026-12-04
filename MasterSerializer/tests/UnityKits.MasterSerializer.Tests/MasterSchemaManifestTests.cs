using System;
using NUnit.Framework;
using UnityKits.MasterSerializer.Schema;
using UnityKits.MasterSerializer.Tests.Tables;

namespace UnityKits.MasterSerializer.Tests;

public class MasterSchemaManifestTests
{
    static readonly string[] _expectedCategories = { "Alpha", "Beta", "Gamma" };
    static readonly string[] _expectedRarities = { "Common", "Rare", "Epic" };

    [Test]
    public void RoundTrip_PreservesAllSchemaColumnsConstraintsAndMetadata()
    {
        var original = new[] { SampleMasterTable.Schema, RichMasterTable.Schema, RefChildMasterTable.Schema };

        var json = MasterSchemaManifest.Serialize(original);
        var restored = MasterSchemaManifest.Deserialize(json);

        Assert.That(restored.Count, Is.EqualTo(original.Length));

        var sample = restored[0];
        Assert.That(sample.TableName, Is.EqualTo("sample_master"));
        Assert.That(sample.PrimaryKeyColumn, Is.EqualTo("Id"));
        Assert.That(sample.Columns[0].IsPrimaryKey, Is.True);
        Assert.That(sample.Columns[0].Description, Is.EqualTo("Unique id"));
        Assert.That(sample.Columns[0].Example, Is.EqualTo("1"));
        Assert.That(sample.Columns[1].Constraints.IsRequired, Is.True);
        Assert.That(sample.Columns[2].Constraints.MinValue, Is.EqualTo(0d));
        Assert.That(sample.Columns[2].Constraints.MaxValue, Is.EqualTo(1000d));

        var rich = restored[1];
        Assert.That(rich["Code"].Constraints.Pattern, Is.EqualTo("^[A-Z]{2}-[0-9]{3}$"));
        Assert.That(rich["Category"].Constraints.Choices, Is.EqualTo(_expectedCategories));
        Assert.That(rich["Rarity"].ValueType, Is.EqualTo(MasterValueType.Enum));
        Assert.That(rich["Rarity"].EnumValues, Is.EqualTo(_expectedRarities));
        Assert.That(rich["OptionalBonus"].IsNullable, Is.True);
        Assert.That(rich["Tags"].ValueType, Is.EqualTo(MasterValueType.StringArray));
        Assert.That(rich["Levels"].ValueType, Is.EqualTo(MasterValueType.Int32Array));

        var child = restored[2];
        Assert.That(child["ParentId"].Constraints.ReferenceTable, Is.EqualTo("ref_parent_master"));
        Assert.That(child["ParentId"].Constraints.ReferenceColumn, Is.Null);
        Assert.That(child["ParentCode"].Constraints.ReferenceTable, Is.EqualTo("ref_parent_master"));
        Assert.That(child["ParentCode"].Constraints.ReferenceColumn, Is.EqualTo("Code"));
    }

    [Test]
    public void Deserialize_UnsupportedFormatVersion_Throws()
    {
        const string json = """{ "formatVersion": 99, "tables": [] }""";
        Assert.Throws<NotSupportedException>(() => MasterSchemaManifest.Deserialize(json));
    }
}
