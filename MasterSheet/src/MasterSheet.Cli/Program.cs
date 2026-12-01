using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MasterSheet.Core;
using MasterSheet.Csv;

static class Program
{
    static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintHelp();
            return 0;
        }

        try
        {
            return args[0] switch
            {
                "csv" => await RunCsvAsync(args.Skip(1).ToArray()),
                _ => Fail($"Unknown command '{args[0]}'. Run without args for help."),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    static async Task<int> RunCsvAsync(string[] args)
    {
        if (args.Length == 0)
        {
            PrintHelp();
            return 1;
        }

        return args[0] switch
        {
            "ensure" => await CsvEnsureAsync(args.Skip(1).ToArray()),
            "diff" => CsvDiff(args.Skip(1).ToArray()),
            "validate" => await CsvValidateAsync(args.Skip(1).ToArray()),
            _ => Fail($"Unknown csv subcommand '{args[0]}'."),
        };
    }

    static async Task<int> CsvEnsureAsync(string[] args)
    {
        var dir = RequireOption(args, "--dir");
        var table = RequireOption(args, "--table");
        var columns = RequireOption(args, "--columns")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var mode = GetOption(args, "--mode") ?? "ensure-headers";

        var schema = BuildLightweightSchema(table, columns);
        var store = new CsvMasterSheetStore(dir);
        var options = mode.ToLowerInvariant() switch
        {
            "create-only" => new EnsureTemplateOptions { Mode = EnsureTemplateMode.CreateOnly },
            "skip" => EnsureTemplateOptions.Skip,
            "ensure-headers" => EnsureTemplateOptions.Headers,
            "rebuild" => EnsureTemplateOptions.Rebuild,
            _ => throw new ArgumentException(
                $"Unknown --mode '{mode}'. Use create-only|skip|ensure-headers|rebuild."
            ),
        };

        var message = await store.EnsureTemplateAsync(schema, options);
        Console.WriteLine(message);
        return 0;
    }

    static int CsvDiff(string[] args)
    {
        var dir = RequireOption(args, "--dir");
        var table = RequireOption(args, "--table");
        var columns = RequireOption(args, "--columns")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var path = Path.Combine(dir, table + ".csv");
        if (!File.Exists(path))
        {
            Console.WriteLine($"Missing: {path}");
            return 1;
        }

        var sheet = CsvIO.ReadFile(path, table);
        var schema = BuildLightweightSchema(table, columns);
        var diff = SchemaHeaderDiff.Compare(sheet.Headers, columns);
        Console.WriteLine(diff.Kind);
        Console.WriteLine(diff.ToString());
        Console.WriteLine($"schema-fingerprint: {schema.Fingerprint}");
        return diff.Kind == HeaderDiffKind.Match ? 0 : 2;
    }

    static async Task<int> CsvValidateAsync(string[] args)
    {
        var dir = RequireOption(args, "--dir");
        var table = RequireOption(args, "--table");
        var columns = RequireOption(args, "--columns")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var schema = BuildLightweightSchema(table, columns);
        var store = new CsvMasterSheetStore(dir);
        var sheet = await store.DownloadAsync(schema);
        var diff = SchemaHeaderDiff.Compare(sheet, schema);
        if (diff.Kind != HeaderDiffKind.Match)
        {
            Console.Error.WriteLine(diff.ToString());
            return 2;
        }

        Console.WriteLine(
            $"OK: {table} headers match ({sheet.Rows.Count} data row(s)). fingerprint={schema.Fingerprint}"
        );
        return 0;
    }

    /// <summary>
    /// CLI からはゲーム側のレコード型が見えないので、ヘッダーを扱うためだけに、文字列の列だけでスキーマを作っています。
    /// 型付きの取り込みチェックは、アプリ側のコードで MasterSchemaFactory や生成されたヘルパーを使って行います。
    /// </summary>
    static MasterSchema BuildLightweightSchema(string tableName, IReadOnlyList<string> columns)
    {
        var cols = new List<MasterColumn>(columns.Count);
        for (var i = 0; i < columns.Count; i++)
        {
            cols.Add(
                new MasterColumn(
                    name: columns[i],
                    order: i,
                    clrType: typeof(string),
                    valueType: MasterValueType.String,
                    typeLabel: "string",
                    isPrimaryKey: false,
                    isSecondaryKey: false,
                    description: string.Empty,
                    example: string.Empty,
                    hint: null,
                    validation: null
                )
            );
        }

        return new MasterSchema(
            tableName,
            namespaceName: null,
            recordType: typeof(object),
            columns: cols
        );
    }

    static string RequireOption(string[] args, string name)
    {
        var value = GetOption(args, name);
        if (value == null)
        {
            throw new ArgumentException($"Missing required option {name}.");
        }

        return value;
    }

    static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name)
            {
                return args[i + 1];
            }
        }

        return null;
    }

    static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    static void PrintHelp()
    {
        Console.WriteLine(
            """
            MasterSheet CLI

            csv ensure   --dir <path> --table <name> --columns Id,Name,Value [--mode ensure-headers|create-only|skip|rebuild]
            csv diff     --dir <path> --table <name> --columns Id,Name,Value
            csv validate --dir <path> --table <name> --columns Id,Name,Value

            Examples:
              mastersheet csv ensure --dir ./masters --table item_master --columns Id,Name,Price
              mastersheet csv validate --dir ./masters --table item_master --columns Id,Name,Price

            Note: CLI header tooling uses column names only. Full typed parse/validate uses
            MasterSheet.Core + generated *Sheet helpers (or MasterSchemaFactory) in your app.
            """
        );
    }
}
