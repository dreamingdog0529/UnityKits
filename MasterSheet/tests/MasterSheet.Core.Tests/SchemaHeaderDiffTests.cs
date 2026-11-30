using NUnit.Framework;

namespace MasterSheet.Core.Tests;

public class SchemaHeaderDiffTests
{
    [Test]
    public void Compare_ExactMatch_ReturnsMatch()
    {
        var diff = SchemaHeaderDiff.Compare(new[] { "Id", "Name" }, new[] { "Id", "Name" });
        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.Match));
        Assert.That(diff.IsCompatibleWithEnsureHeaders, Is.True);
    }

    [Test]
    public void Compare_Prefix_ReturnsMissingTrailing()
    {
        var diff = SchemaHeaderDiff.Compare(
            new[] { "Id", "Name" },
            new[] { "Id", "Name", "Value" }
        );
        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.MissingTrailingColumns));
        Assert.That(diff.MissingTrailingColumns, Is.EqualTo(new[] { "Value" }));
        Assert.That(diff.IsCompatibleWithEnsureHeaders, Is.True);
    }

    [Test]
    public void Compare_Extra_ReturnsExtraColumns()
    {
        var diff = SchemaHeaderDiff.Compare(
            new[] { "Id", "Name", "Extra" },
            new[] { "Id", "Name" }
        );
        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.ExtraColumns));
        Assert.That(diff.IsCompatibleWithEnsureHeaders, Is.False);
        Assert.That(diff.IsValidForImport, Is.False);
        Assert.That(diff.ImportErrorCode, Is.EqualTo("HeaderExtra"));
    }

    [Test]
    public void Compare_Rename_ReturnsReorderedOrRenamed()
    {
        var diff = SchemaHeaderDiff.Compare(new[] { "Id", "Title" }, new[] { "Id", "Name" });
        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.ReorderedOrRenamed));
        Assert.That(diff.IsCompatibleWithEnsureHeaders, Is.False);
        Assert.That(diff.IsValidForImport, Is.False);
        Assert.That(diff.ImportErrorCode, Is.EqualTo("HeaderMismatch"));
    }

    [Test]
    public void Compare_Match_IsValidForImport()
    {
        var diff = SchemaHeaderDiff.Compare(new[] { "Id", "Name" }, new[] { "Id", "Name" });
        Assert.That(diff.IsValidForImport, Is.True);
    }

    [Test]
    public void Compare_MissingTrailing_IsNotValidForImport()
    {
        var diff = SchemaHeaderDiff.Compare(new[] { "Id" }, new[] { "Id", "Name" });
        Assert.That(diff.IsCompatibleWithEnsureHeaders, Is.True);
        Assert.That(diff.IsValidForImport, Is.False);
        Assert.That(diff.ImportErrorCode, Is.EqualTo("HeaderMissing"));
    }
}
