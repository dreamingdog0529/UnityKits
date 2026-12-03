using NUnit.Framework;

namespace UnityKits.MasterSheet.Core.Tests;

public class SchemaHeaderDiffTests
{
    private static readonly string[] _actualHeaders4 = new[] { "Id" };
    private static readonly string[] _actualHeaders3 = new[] { "Id", "Title" };
    private static readonly string[] _expected = new[] { "Value" };
    private static readonly string[] _expectedHeaders = new[] { "Id", "Name", "Value" };
    private static readonly string[] _actualHeaders2 = new[] { "Id", "Name", "Extra" };
    private static readonly string[] _actualHeaders = new[] { "Id", "Name" };

    [Test]
    public void Compare_ExactMatch_ReturnsMatch()
    {
        var diff = SchemaHeaderDiff.Compare(_actualHeaders, _actualHeaders);
        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.Match));
        Assert.That(diff.IsCompatibleWithAppendMissingColumns, Is.True);
    }

    [Test]
    public void Compare_Prefix_ReturnsMissingTrailing()
    {
        var diff = SchemaHeaderDiff.Compare(_actualHeaders, _expectedHeaders);
        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.MissingTrailingColumns));
        Assert.That(diff.MissingTrailingColumns, Is.EqualTo(_expected));
        Assert.That(diff.IsCompatibleWithAppendMissingColumns, Is.True);
    }

    [Test]
    public void Compare_Extra_ReturnsExtraColumns()
    {
        var diff = SchemaHeaderDiff.Compare(_actualHeaders2, _actualHeaders);
        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.ExtraColumns));
        Assert.That(diff.IsCompatibleWithAppendMissingColumns, Is.False);
        Assert.That(diff.IsValidForImport, Is.False);
        Assert.That(diff.ImportErrorCode, Is.EqualTo("HeaderExtra"));
    }

    [Test]
    public void Compare_Rename_ReturnsReorderedOrRenamed()
    {
        var diff = SchemaHeaderDiff.Compare(_actualHeaders3, _actualHeaders);
        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.ReorderedOrRenamed));
        Assert.That(diff.IsCompatibleWithAppendMissingColumns, Is.False);
        Assert.That(diff.IsValidForImport, Is.False);
        Assert.That(diff.ImportErrorCode, Is.EqualTo("HeaderMismatch"));
    }

    [Test]
    public void Compare_Match_IsValidForImport()
    {
        var diff = SchemaHeaderDiff.Compare(_actualHeaders, _actualHeaders);
        Assert.That(diff.IsValidForImport, Is.True);
    }

    [Test]
    public void Compare_MissingTrailing_IsNotValidForImport()
    {
        var diff = SchemaHeaderDiff.Compare(_actualHeaders4, _actualHeaders);
        Assert.That(diff.IsCompatibleWithAppendMissingColumns, Is.True);
        Assert.That(diff.IsValidForImport, Is.False);
        Assert.That(diff.ImportErrorCode, Is.EqualTo("HeaderMissing"));
    }
}
