using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4.Data;
using MasterMemory;
using MasterSheet.Core;
using NUnit.Framework;

namespace MasterSheet.GoogleSync.Tests;

public class MasterSheetTemplateGeneratorTests
{
    [Test]
    public void BuildHeaderNote_PrimaryKeyFieldWithDescriptionAndExample_IncludesFieldIdentifierAndMetadata()
    {
        var field = MasterFieldMetadataExtractor.Extract(
            typeof(SampleMaster),
            new[] { nameof(SampleMaster.Id) }
        )[0];

        var note = MasterSheetTemplateGenerator.BuildHeaderNote(field);

        Assert.That(note, Is.EqualTo("Field: Id\nExample: 1\nKey: Primary\nType: int"));
    }

    [Test]
    public void BuildHeaderNote_SecondaryKeyEnumField_IncludesSecondaryKeyLineAndEnumTypeLabel()
    {
        var field = MasterFieldMetadataExtractor.Extract(
            typeof(SampleMaster),
            new[] { nameof(SampleMaster.Type) }
        )[0];

        var note = MasterSheetTemplateGenerator.BuildHeaderNote(field);

        Assert.That(
            note,
            Is.EqualTo("Field: Type\nExample: Unit\nKey: Secondary\nType: SampleType (Unit/Magic)")
        );
    }

    [Test]
    public void BuildHeaderNote_NonKeyField_OmitsKeyLine()
    {
        var field = MasterFieldMetadataExtractor.Extract(
            typeof(SampleMaster),
            new[] { nameof(SampleMaster.Cost) }
        )[0];

        var note = MasterSheetTemplateGenerator.BuildHeaderNote(field);

        Assert.That(note, Is.EqualTo("Field: Cost\nExample: 1\nType: int"));
    }

    [Test]
    public void BuildHeaderNote_FieldWithoutDescriptionAttribute_StillIncludesFieldIdentifier()
    {
        var field = CreateField("PlainField", "string");

        var note = MasterSheetTemplateGenerator.BuildHeaderNote(field);

        Assert.That(note, Is.EqualTo("Field: PlainField\nType: string"));
    }

    [Test]
    public void BuildHeaderNotes_SampleMaster_ReturnsNotesInColumnOrderMatchingIndividualBuildHeaderNote()
    {
        var notes = MasterSheetTemplateGenerator.BuildHeaderNotes(
            MasterSchemaFactory.FromRecordType<SampleMaster>()
        );

        Assert.That(notes.Count, Is.EqualTo(SampleMaster.ColumnNames.Length));

        var expected = MasterFieldMetadataExtractor
            .Extract(typeof(SampleMaster), SampleMaster.ColumnNames)
            .Select(MasterSheetTemplateGenerator.BuildHeaderNote)
            .ToList();
        Assert.That(notes, Is.EqualTo(expected));

        Assert.That(notes[0], Is.EqualTo("Field: Id\nExample: 1\nKey: Primary\nType: int"));
    }

