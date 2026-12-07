using MasterMemory;
using MessagePack.Resolvers;
using UnityKits.MasterSerializer;
using UnityKits.MasterSerializer.Csv;
using UnityKits.MasterSerializer.Samples.CsvQuickstart;
using UnityKits.MasterSerializer.Samples.CsvQuickstart.Tables;

var mastersDir = Path.Combine(AppContext.BaseDirectory, "masters");
Directory.CreateDirectory(mastersDir);

var store = new CsvTableStore(mastersDir);
var syncResult = await store.SyncTemplateAsync(ItemMasterTable.Schema, TemplateSyncMode.AppendMissing);
Console.WriteLine($"SyncTemplate: {syncResult.TableName} -> {syncResult.Action} ({syncResult.Location})");

var csvPath = store.GetTablePath(ItemMasterTable.TableName);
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
    Console.WriteLine($"Seeded demo rows -> {csvPath}");
}

var resolver = CompositeResolver.Create(MasterMemoryResolver.Instance, StandardResolver.Instance);
var registry = MasterRegistry
    .CreateBuilder<DatabaseBuilder>("Sample")
    .Add(ItemMasterTable.Definition, static (b, rows) => b.Append(rows))
    .Build();

var pipeline = new MasterSyncPipeline(store);
var buildResult = await pipeline.BuildAsync(registry, () => new DatabaseBuilder(resolver));

if (!buildResult.IsSuccess)
{
    Console.Error.WriteLine(buildResult.Report.Format());
    return 1;
}

var binary = buildResult.GetBinaryOrThrow();
var database = new MemoryDatabase(binary.ToArray(), internString: true, formatterResolver: resolver);

Console.WriteLine($"Built binary ({binary.Length} bytes) with {database.ItemMasterTable.Count} item(s):");
foreach (var item in database.ItemMasterTable.All)
{
    Console.WriteLine($"  #{item.Id} {item.Name}  price={item.Price}  category={item.Category}");
}

return 0;
