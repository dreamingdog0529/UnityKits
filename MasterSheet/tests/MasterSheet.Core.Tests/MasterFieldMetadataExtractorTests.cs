using System;
using System.Collections.Generic;
using MasterMemory;
using MasterSheet.Core;
using MessagePack;
using NUnit.Framework;

namespace MasterSheet.Core.Tests;

public class MasterFieldMetadataExtractorTests
{
    [Test]
    public void Extract_SampleMaster_ReturnsMetadataInColumnOrderWithAttributeValues()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(MetadataSampleMaster),
            MetadataSampleMaster.ColumnNames
        );

        Assert.That(result.Count, Is.EqualTo(MetadataSampleMaster.ColumnNames.Length));
        for (var i = 0; i < result.Count; i++)
        {
            Assert.That(result[i].Name, Is.EqualTo(MetadataSampleMaster.ColumnNames[i]));
        }

        var idMetadata = result[0];
        Assert.That(idMetadata.Name, Is.EqualTo(nameof(MetadataSampleMaster.Id)));
        Assert.That(idMetadata.Description, Is.EqualTo("Unique identifier for the sample"));
        Assert.That(idMetadata.Example, Is.EqualTo("1"));
    }

    [Test]
    public void Extract_UnknownColumnName_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterFieldMetadataExtractor.Extract(
                typeof(MetadataSampleMaster),
                new[] { "NoSuchProperty" }
            )
        );
    }

    [Test]
    public void Extract_PropertyWithoutAttribute_ReturnsEmptyDescriptionAndExampleWithoutThrowing()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithoutAttribute),
            new[] { nameof(RecordWithoutAttribute.PlainField) }
        );

        Assert.That(result[0].Description, Is.EqualTo(string.Empty));
        Assert.That(result[0].Example, Is.EqualTo(string.Empty));
    }

    [Test]
    public void Extract_SampleMaster_ReturnsExpectedPrimaryKeySecondaryKeyAndTypeLabel()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(MetadataSampleMaster),
            MetadataSampleMaster.ColumnNames
        );

        var idMetadata = Find(result, nameof(MetadataSampleMaster.Id));
        Assert.That(idMetadata.IsPrimaryKey, Is.True);
        Assert.That(idMetadata.IsSecondaryKey, Is.False);
        Assert.That(idMetadata.TypeLabel, Is.EqualTo("int"));

        var typeMetadata = Find(result, nameof(MetadataSampleMaster.Type));
        Assert.That(typeMetadata.IsPrimaryKey, Is.False);
        Assert.That(typeMetadata.IsSecondaryKey, Is.True);
        Assert.That(typeMetadata.TypeLabel, Is.EqualTo("MetadataSampleType (Unit/Magic)"));
    }

    [Test]
    public void Extract_EnumPropertyWithoutAttribute_ReturnsOneOfListValidationWithEnumNames()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithValidationFields),
            new[] { nameof(RecordWithValidationFields.Status) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.OneOfList));
        Assert.That(validation.Sources[0].Choices, Is.EqualTo(Enum.GetNames(typeof(SampleStatus))));
        Assert.That(validation.Hint, Is.Null);
    }

    [Test]
    public void Extract_BoolPropertyWithoutAttribute_ReturnsBooleanValidation()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithValidationFields),
            new[] { nameof(RecordWithValidationFields.IsEnabled) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.Boolean));
    }

    [Test]
    public void Extract_DateTimePropertyWithoutAttribute_ReturnsDateIsValidValidation()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithValidationFields),
            new[] { nameof(RecordWithValidationFields.CreatedAt) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.DateIsValid));
    }

    [Test]
    public void Extract_PropertyWithRangeAttribute_ReturnsNumberBetweenValidationWithMinAndMax()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithValidationFields),
            new[] { nameof(RecordWithValidationFields.Score) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(
            validation.Sources[0].Kind,
            Is.EqualTo(MasterFieldValidationKind.NumberBetween)
        );
        Assert.That(validation.Sources[0].Min, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Max, Is.EqualTo(10));
    }

    [Test]
    public void Extract_PropertyWithChoicesAttribute_ReturnsOneOfListValidationWithAttributeValues()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithValidationFields),
            new[] { nameof(RecordWithValidationFields.Grade) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.OneOfList));
        Assert.That(validation.Sources[0].Choices, Is.EqualTo(new[] { "A", "B" }));
    }

    [Test]
    public void Extract_PropertyWithPatternAttribute_ReturnsCustomRegexValidationWithPattern()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithValidationFields),
            new[] { nameof(RecordWithValidationFields.Code) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.CustomRegex));
        Assert.That(validation.Sources[0].Pattern, Is.EqualTo("^[A-Z]+$"));
    }

    [Test]
    public void Extract_EnumPropertyWithChoicesAttribute_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterFieldMetadataExtractor.Extract(
                typeof(RecordWithConflictingTypeDrivenAndExplicitAttribute),
                new[] { nameof(RecordWithConflictingTypeDrivenAndExplicitAttribute.Status) }
            )
        );
    }

    [Test]
    public void Extract_PropertyWithRangeAndPatternAttributes_ReturnsCombinedSourcesInCollectionOrder()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithMultipleExplicitAttributes),
            new[] { nameof(RecordWithMultipleExplicitAttributes.Value) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(2));
        Assert.That(
            validation.Sources[0].Kind,
            Is.EqualTo(MasterFieldValidationKind.NumberBetween)
        );
        Assert.That(validation.Sources[1].Kind, Is.EqualTo(MasterFieldValidationKind.CustomRegex));
    }

    [Test]
    public void Extract_PropertyWithRequiredAttribute_ReturnsSingleNotBlankSource()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithKeyAndRequiredFields),
            new[] { nameof(RecordWithKeyAndRequiredFields.RequiredNumber) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.NotBlank));
    }

    [Test]
    public void Extract_PrimaryKeyProperty_ReturnsSingleUniqueValueSource()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithKeyAndRequiredFields),
            new[] { nameof(RecordWithKeyAndRequiredFields.Id) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.UniqueValue));
    }

    [Test]
    public void Extract_SecondaryKeyPropertyWithoutNonUnique_ReturnsSingleUniqueValueSource()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithKeyAndRequiredFields),
            new[] { nameof(RecordWithKeyAndRequiredFields.UniqueCode) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.UniqueValue));
    }

    [Test]
    public void Extract_SecondaryKeyPropertyWithNonUnique_ReturnsNullValidation()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithKeyAndRequiredFields),
            new[] { nameof(RecordWithKeyAndRequiredFields.GroupCode) }
        );

        Assert.That(result[0].Validation, Is.Null);
    }

    [Test]
    public void Extract_EnumPropertyWithHintAttribute_ReturnsOneOfListWithHint()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithHintFields),
            new[] { nameof(RecordWithHintFields.Status) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.OneOfList));
        Assert.That(validation.Hint, Is.EqualTo("Please select a kind"));
    }

    [Test]
    public void Extract_HintAttributeWithoutValidationSource_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterFieldMetadataExtractor.Extract(
                typeof(RecordWithHintFields),
                new[] { nameof(RecordWithHintFields.PlainNumber) }
            )
        );
    }

    [Test]
    public void Extract_EnumPropertyWithRequiredAttribute_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterFieldMetadataExtractor.Extract(
                typeof(RecordWithUiKindConflicts),
                new[] { nameof(RecordWithUiKindConflicts.RequiredStatus) }
            )
        );
    }

    [Test]
    public void Extract_ChoicesPropertyWithPrimaryKey_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterFieldMetadataExtractor.Extract(
                typeof(RecordWithUiKindConflicts),
                new[] { nameof(RecordWithUiKindConflicts.KeyedChoice) }
            )
        );
    }

    [Test]
    public void Extract_SampleMaster_IdHasUniqueValueTypeHasOneOfListAndOthersHaveNullValidation()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(MetadataSampleMaster),
            MetadataSampleMaster.ColumnNames
        );

        var idValidation = Find(result, nameof(MetadataSampleMaster.Id)).Validation;
        Assert.That(idValidation, Is.Not.Null);
        Assert.That(idValidation!.Sources.Count, Is.EqualTo(1));
        Assert.That(
            idValidation.Sources[0].Kind,
            Is.EqualTo(MasterFieldValidationKind.UniqueValue)
        );

        var typeValidation = Find(result, nameof(MetadataSampleMaster.Type)).Validation;
        Assert.That(typeValidation, Is.Not.Null);
        Assert.That(typeValidation!.Sources.Count, Is.EqualTo(1));
        Assert.That(
            typeValidation.Sources[0].Kind,
            Is.EqualTo(MasterFieldValidationKind.OneOfList)
        );

        foreach (var metadata in result)
        {
            if (
                metadata.Name != nameof(MetadataSampleMaster.Id)
                && metadata.Name != nameof(MetadataSampleMaster.Type)
            )
            {
                Assert.That(
                    metadata.Validation,
                    Is.Null,
                    $"Column '{metadata.Name}' should have no validation."
                );
            }
        }
    }

    [Test]
    public void Extract_PropertiesWithoutTypeDrivenOrExplicitValidation_ReturnsNullValidation()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RecordWithValidationFields),
            new[]
            {
                nameof(RecordWithValidationFields.PlainNumber),
                nameof(RecordWithValidationFields.PlainText),
                nameof(RecordWithValidationFields.NullableNumber),
                nameof(RecordWithValidationFields.NumberList),
            }
        );

        foreach (var metadata in result)
        {
            Assert.That(metadata.Validation, Is.Null);
        }
    }

    [Test]
    public void Extract_PropertyWithMasterReferenceAttribute_ReturnsSingleReferenceSourceWithResolvedTableName()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(RefChildMaster),
            new[] { nameof(RefChildMaster.ParentId) }
        );

        var validation = result[0].Validation;
        Assert.That(validation, Is.Not.Null);
        Assert.That(validation!.Sources.Count, Is.EqualTo(1));
        Assert.That(validation.Sources[0].Kind, Is.EqualTo(MasterFieldValidationKind.Reference));
        Assert.That(validation.Sources[0].ReferencedTableName, Is.EqualTo("ref_parent_master"));
    }

    [Test]
    public void Extract_MasterReferenceTargetingNonMemoryTable_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterFieldMetadataExtractor.Extract(
                typeof(RecordReferencingNonMemoryTable),
                new[] { nameof(RecordReferencingNonMemoryTable.TargetId) }
            )
        );
    }

    // [PrimaryKey] が1つもない [MemoryTable] レコードは、コンパイルできるコードとしては作れません。
    // この抽出側の「主キーはちょうど1つ」というチェックが動く前に、MasterMemory 自身の
    // ソースジェネレータがビルドを失敗させてしまう（MAM001）ためです。なので、その分岐は
    // 念のための防御として置いてあって、ここでは単独でテストできません。

    [Test]
    public void Extract_MasterReferenceTargetingRecordWithTwoPrimaryKeys_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterFieldMetadataExtractor.Extract(
                typeof(RecordReferencingTargetWithTwoPrimaryKeys),
                new[] { nameof(RecordReferencingTargetWithTwoPrimaryKeys.TargetId) }
            )
        );
    }

    [Test]
    public void Extract_MasterReferenceWithMismatchedKeyType_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterFieldMetadataExtractor.Extract(
                typeof(RecordReferencingTargetWithMismatchedKeyType),
                new[] { nameof(RecordReferencingTargetWithMismatchedKeyType.TargetId) }
            )
        );
    }

    [Test]
    public void Extract_MasterReferenceCombinedWithRequired_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterFieldMetadataExtractor.Extract(
                typeof(RecordWithReferenceAndRequired),
                new[] { nameof(RecordWithReferenceAndRequired.TargetId) }
            )
        );
    }

    static MasterFieldMetadata Find(IReadOnlyList<MasterFieldMetadata> metadata, string name)
    {
        foreach (var item in metadata)
        {
            if (item.Name == name)
            {
                return item;
            }
        }

        throw new InvalidOperationException($"Metadata for '{name}' was not found.");
    }

    enum MetadataSampleType
    {
        Unit,
        Magic,
    }

    class MetadataSampleMaster
    {
        [PrimaryKey]
        [MasterDescription("Unique identifier for the sample", Example = "1")]
        public int Id { get; init; }

        [MasterDescription("Sample name", Example = "Slime")]
        public string Name { get; init; } = string.Empty;

        [SecondaryKey(0), NonUnique]
        [MasterDescription("Sample kind (Unit/Magic)", Example = "Unit")]
        public MetadataSampleType Type { get; init; }

        [MasterDescription("Sample cost", Example = "1")]
        public int Cost { get; init; }

        public static readonly string[] ColumnNames =
        {
            nameof(Id),
            nameof(Name),
            nameof(Type),
            nameof(Cost),
        };
    }

    class RecordWithoutAttribute
    {
        public string PlainField { get; init; } = string.Empty;
    }

    enum SampleStatus
    {
        Active,
        Inactive,
    }

    class RecordWithValidationFields
    {
        public SampleStatus Status { get; init; }

        public bool IsEnabled { get; init; }

        public DateTime CreatedAt { get; init; }

        [MasterRange(1, 10)]
        public double Score { get; init; }

        [MasterChoices("A", "B")]
        public string Grade { get; init; } = string.Empty;

        [MasterPattern("^[A-Z]+$")]
        public string Code { get; init; } = string.Empty;

        public int PlainNumber { get; init; }

        public string PlainText { get; init; } = string.Empty;

        public int? NullableNumber { get; init; }

        public List<int> NumberList { get; init; } = new();
    }

    class RecordWithConflictingTypeDrivenAndExplicitAttribute
    {
        [MasterChoices("Active", "Inactive")]
        public SampleStatus Status { get; init; }
    }

    class RecordWithMultipleExplicitAttributes
    {
        [MasterRange(1, 10)]
        [MasterPattern("^[0-9]+$")]
        public string Value { get; init; } = string.Empty;
    }

    class RecordWithKeyAndRequiredFields
    {
        [PrimaryKey]
        public int Id { get; init; }

        [SecondaryKey(0)]
        public int UniqueCode { get; init; }

        [SecondaryKey(1), NonUnique]
        public int GroupCode { get; init; }

        [MasterRequired]
        public int RequiredNumber { get; init; }
    }

    class RecordWithHintFields
    {
        [MasterHint("Please select a kind")]
        public SampleStatus Status { get; init; }

        [MasterHint("Please enter a number")]
        public int PlainNumber { get; init; }
    }

    class RecordWithUiKindConflicts
    {
        [MasterRequired]
        public SampleStatus RequiredStatus { get; init; }

        [PrimaryKey]
        [MasterChoices("A", "B")]
        public string KeyedChoice { get; init; } = string.Empty;
    }

    class NotAMemoryTableTarget
    {
        [PrimaryKey]
        public int Id { get; init; }
    }

    class RecordReferencingNonMemoryTable
    {
        [MasterReference(typeof(NotAMemoryTableTarget))]
        public int TargetId { get; init; }
    }

    class RecordReferencingTargetWithTwoPrimaryKeys
    {
        [MasterReference(typeof(TargetWithTwoPrimaryKeys))]
        public int TargetId { get; init; }
    }

    class RecordReferencingTargetWithMismatchedKeyType
    {
        [MasterReference(typeof(TargetWithStringPrimaryKey))]
        public int TargetId { get; init; }
    }

    class RecordWithReferenceAndRequired
    {
        [MasterReference(typeof(RefParentMaster))]
        [MasterRequired]
        public int TargetId { get; init; }
    }
}

// 上の異常系テストで使う、[MasterReference] の参照先で [MemoryTable] が付いた型は、
// トップレベルに置く必要があります。MasterMemory と MasterSheet のソースジェネレータが、
// 入れ子になった [MemoryTable] 付きの型を解決したり参照したりできないためです。
[MemoryTable("target_two_pk"), MessagePackObject(true)]
public record TargetWithTwoPrimaryKeys
{
    [PrimaryKey]
    public int Id { get; init; }

    [PrimaryKey]
    public int Id2 { get; init; }
}

[MemoryTable("target_string_pk"), MessagePackObject(true)]
public record TargetWithStringPrimaryKey
{
    [PrimaryKey]
    public string Id { get; init; } = string.Empty;
}