    [Test]
    public void BuildDataValidationRequest_OneOfListValidation_BuildsOneOfListConditionWithChoicesAndRange()
    {
        var field = MasterFieldMetadataExtractor.Extract(
            typeof(SampleMaster),
            new[] { nameof(SampleMaster.Type) }
        )[0];

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 123,
            columnIndex: 2,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Not.Null);
        Assert.That(request!.Rule.Condition.Type, Is.EqualTo("ONE_OF_LIST"));
        Assert.That(
            request.Rule.Condition.Values.Select(v => v.UserEnteredValue),
            Is.EqualTo(new[] { "Unit", "Magic" })
        );
        Assert.That(request.Rule.ShowCustomUi, Is.True);
        Assert.That(request.Rule.Strict, Is.True);
        Assert.That(request.Range.SheetId, Is.EqualTo(123));
        Assert.That(request.Range.StartColumnIndex, Is.EqualTo(2));
        Assert.That(request.Range.EndColumnIndex, Is.EqualTo(3));
        Assert.That(request.Range.StartRowIndex, Is.EqualTo(1));
        Assert.That(request.Range.EndRowIndex, Is.EqualTo(100));
    }

    [Test]
    public void BuildDataValidationRequest_BooleanValidation_BuildsBooleanCondition()
    {
        var field = CreateField(
            "IsEnabled",
            "bool",
            new MasterFieldValidation(
                new[] { new MasterFieldValidationSource(MasterFieldValidationKind.Boolean) }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 0,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Not.Null);
        Assert.That(request!.Rule.Condition.Type, Is.EqualTo("BOOLEAN"));
        Assert.That(request.Rule.Strict, Is.True);
    }

    [Test]
    public void BuildDataValidationRequest_DateIsValidValidation_ReturnsNoRequest()
    {
        var field = CreateField(
            "CreatedAt",
            "DateTime",
            new MasterFieldValidation(
                new[] { new MasterFieldValidationSource(MasterFieldValidationKind.DateIsValid) }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 0,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Null);
    }

    [Test]
    public void BuildDataValidationRequest_NumberBetweenValidation_ReturnsNoRequest()
    {
        var field = CreateField(
            "Score",
            "double",
            new MasterFieldValidation(
                new[]
                {
                    new MasterFieldValidationSource(
                        MasterFieldValidationKind.NumberBetween,
                        min: 1,
                        max: 10
                    ),
                }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 0,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Null);
    }

    [Test]
    public void BuildDataValidationRequest_CustomRegexValidation_ReturnsNoRequest()
    {
        var field = CreateField(
            "Code",
            "string",
            new MasterFieldValidation(
                new[]
                {
                    new MasterFieldValidationSource(
                        MasterFieldValidationKind.CustomRegex,
                        pattern: "^[A-Z]+$"
                    ),
                }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 1,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Null);
    }

    [Test]
    public void BuildDataValidationRequest_SingleNotBlankValidation_ReturnsNoRequest()
    {
        var field = CreateField(
            "Name",
            "string",
            new MasterFieldValidation(
                new[] { new MasterFieldValidationSource(MasterFieldValidationKind.NotBlank) }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 1,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Null);
    }

    [Test]
    public void BuildDataValidationRequest_SingleUniqueValueValidation_ReturnsNoRequest()
    {
        var field = CreateField(
            "Id",
            "int",
            new MasterFieldValidation(
                new[] { new MasterFieldValidationSource(MasterFieldValidationKind.UniqueValue) }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 0,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Null);
    }

    [Test]
    public void BuildDataValidationRequest_NumberBetweenAndNotBlank_ReturnsNoRequest()
    {
        var field = CreateField(
            "Cost",
            "int",
            new MasterFieldValidation(
                new[]
                {
                    new MasterFieldValidationSource(
                        MasterFieldValidationKind.NumberBetween,
                        min: 0,
                        max: 99
                    ),
                    new MasterFieldValidationSource(MasterFieldValidationKind.NotBlank),
                }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 3,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Null);
    }

    [Test]
    public void BuildDataValidationRequest_NumberBetweenAndUniqueValue_ReturnsNoRequest()
    {
        var field = CreateField(
            "Id",
            "int",
            new MasterFieldValidation(
                new[]
                {
                    new MasterFieldValidationSource(
                        MasterFieldValidationKind.NumberBetween,
                        min: 1,
                        max: 9999
                    ),
                    new MasterFieldValidationSource(MasterFieldValidationKind.UniqueValue),
                }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 0,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Null);
    }

    [Test]
    public void BuildDataValidationRequest_DateIsValidAndUniqueValue_ReturnsNoRequest()
    {
        var field = CreateField(
            "Date",
            "DateTime",
            new MasterFieldValidation(
                new[]
                {
                    new MasterFieldValidationSource(MasterFieldValidationKind.DateIsValid),
                    new MasterFieldValidationSource(MasterFieldValidationKind.UniqueValue),
                }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 2,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Null);
    }

    [Test]
    public void BuildDataValidationRequest_CombinedSourcesContainingUiKind_Throws()
    {
        var field = CreateField(
            "Type",
            "SampleType (Unit/Magic)",
            new MasterFieldValidation(
                new[]
                {
                    new MasterFieldValidationSource(
                        MasterFieldValidationKind.OneOfList,
                        choices: new[] { "Unit", "Magic" }
                    ),
                    new MasterFieldValidationSource(MasterFieldValidationKind.NotBlank),
                }
            )
        );

        Assert.Throws<ArgumentException>(() =>
            MasterSheetTemplateGenerator.BuildDataValidationRequest(
                field,
                sheetId: 0,
                columnIndex: 2,
                startDataRowIndex: 1,
                endDataRowIndex: 100
            )
        );
    }

    [Test]
    public void BuildDataValidationRequest_ValidationWithHint_SetsInputMessage()
    {
        var field = CreateField(
            "IsEnabled",
            "bool",
            new MasterFieldValidation(
                new[] { new MasterFieldValidationSource(MasterFieldValidationKind.Boolean) },
                hint: "Please select TRUE/FALSE"
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 0,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Not.Null);
        Assert.That(request!.Rule.InputMessage, Is.EqualTo("Please select TRUE/FALSE"));
    }

    [Test]
    public void BuildDataValidationRequest_ValidationWithoutHint_LeavesInputMessageNull()
    {
        var field = CreateField(
            "IsEnabled",
            "bool",
            new MasterFieldValidation(
                new[] { new MasterFieldValidationSource(MasterFieldValidationKind.Boolean) }
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 0,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Not.Null);
        Assert.That(request!.Rule.InputMessage, Is.Null);
    }

    [Test]
    public void BuildDataValidationRequest_NonUiValidationWithHint_BuildsAlwaysPassingHintOnlyRule()
    {
        var field = CreateField(
            "Name",
            "string",
            new MasterFieldValidation(
                new[] { new MasterFieldValidationSource(MasterFieldValidationKind.NotBlank) },
                hint: "Please enter a name"
            )
        );

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 1,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Not.Null);
        Assert.That(request!.Rule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(request.Rule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(request.Rule.Condition.Values[0].UserEnteredValue, Is.EqualTo("=TRUE"));
        Assert.That(request.Rule.Strict, Is.False);
        Assert.That(request.Rule.ShowCustomUi, Is.False);
        Assert.That(request.Rule.InputMessage, Is.EqualTo("Please enter a name"));
    }

    [Test]
    public void BuildDataValidationRequest_NoValidation_ReturnsNull()
    {
        var field = CreateField("PlainField", "string");

        var request = MasterSheetTemplateGenerator.BuildDataValidationRequest(
            field,
            sheetId: 0,
            columnIndex: 0,
            startDataRowIndex: 1,
            endDataRowIndex: 100
        );

        Assert.That(request, Is.Null);
    }

    [Test]
    public void MasterFieldValidation_EmptySources_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new MasterFieldValidation(Array.Empty<MasterFieldValidationSource>())
        );
    }

    [TestCase(0, "A")]
    [TestCase(25, "Z")]
    [TestCase(26, "AA")]
    [TestCase(701, "ZZ")]
    [TestCase(702, "AAA")]
    public void ToColumnLetters_ReturnsExpectedA1ColumnLetters(int columnIndex, string expected)
    {
        Assert.That(
            MasterSheetTemplateGenerator.ToColumnLetters(columnIndex),
            Is.EqualTo(expected)
        );
    }

    [Test]
    public void BuildDataValidationRequests_SampleMaster_ReturnsOnlyOneOfListRequestForType()
    {
        var requests = MasterSheetTemplateGenerator.BuildDataValidationRequests(
            MasterSchemaFactory.FromRecordType<SampleMaster>(),
            sheetId: 42
        );

        Assert.That(requests.Count, Is.EqualTo(1));

        var typeColumnIndex = Array.IndexOf(SampleMaster.ColumnNames, nameof(SampleMaster.Type));
        var typeRequest = requests[0];
        Assert.That(typeRequest.SetDataValidation, Is.Not.Null);
        Assert.That(typeRequest.SetDataValidation!.Rule.Condition.Type, Is.EqualTo("ONE_OF_LIST"));
        Assert.That(
            typeRequest.SetDataValidation.Rule.Condition.Values.Select(v => v.UserEnteredValue),
            Is.EqualTo(new[] { "Unit", "Magic" })
        );
        Assert.That(typeRequest.SetDataValidation.Range.SheetId, Is.EqualTo(42));
        Assert.That(
            typeRequest.SetDataValidation.Range.StartColumnIndex,
            Is.EqualTo(typeColumnIndex)
        );
        Assert.That(
            typeRequest.SetDataValidation.Range.EndColumnIndex,
            Is.EqualTo(typeColumnIndex + 1)
        );
        Assert.That(typeRequest.SetDataValidation.Range.StartRowIndex, Is.EqualTo(1));
        Assert.That(
            typeRequest.SetDataValidation.Range.EndRowIndex,
            Is.EqualTo(SheetTemplateOptions.Default.EndDataRowIndexExclusive)
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_RequiredOnlyColumn_BuildsRequiredViolationFormula()
    {
        var requests = MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
            MasterSchemaFactory.FromRecordType<ConditionalFormatFixture>(
                columnNames: _conditionalFormatFixtureHeader
            ),
            sheetId: 0
        );

        var rule = FindConditionalFormatRule(requests, columnIndex: 1);
        Assert.That(rule.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(rule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            rule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=AND(B2=\"\",$A2<>\"\")")
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_RangeAndRequiredColumn_BuildsOrCombinedViolationFormula()
    {
        var requests = MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
            MasterSchemaFactory.FromRecordType<ConditionalFormatFixture>(
                columnNames: _conditionalFormatFixtureHeader
            ),
            sheetId: 0
        );

        var rule = FindConditionalFormatRule(requests, columnIndex: 3);
        Assert.That(rule.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(rule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            rule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=OR(AND(D2=\"\",$A2<>\"\"),AND(D2<>\"\",NOT(AND(D2>=0,D2<=99))))")
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_UniqueValueOnlyColumn_BuildsCountIfViolationFormula()
    {
        var requests = MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
            MasterSchemaFactory.FromRecordType<ConditionalFormatFixture>(
                columnNames: _conditionalFormatFixtureHeader
            ),
            sheetId: 0
        );

        var rule = FindConditionalFormatRule(requests, columnIndex: 0);
        Assert.That(rule.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(rule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            rule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=AND(A2<>\"\",NOT(COUNTIF($A$2:$A$101,A2)=1))")
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_BoolColumn_BuildsTrueFalseViolationFormula()
    {
        var requests = MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
            MasterSchemaFactory.FromRecordType<ConditionalFormatFixture>(
                columnNames: _conditionalFormatFixtureHeader
            ),
            sheetId: 0
        );

        var rule = FindConditionalFormatRule(requests, columnIndex: 4);
        Assert.That(rule.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(rule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            rule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=AND(E2<>\"\",NOT(OR(E2=TRUE,E2=FALSE)))")
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_MixedFixture_SkipsColumnsWithoutValidationAndNumbersRulesSequentially()
    {
        var requests = MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
            MasterSchemaFactory.FromRecordType<ConditionalFormatFixture>(
                columnNames: _conditionalFormatFixtureHeader
            ),
            sheetId: 0
        );

        Assert.That(requests.Count, Is.EqualTo(4));
        Assert.That(
            requests.Select(r => r.AddConditionalFormatRule!.Rule.Ranges[0].StartColumnIndex),
            Is.EqualTo(new int?[] { 0, 1, 3, 4 })
        );
        Assert.That(
            requests.Select(r => r.AddConditionalFormatRule!.Index),
            Is.EqualTo(new int?[] { 0, 1, 2, 3 })
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_RangeAndUniqueValueOnPrimaryKeyColumn_BuildsAndCombinedViolationFormula()
    {
        var requests = MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
            MasterSchemaFactory.FromRecordType<ConditionalFormatRangedKeyFixture>(),
            sheetId: 0
        );

        Assert.That(requests.Count, Is.EqualTo(1));
        var rule = requests[0].AddConditionalFormatRule;
        Assert.That(rule, Is.Not.Null);
        Assert.That(rule!.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(rule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            rule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=AND(A2<>\"\",NOT(AND(AND(A2>=1,A2<=9999),COUNTIF($A$2:$A$101,A2)=1)))")
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_EnumColumn_BuildsOneOfListViolationFormula()
    {
        var requests = MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
            MasterSchemaFactory.FromRecordType<ConditionalFormatEnumFixture>(),
            sheetId: 0
        );

        Assert.That(requests.Count, Is.EqualTo(1));
        var rule = requests[0].AddConditionalFormatRule;
        Assert.That(rule, Is.Not.Null);
        Assert.That(rule!.Rule.Ranges[0].StartColumnIndex, Is.EqualTo(2));
        Assert.That(rule.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(rule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            rule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=AND(C2<>\"\",NOT(OR(C2=\"Unit\",C2=\"Magic\")))")
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_PatternAndDateColumns_BuildRegexMatchAndIsDateViolationFormulas()
    {
        var requests = MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
            MasterSchemaFactory.FromRecordType<ConditionalFormatPatternAndDateFixture>(),
            sheetId: 0
        );

        Assert.That(requests.Count, Is.EqualTo(2));

        var codeRule = FindConditionalFormatRule(requests, columnIndex: 0);
        Assert.That(codeRule.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(codeRule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            codeRule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=AND(A2<>\"\",NOT(REGEXMATCH(TO_TEXT(A2),\"^[A-Z]+$\")))")
        );

        var createdAtRule = FindConditionalFormatRule(requests, columnIndex: 1);
        Assert.That(createdAtRule.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(createdAtRule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            createdAtRule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=AND(B2<>\"\",NOT(ISDATE(B2)))")
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_RequiredWithoutPrimaryKeyColumn_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
                MasterSchemaFactory.FromRecordType<ConditionalFormatRequiredWithoutKeyFixture>(),
                sheetId: 0
            )
        );
    }

    [Test]
    public void BuildConditionalFormatRequests_SampleMaster_ReturnsUniqueValueRuleForIdAndOneOfListRuleForType()
    {
        var requests = MasterSheetTemplateGenerator.BuildConditionalFormatRequests(
            MasterSchemaFactory.FromRecordType<SampleMaster>(),
            sheetId: 42
        );

        Assert.That(requests.Count, Is.EqualTo(2));

        var idColumnIndex = Array.IndexOf(SampleMaster.ColumnNames, nameof(SampleMaster.Id));
        var idRule = requests[0].AddConditionalFormatRule;
        Assert.That(idRule, Is.Not.Null);
        Assert.That(idRule!.Index, Is.EqualTo(0));
        Assert.That(idRule.Rule.Ranges.Count, Is.EqualTo(1));
        Assert.That(idRule.Rule.Ranges[0].SheetId, Is.EqualTo(42));
        Assert.That(idRule.Rule.Ranges[0].StartRowIndex, Is.EqualTo(1));
        Assert.That(
            idRule.Rule.Ranges[0].EndRowIndex,
            Is.EqualTo(SheetTemplateOptions.Default.EndDataRowIndexExclusive)
        );
        Assert.That(idRule.Rule.Ranges[0].StartColumnIndex, Is.EqualTo(idColumnIndex));
        Assert.That(idRule.Rule.Ranges[0].EndColumnIndex, Is.EqualTo(idColumnIndex + 1));
        Assert.That(idRule.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(idRule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            idRule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=AND(A2<>\"\",NOT(COUNTIF($A$2:$A$101,A2)=1))")
        );
        var idColor = idRule.Rule.BooleanRule.Format.BackgroundColorStyle.RgbColor;
        Assert.That(idColor.Red, Is.EqualTo(0.957f));
        Assert.That(idColor.Green, Is.EqualTo(0.78f));
        Assert.That(idColor.Blue, Is.EqualTo(0.765f));

        var typeColumnIndex = Array.IndexOf(SampleMaster.ColumnNames, nameof(SampleMaster.Type));
        var typeRule = requests[1].AddConditionalFormatRule;
        Assert.That(typeRule, Is.Not.Null);
        Assert.That(typeRule!.Index, Is.EqualTo(1));
        Assert.That(typeRule.Rule.Ranges.Count, Is.EqualTo(1));
        Assert.That(typeRule.Rule.Ranges[0].SheetId, Is.EqualTo(42));
        Assert.That(typeRule.Rule.Ranges[0].StartRowIndex, Is.EqualTo(1));
        Assert.That(
            typeRule.Rule.Ranges[0].EndRowIndex,
            Is.EqualTo(SheetTemplateOptions.Default.EndDataRowIndexExclusive)
        );
        Assert.That(typeRule.Rule.Ranges[0].StartColumnIndex, Is.EqualTo(typeColumnIndex));
        Assert.That(typeRule.Rule.Ranges[0].EndColumnIndex, Is.EqualTo(typeColumnIndex + 1));
        Assert.That(typeRule.Rule.BooleanRule.Condition.Type, Is.EqualTo("CUSTOM_FORMULA"));
        Assert.That(typeRule.Rule.BooleanRule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            typeRule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo("=AND(C2<>\"\",NOT(OR(C2=\"Unit\",C2=\"Magic\")))")
        );
        var typeColor = typeRule.Rule.BooleanRule.Format.BackgroundColorStyle.RgbColor;
        Assert.That(typeColor.Red, Is.EqualTo(0.957f));
        Assert.That(typeColor.Green, Is.EqualTo(0.78f));
        Assert.That(typeColor.Blue, Is.EqualTo(0.765f));
    }

    [Test]
    public void BuildDataValidationRequest_ReferenceValidation_BuildsOneOfRangeConditionFromReferencedTable()
    {
        var referencedSchema = MasterSchemaFactory.FromRecordType<ReferenceParentFixture>();
        var schemasByTableName = new Dictionary<string, MasterSchema>
        {
            [referencedSchema.TableName] = referencedSchema,
        };
        var field = CreateField(
            "ParentId",
            "int",
            new MasterFieldValidation(
                new[]
                {
                    new MasterFieldValidationSource(
                        MasterFieldValidationKind.Reference,
                        referencedTableName: referencedSchema.TableName
                    ),
                }
            )
        );

        var request = SheetDataValidationBuilder.BuildRequest(
            field,
            sheetId: 0,
            columnIndex: 1,
            startDataRowIndex: 1,
            endDataRowIndex: 101,
            schemasByTableName
        );

        Assert.That(request, Is.Not.Null);
        Assert.That(request!.Rule.Condition.Type, Is.EqualTo("ONE_OF_RANGE"));
        Assert.That(request.Rule.Condition.Values.Count, Is.EqualTo(1));
        Assert.That(
            request.Rule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo($"='{referencedSchema.TableName}'!A2:A101")
        );
        Assert.That(request.Rule.ShowCustomUi, Is.True);
        Assert.That(request.Rule.Strict, Is.True);
    }

    [Test]
    public void BuildDataValidationRequest_ReferenceValidationWithoutSchemasByTableName_Throws()
    {
        var field = CreateField(
            "ParentId",
            "int",
            new MasterFieldValidation(
                new[]
                {
                    new MasterFieldValidationSource(
                        MasterFieldValidationKind.Reference,
                        referencedTableName: "ref_parent_master"
                    ),
                }
            )
        );

        Assert.Throws<ArgumentException>(() =>
            SheetDataValidationBuilder.BuildRequest(
                field,
                sheetId: 0,
                columnIndex: 1,
                startDataRowIndex: 1,
                endDataRowIndex: 101
            )
        );
    }

    [Test]
    public void BuildDataValidationRequest_ReferenceValidationWithUnknownReferencedTable_Throws()
    {
        var schemasByTableName = new Dictionary<string, MasterSchema>();
        var field = CreateField(
            "ParentId",
            "int",
            new MasterFieldValidation(
                new[]
                {
                    new MasterFieldValidationSource(
                        MasterFieldValidationKind.Reference,
                        referencedTableName: "ref_parent_master"
                    ),
                }
            )
        );

        Assert.Throws<ArgumentException>(() =>
            SheetDataValidationBuilder.BuildRequest(
                field,
                sheetId: 0,
                columnIndex: 1,
                startDataRowIndex: 1,
                endDataRowIndex: 101,
                schemasByTableName
            )
        );
    }

    [Test]
    public async Task CreateSheetAsync_ChildWithReferenceColumn_SendsOneOfRangeDropdownSourcedFromParentTable()
    {
        var parentSchema = MasterSchemaFactory.FromRecordType<ReferenceParentFixture>();
        var childSchema = MasterSchemaFactory.FromRecordType<ReferenceChildFixture>();
        var schemasByTableName = new Dictionary<string, MasterSchema>
        {
            [parentSchema.TableName] = parentSchema,
            [childSchema.TableName] = childSchema,
        };

        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "Sheet1");

        await SheetTemplateService.CreateSheetAsync(
            fake,
            "ss1",
            childSchema,
            templateOptions: null,
            CancellationToken.None,
            schemasByTableName
        );

        var referenceRequest = fake.CapturedDataValidationRequests.Single(r =>
            r.Rule.Condition.Type == "ONE_OF_RANGE"
        );
        Assert.That(
            referenceRequest.Rule.Condition.Values[0].UserEnteredValue,
            Is.EqualTo($"='{parentSchema.TableName}'!A2:A101")
        );
    }

    static MasterFieldMetadata CreateField(
        string name,
        string typeLabel,
        MasterFieldValidation? validation = null
    )
    {
        return new MasterFieldMetadata(
            name: name,
            description: string.Empty,
            example: string.Empty,
            isPrimaryKey: false,
            isSecondaryKey: false,
            typeLabel: typeLabel,
            validation: validation
        );
    }

    static AddConditionalFormatRuleRequest FindConditionalFormatRule(
        IReadOnlyList<Request> requests,
        int columnIndex
    )
    {
        foreach (var request in requests)
        {
            var rule = request.AddConditionalFormatRule;
            if (rule != null && rule.Rule.Ranges[0].StartColumnIndex == columnIndex)
            {
                return rule;
            }
        }

        throw new InvalidOperationException(
            $"Conditional format rule for column {columnIndex} was not found."
        );
    }

    static readonly string[] _conditionalFormatFixtureHeader =
    {
        nameof(ConditionalFormatFixture.Id),
        nameof(ConditionalFormatFixture.Name),
        nameof(ConditionalFormatFixture.Memo),
        nameof(ConditionalFormatFixture.Cost),
        nameof(ConditionalFormatFixture.IsEnabled),
    };

    class ConditionalFormatFixture
    {
        [PrimaryKey]
        public int Id { get; init; }

        [MasterRequired]
        public string Name { get; init; } = string.Empty;

        public string Memo { get; init; } = string.Empty;

        [MasterRange(0, 99)]
        [MasterRequired]
        public int Cost { get; init; }

        public bool IsEnabled { get; init; }
    }

    class ConditionalFormatRangedKeyFixture
    {
        [PrimaryKey]
        [MasterRange(1, 9999)]
        public int Id { get; init; }
    }

    class ConditionalFormatEnumFixture
    {
        public string First { get; init; } = string.Empty;

        public string Second { get; init; } = string.Empty;

        public SampleType Type { get; init; }
    }

    class ConditionalFormatRequiredWithoutKeyFixture
    {
        [MasterRequired]
        public string Name { get; init; } = string.Empty;
    }

    class ConditionalFormatPatternAndDateFixture
    {
        [MasterPattern("^[A-Z]+$")]
        public string Code { get; init; } = string.Empty;

        public DateTime CreatedAt { get; init; }
    }

    class ReferenceChildFixture
    {
        [PrimaryKey]
        public int Id { get; init; }

        [MasterReference(typeof(ReferenceParentFixture))]
        public int ParentId { get; init; }
    }
}

// トップレベルに置いています。このプロジェクトでは推移的に有効になっている MasterMemory の
// ソースジェネレータが、テストクラスの中に入れ子になった [MemoryTable] 型を解決したり
// 参照したりできないためです（MasterSheet.Core.Tests でも同じ制約がありました）。
[MemoryTable("ref_parent_master")]
public class ReferenceParentFixture
{
    [PrimaryKey]
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;
}
