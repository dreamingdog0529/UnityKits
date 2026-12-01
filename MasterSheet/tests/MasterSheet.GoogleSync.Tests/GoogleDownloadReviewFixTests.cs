using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using MasterSheet.Core;
using NUnit.Framework;

namespace MasterSheet.GoogleSync.Tests;

public class GoogleDownloadReviewFixTests
{
    static MasterSchema CreateSchema()
    {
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
                "Price",
                1,
                typeof(double),
                MasterValueType.Double,
                "double",
                false,
                false,
                string.Empty,
                string.Empty,
                null,
                null
            ),
            new(
                "At",
                2,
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
        };
        return new MasterSchema("item_master", null, typeof(object), cols);
    }

    [Test]
    public async Task Download_UnformattedValues_ParseInvariantly()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            var fake = new FakeSheetsService();
            fake.SeedSpreadsheet("ss1", "item_master");
            var serial = DateTime.FromOADate(45000); // 2023-03-15
            fake.SeedSheetValues(
                "ss1",
                "item_master",
                new List<IList<object>>
                {
                    new List<object> { "Id", "Price", "At" },
                    new List<object> { 1.0d, 1234.5d, 45000.0d },
                }
            );

            var store = new GoogleSheetsStore(fake, "ss1");
            var table = await store.DownloadAsync(CreateSchema());

            Assert.That(table.Rows.Count, Is.EqualTo(1));
            Assert.That(table.Rows[0][0].Text, Is.EqualTo("1"));
            Assert.That(table.Rows[0][1].Text, Is.EqualTo("1234.5"));
            Assert.That(
                DateTime.Parse(table.Rows[0][2].Text!, CultureInfo.InvariantCulture),
                Is.EqualTo(serial)
            );
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }
}
