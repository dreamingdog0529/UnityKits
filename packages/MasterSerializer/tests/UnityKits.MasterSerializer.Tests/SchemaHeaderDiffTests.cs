using NUnit.Framework;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.Tests;

public class SchemaHeaderDiffTests
{
    static readonly string[] _expected = { "Id", "Name", "Value" };
    static readonly string[] _exact = { "Id", "Name", "Value" };
    static readonly string[] _missingTrailing = { "Id", "Name" };
    static readonly string[] _missingValue = { "Value" };
    static readonly string[] _withExtra = { "Id", "Name", "Value", "Extra" };
    static readonly string[] _extraCol = { "Extra" };
    static readonly string[] _reordered = { "Name", "Id", "Value" };
    static readonly string[] _renamed = { "Id", "Title", "Value" };
    static readonly string[] _missingName = { "Name" };
    static readonly string[] _extraTitle = { "Title" };
    static readonly string[] _trailingBlank = { "Id", "Name", "Value", "", "  " };

    [Test]
    public void Compare_ExactMatch_IsImportable()
    {
        var diff = SchemaHeaderDiff.Compare(_exact, _expected);

        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.ExactMatch));
        Assert.That(diff.IsImportable, Is.True);
        Assert.That(diff.MissingColumns, Is.Empty);
        Assert.That(diff.ExtraColumns, Is.Empty);
    }

    [Test]
    public void Compare_MissingTrailingColumn_ReturnsMissingColumns()
    {
        var diff = SchemaHeaderDiff.Compare(_missingTrailing, _expected);

        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.MissingColumns));
        Assert.That(diff.IsImportable, Is.False);
        Assert.That(diff.MissingColumns, Is.EqualTo(_missingValue));
        Assert.That(diff.ExtraColumns, Is.Empty);
    }

    [Test]
    public void Compare_ExtraColumn_ReturnsExtraColumns()
    {
        var diff = SchemaHeaderDiff.Compare(_withExtra, _expected);

        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.ExtraColumns));
        Assert.That(diff.IsImportable, Is.False);
        Assert.That(diff.MissingColumns, Is.Empty);
        Assert.That(diff.ExtraColumns, Is.EqualTo(_extraCol));
    }

    [Test]
    public void Compare_SameSetDifferentOrder_ReturnsReordered()
    {
        var diff = SchemaHeaderDiff.Compare(_reordered, _expected);

        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.Reordered));
        Assert.That(diff.IsImportable, Is.False);
        Assert.That(diff.MissingColumns, Is.Empty);
        Assert.That(diff.ExtraColumns, Is.Empty);
    }

    [Test]
    public void Compare_RenamedColumn_ReturnsMismatched()
    {
        var diff = SchemaHeaderDiff.Compare(_renamed, _expected);

        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.Mismatched));
        Assert.That(diff.IsImportable, Is.False);
        Assert.That(diff.MissingColumns, Is.EqualTo(_missingName));
        Assert.That(diff.ExtraColumns, Is.EqualTo(_extraTitle));
    }

    [Test]
    public void Compare_TrailingBlankHeaders_AreTrimmed()
    {
        var diff = SchemaHeaderDiff.Compare(_trailingBlank, _expected);

        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.ExactMatch));
        Assert.That(diff.IsImportable, Is.True);
    }
}
