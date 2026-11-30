using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using MasterSheet.Core;
using NUnit.Framework;

namespace MasterSheet.GoogleSync.Tests;

public class GoogleSheetsStoreTests
{
    static MasterSchema CreateSchema(params string[] columns) =>
        CreateSchemaWithDescriptions(columns.Select(c => (c, string.Empty)).ToArray());

    static MasterSchema CreateSchemaWithDescriptions(
        params (string name, string description)[] columns
    )
    {
        var cols = new List<MasterColumn>(columns.Length);
        for (var i = 0; i < columns.Length; i++)
        {
            var (name, description) = columns[i];
            cols.Add(
                new MasterColumn(
                    name,
                    i,
                    typeof(string),
                    MasterValueType.String,
                    "string",
                    isPrimaryKey: i == 0,
                    isSecondaryKey: false,
                    description: description,
                    example: string.Empty,
                    hint: null,
                    validation: i == 0
                        ? new MasterFieldValidation(
                            new[]
                            {
                                new MasterFieldValidationSource(
                                    MasterFieldValidationKind.UniqueValue
                                ),
                            }
                        )
                        : null
                )
            );
        }

        return new MasterSchema("item_master", null, typeof(object), cols);
    }

    [Test]
    public async Task EnsureTemplateAsync_CreateOnly_WhenMissing_CreatesSheet()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "Sheet1");
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchema("Id", "Name");

        var message = await store.EnsureTemplateAsync(
            schema,
            new EnsureTemplateOptions { Mode = EnsureTemplateMode.CreateOnly }
        );

        Assert.That(message, Does.Contain("item_master"));
        Assert.That(fake.BatchUpdateCount, Is.GreaterThan(0));

        var table = await store.DownloadAsync(schema);
        Assert.That(table.Headers, Is.EqualTo(new[] { "Id", "Name" }));
    }

    [Test]
    public async Task EnsureTemplateAsync_CreateOnly_WhenExists_Throws()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "item_master");
        fake.SeedSheetValues(
            "ss1",
            "item_master",
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
            }
        );
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchema("Id", "Name");

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await store.EnsureTemplateAsync(
                schema,
                new EnsureTemplateOptions { Mode = EnsureTemplateMode.CreateOnly }
            )
        );
    }

    [Test]
    public async Task EnsureTemplateAsync_SkipIfExists_WhenPresent_DoesNotBatchUpdateForCreate()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "item_master");
        fake.SeedSheetValues(
            "ss1",
            "item_master",
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
            }
        );
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchema("Id", "Name");
        var before = fake.BatchUpdateCount;

        var message = await store.EnsureTemplateAsync(schema, EnsureTemplateOptions.Skip);

        Assert.That(message, Does.Contain("skipped"));
        Assert.That(fake.BatchUpdateCount, Is.EqualTo(before));
    }

    [Test]
    public async Task EnsureTemplateAsync_EnsureHeaders_AppendsTrailingColumns()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "item_master");
        fake.SeedSheetValues(
            "ss1",
            "item_master",
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
                new List<object> { "1", "A" },
            }
        );
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchema("Id", "Name", "Price");

        var message = await store.EnsureTemplateAsync(schema, EnsureTemplateOptions.Headers);

        Assert.That(message, Does.Contain("appended"));
        var table = await store.DownloadAsync(schema);
        Assert.That(table.Headers, Is.EqualTo(new[] { "Id", "Name", "Price" }));
    }

    [Test]
    public async Task EnsureTemplateAsync_EnsureHeaders_OnRename_Throws()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "item_master");
        fake.SeedSheetValues(
            "ss1",
            "item_master",
            new List<IList<object>>
            {
                new List<object> { "Id", "Title" },
            }
        );
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchema("Id", "Name");

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await store.EnsureTemplateAsync(schema, EnsureTemplateOptions.Headers)
        );
    }

    [Test]
    public async Task EnsureTemplateAsync_Rebuild_RecreatesSheet()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "item_master", "other");
        fake.SeedSheetValues(
            "ss1",
            "item_master",
            new List<IList<object>> { new List<object> { "Old" } }
        );
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchema("Id", "Name");

        var message = await store.EnsureTemplateAsync(schema, EnsureTemplateOptions.Rebuild);

        Assert.That(message, Does.Contain("item_master"));
        var table = await store.DownloadAsync(schema);
        Assert.That(table.Headers, Is.EqualTo(new[] { "Id", "Name" }));
    }

    [Test]
    public async Task EnsureTemplateAsync_Rebuild_PreservesRowsRemappedByHeader()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "item_master", "other");
        fake.SeedSheetValues(
            "ss1",
            "item_master",
            new List<IList<object>>
            {
                new List<object> { "Name", "Id", "Legacy" },
                new List<object> { "Alpha", "1", "x" },
                new List<object> { "Beta", "2", "y" },
            }
        );
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchema("Id", "Name", "Price");

        var message = await store.EnsureTemplateAsync(schema, EnsureTemplateOptions.Rebuild);

        Assert.That(message, Does.Contain("item_master"));
        var table = await store.DownloadAsync(schema);
        Assert.That(table.Headers, Is.EqualTo(new[] { "Id", "Name", "Price" }));
        Assert.That(table.Rows.Count, Is.EqualTo(2));
        Assert.That(
            table.Rows[0].Cells.Select(c => c.Text),
            Is.EqualTo(new string?[] { "1", "Alpha", "" })
        );
        Assert.That(
            table.Rows[1].Cells.Select(c => c.Text),
            Is.EqualTo(new string?[] { "2", "Beta", "" })
        );
    }

    [Test]
    public async Task EnsureTemplateAsync_Rebuild_PreservesRows_WhenSheetIsTheOnlyOne()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "item_master");
        fake.SeedSheetValues(
            "ss1",
            "item_master",
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
                new List<object> { "1", "Alpha" },
            }
        );
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchema("Id", "Name", "Price");

        await store.EnsureTemplateAsync(schema, EnsureTemplateOptions.Rebuild);

        var table = await store.DownloadAsync(schema);
        Assert.That(table.Headers, Is.EqualTo(new[] { "Id", "Name", "Price" }));
        Assert.That(table.Rows.Count, Is.EqualTo(1));
        Assert.That(
            table.Rows[0].Cells.Select(c => c.Text),
            Is.EqualTo(new string?[] { "1", "Alpha", "" })
        );
    }

    [Test]
    public async Task EnsureTemplateAsync_Rebuild_PreservesRowsMatchedByColumnName()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "item_master", "other");
        fake.SeedSheetValues(
            "ss1",
            "item_master",
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
                new List<object> { "1", "Alpha" },
            }
        );
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchemaWithDescriptions(("Id", "Unique id"), ("Name", "Display name"));

        await store.EnsureTemplateAsync(schema, EnsureTemplateOptions.Rebuild);

        var table = await store.DownloadAsync(schema);
        Assert.That(table.Headers, Is.EqualTo(new[] { "Unique id", "Display name" }));
        Assert.That(table.Rows.Count, Is.EqualTo(1));
        Assert.That(
            table.Rows[0].Cells.Select(c => c.Text),
            Is.EqualTo(new string?[] { "1", "Alpha" })
        );
    }

    [Test]
    public async Task EnsureTemplateAsync_Rebuild_PreservesDateTimeValues()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "item_master", "other");
        fake.SeedSheetValues(
            "ss1",
            "item_master",
            new List<IList<object>>
            {
                new List<object> { "Name", "At", "Id" },
                new List<object> { "Alpha", 45000.0d, 1.0d },
            }
        );
        var store = new GoogleSheetsStore(fake, "ss1");
        var cols = new List<MasterColumn>
        {
            new(
                "Id",
                0,
                typeof(int),
                MasterValueType.Int32,
                "int",
                true,
                false,
                string.Empty,
                string.Empty,
                null,
                null
            ),
            new(
                "At",
                1,
                typeof(DateTime),
                MasterValueType.DateTime,
                "DateTime",
                false,
                false,
                string.Empty,
                string.Empty,
                null,
                null
            ),
            new(
                "Name",
                2,
                typeof(string),
                MasterValueType.String,
                "string",
                false,
                false,
                string.Empty,
                string.Empty,
                null,
                null
            ),
        };
        var schema = new MasterSchema("item_master", null, typeof(object), cols);

        await store.EnsureTemplateAsync(schema, EnsureTemplateOptions.Rebuild);

        var table = await store.DownloadAsync(schema);
        Assert.That(table.Rows.Count, Is.EqualTo(1));
        Assert.That(table.Rows[0][0].Text, Is.EqualTo("1"));
        Assert.That(
            DateTime.Parse(table.Rows[0][1].Text!, CultureInfo.InvariantCulture),
            Is.EqualTo(DateTime.FromOADate(45000))
        );
        Assert.That(table.Rows[0][2].Text, Is.EqualTo("Alpha"));
    }

    [Test]
    public async Task EnsureTemplateAsync_Create_UsesDescriptionAsHeaderLabel()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", "Sheet1");
        var store = new GoogleSheetsStore(fake, "ss1");
        var schema = CreateSchemaWithDescriptions(("Id", "Unique id"), ("Name", "Display name"));

        await store.EnsureTemplateAsync(
            schema,
            new EnsureTemplateOptions { Mode = EnsureTemplateMode.CreateOnly }
        );

        var table = await store.DownloadAsync(schema);
        Assert.That(table.Headers, Is.EqualTo(new[] { "Unique id", "Display name" }));
        Assert.That(schema.ColumnNames, Is.EqualTo(new[] { "Id", "Name" }));
    }
}
