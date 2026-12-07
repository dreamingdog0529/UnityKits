using System.Linq;
using NUnit.Framework;
using UnityKits.MasterSerializer.Csv;
using UnityKits.MasterSerializer.GoogleSheets;

namespace UnityKits.MasterSerializer.Tests;

public class PublicApiSurfaceTests
{
    [Test]
    public void CoreAssembly_ExposesExactDesignedPublicTypes()
    {
        var expected = new[]
        {
            "UnityKits.MasterSerializer.CellValue",
            "UnityKits.MasterSerializer.DelegateMasterDataBinaryLoader",
            "UnityKits.MasterSerializer.FileMasterDataBinaryLoader",
            "UnityKits.MasterSerializer.IMasterDataBinaryLoader",
            "UnityKits.MasterSerializer.IMasterDataProvider",
            "UnityKits.MasterSerializer.IMasterDataProvider`1",
            "UnityKits.MasterSerializer.IMasterRegistry",
            "UnityKits.MasterSerializer.IMasterTableStore",
            "UnityKits.MasterSerializer.InMemoryMasterDataBinaryLoader",
            "UnityKits.MasterSerializer.MasterBuildResult",
            "UnityKits.MasterSerializer.MasterChoicesAttribute",
            "UnityKits.MasterSerializer.MasterDataLoadedEventArgs`1",
            "UnityKits.MasterSerializer.MasterDataLoadException",
            "UnityKits.MasterSerializer.MasterDataLoadFailedEventArgs",
            "UnityKits.MasterSerializer.MasterDataProvider",
            "UnityKits.MasterSerializer.MasterDataProvider`1",
            "UnityKits.MasterSerializer.MasterDataProviderBuilder`1",
            "UnityKits.MasterSerializer.MasterDescriptionAttribute",
            "UnityKits.MasterSerializer.MasterNamespaceSource",
            "UnityKits.MasterSerializer.MasterPatternAttribute",
            "UnityKits.MasterSerializer.MasterRangeAttribute",
            "UnityKits.MasterSerializer.MasterReferenceAttribute",
            "UnityKits.MasterSerializer.MasterRegistry",
            "UnityKits.MasterSerializer.MasterRegistry`1",
            "UnityKits.MasterSerializer.MasterRegistryBuilder`1",
            "UnityKits.MasterSerializer.MasterRequiredAttribute",
            "UnityKits.MasterSerializer.MasterSyncPipeline",
            "UnityKits.MasterSerializer.MasterSyncPipelineBuilder",
            "UnityKits.MasterSerializer.MasterTableDefinition`1",
            "UnityKits.MasterSerializer.MasterValidationException",
            "UnityKits.MasterSerializer.Schema.HeaderDiffKind",
            "UnityKits.MasterSerializer.Schema.MasterColumn",
            "UnityKits.MasterSerializer.Schema.MasterFieldConstraints",
            "UnityKits.MasterSerializer.Schema.MasterSchema",
            "UnityKits.MasterSerializer.Schema.MasterSchemaManifest",
            "UnityKits.MasterSerializer.Schema.MasterValueType",
            "UnityKits.MasterSerializer.Schema.SchemaHeaderDiff",
            "UnityKits.MasterSerializer.TableData",
            "UnityKits.MasterSerializer.TableRow",
            "UnityKits.MasterSerializer.TemplateSyncAction",
            "UnityKits.MasterSerializer.TemplateSyncMode",
            "UnityKits.MasterSerializer.TemplateSyncResult",
            "UnityKits.MasterSerializer.ValidationProblem",
            "UnityKits.MasterSerializer.ValidationReport",
        };

        var actual = typeof(MasterSyncPipeline)
            .Assembly.GetExportedTypes()
            .Where(t => !t.IsNested)
            .Select(t => t.FullName!)
            .OrderBy(n => n)
            .ToArray();
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void CsvAssembly_ExposesExactDesignedPublicTypes()
    {
        var expected = new[]
        {
            "UnityKits.MasterSerializer.Csv.CsvStoreOptions",
            "UnityKits.MasterSerializer.Csv.CsvTableStore",
        };

        var actual = typeof(CsvTableStore)
            .Assembly.GetExportedTypes()
            .Where(t => !t.IsNested)
            .Select(t => t.FullName!)
            .OrderBy(n => n)
            .ToArray();
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void GoogleSheetsAssembly_ExposesExactDesignedPublicTypes()
    {
        var expected = new[]
        {
            "UnityKits.MasterSerializer.GoogleSheets.GoogleAuthOptions",
            "UnityKits.MasterSerializer.GoogleSheets.GoogleSheetsNamespaceInfo",
            "UnityKits.MasterSerializer.GoogleSheets.GoogleSheetsTableStore",
            "UnityKits.MasterSerializer.GoogleSheets.GoogleSheetsWorkspace",
            "UnityKits.MasterSerializer.GoogleSheets.GoogleSheetTemplateOptions",
            "UnityKits.MasterSerializer.GoogleSheets.GoogleWorkspaceOptions",
        };

        var actual = typeof(GoogleSheetsTableStore)
            .Assembly.GetExportedTypes()
            .Where(t => !t.IsNested)
            .Select(t => t.FullName!)
            .OrderBy(n => n)
            .ToArray();
        Assert.That(actual, Is.EqualTo(expected));
    }
}
