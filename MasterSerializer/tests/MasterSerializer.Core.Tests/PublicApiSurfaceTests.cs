using System.Linq;
using MasterSerializer.Csv;
using MasterSerializer.GoogleSheets;
using NUnit.Framework;

namespace MasterSerializer.Core.Tests;

public class PublicApiSurfaceTests
{
    [Test]
    public void CoreAssembly_ExposesExactDesignedPublicTypes()
    {
        var expected = new[] { "MasterSerializer.CellValue", "MasterSerializer.IMasterRegistry", "MasterSerializer.IMasterTableStore", "MasterSerializer.MasterBuildResult", "MasterSerializer.MasterChoicesAttribute", "MasterSerializer.MasterDescriptionAttribute", "MasterSerializer.MasterNamespaceSource", "MasterSerializer.MasterPatternAttribute", "MasterSerializer.MasterRangeAttribute", "MasterSerializer.MasterReferenceAttribute", "MasterSerializer.MasterRegistry", "MasterSerializer.MasterRegistry`1", "MasterSerializer.MasterRegistryBuilder`1", "MasterSerializer.MasterRequiredAttribute", "MasterSerializer.MasterSyncPipeline", "MasterSerializer.MasterTableDefinition`1", "MasterSerializer.MasterValidationException", "MasterSerializer.Schema.HeaderDiffKind", "MasterSerializer.Schema.MasterColumn", "MasterSerializer.Schema.MasterFieldConstraints", "MasterSerializer.Schema.MasterSchema", "MasterSerializer.Schema.MasterSchemaManifest", "MasterSerializer.Schema.MasterValueType", "MasterSerializer.Schema.SchemaHeaderDiff", "MasterSerializer.TableData", "MasterSerializer.TableRow", "MasterSerializer.TemplateSyncAction", "MasterSerializer.TemplateSyncMode", "MasterSerializer.TemplateSyncResult", "MasterSerializer.ValidationProblem", "MasterSerializer.ValidationReport" };

        var actual = typeof(MasterSyncPipeline).Assembly.GetExportedTypes().Where(t => !t.IsNested).Select(t => t.FullName!).OrderBy(n => n).ToArray();
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void CsvAssembly_ExposesExactDesignedPublicTypes()
    {
        var expected = new[] { "MasterSerializer.Csv.CsvStoreOptions", "MasterSerializer.Csv.CsvTableStore" };

        var actual = typeof(CsvTableStore).Assembly.GetExportedTypes().Where(t => !t.IsNested).Select(t => t.FullName!).OrderBy(n => n).ToArray();
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void GoogleSheetsAssembly_ExposesExactDesignedPublicTypes()
    {
        var expected = new[] { "MasterSerializer.GoogleSheets.GoogleAuthOptions", "MasterSerializer.GoogleSheets.GoogleSheetsNamespaceInfo", "MasterSerializer.GoogleSheets.GoogleSheetsTableStore", "MasterSerializer.GoogleSheets.GoogleSheetsWorkspace", "MasterSerializer.GoogleSheets.GoogleSheetTemplateOptions", "MasterSerializer.GoogleSheets.GoogleWorkspaceOptions" };

        var actual = typeof(GoogleSheetsTableStore).Assembly.GetExportedTypes().Where(t => !t.IsNested).Select(t => t.FullName!).OrderBy(n => n).ToArray();
        Assert.That(actual, Is.EqualTo(expected));
    }
}
