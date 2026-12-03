using UnityKits.MasterSheet.Core;
using UnityKits.MasterSheet.Csv;
using UnityKits.MasterSheet.Samples.CsvQuickstart;

var mastersDir = Path.Combine(AppContext.BaseDirectory, "masters");
Directory.CreateDirectory(mastersDir);

var store = new CsvMasterSheetStore(mastersDir);
var prepareMsg = await store.PrepareTemplateAsync(ItemMasterSheet.Schema, PrepareTemplateOptions.AppendMissing);
Console.WriteLine($"PrepareTemplate: {prepareMsg}");

var csvPath = store.GetPath(ItemMasterSheet.Schema);
var lines = await File.ReadAllLinesAsync(csvPath);
if (lines.Length <= 1)
{
    await File.WriteAllTextAsync(
        csvPath,
        """
        Id,Name,Price,Category
        1001,Potion,50,Consumable
        1002,Iron Sword,200,Equipment
        1003,Herb,10,Material
        """
    );
    Console.WriteLine($"Seeded demo rows → {csvPath}");
}

var sheet = await store.DownloadAsync(ItemMasterSheet.Schema);
var result = ItemMasterSheet.TryParseAll(sheet);

if (!result.Report.IsValid)
{
    Console.Error.WriteLine("Validation failed:");
    foreach (var problem in result.Report.Problems)
    {
        Console.Error.WriteLine($"  {problem}");
    }

    return 1;
}

Console.WriteLine($"Parsed {result.Records.Count} item(s):");
foreach (var item in result.Records)
{
    Console.WriteLine($"  #{item.Id} {item.Name}  price={item.Price}  category={item.Category}");
}

Console.WriteLine();
Console.WriteLine("Next: wire ItemMasterSheet.CreateBinding into MasterRegistry");
Console.WriteLine("      and build a MasterMemory binary (see samples/README.md).");
return 0;
