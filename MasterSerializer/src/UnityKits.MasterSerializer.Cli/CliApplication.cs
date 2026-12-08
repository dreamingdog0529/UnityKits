using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.MasterSerializer.Csv;
using UnityKits.MasterSerializer.GoogleSheets;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.Cli;

internal sealed class CliArgumentException : Exception
{
    public CliArgumentException(string message)
        : base(message) { }
}

internal static class CliApplication
{
    public const int ExitSuccess = 0;
    public const int ExitValidationOrDiffError = 1;
    public const int ExitConfigurationOrAuthError = 2;

    const string DefaultOAuthTokenDirectory = "UserSettings/masterserializer-oauth-token";
    const string DefaultNamespace = "Default";

    public static async Task<int> RunAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default
    )
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintHelp(stdout);
            return ExitSuccess;
        }

        try
        {
            var rest = Slice(args, 1);
            return args[0] switch
            {
                "sheets" => await RunSheetsAsync(rest, stdout, stderr, cancellationToken).ConfigureAwait(false),
                "csv" => await RunCsvAsync(rest, stdout, stderr, cancellationToken).ConfigureAwait(false),
                "schema" => await RunSchemaAsync(rest, stdout, cancellationToken).ConfigureAwait(false),
                "build" => await RunBuildAsync(rest, stdout, stderr, cancellationToken).ConfigureAwait(false),
                _ => FailConfig(stderr, $"Unknown command '{args[0]}'. Run with --help for usage."),
            };
        }
        catch (CliArgumentException ex)
        {
            stderr.WriteLine(ex.Message);
            return ExitConfigurationOrAuthError;
        }
        catch (Exception ex)
            when (ex
                    is ArgumentException
                        or FileNotFoundException
                        or DirectoryNotFoundException
                        or UnauthorizedAccessException
                        or JsonException
                        or NotSupportedException
            )
        {
            stderr.WriteLine(ex.Message);
            return ExitConfigurationOrAuthError;
        }
        catch (MasterValidationException ex)
        {
            stderr.WriteLine(ex.Message);
            return ExitValidationOrDiffError;
        }
        catch (Exception ex)
        {
            stderr.WriteLine(ex.Message);
            return ExitConfigurationOrAuthError;
        }
    }

    static async Task<int> RunSheetsAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken
    )
    {
        if (args.Length == 0)
        {
            return FailConfig(stderr, "Missing sheets subcommand. Use sync, pull, or validate.");
        }

        var rest = Slice(args, 1);
        return args[0] switch
        {
            "sync" => await SheetsSyncAsync(rest, stdout, cancellationToken).ConfigureAwait(false),
            "pull" => await SheetsPullAsync(rest, stdout, cancellationToken).ConfigureAwait(false),
            "validate" => await SheetsValidateAsync(rest, stdout, stderr, cancellationToken).ConfigureAwait(false),
            _ => FailConfig(stderr, $"Unknown sheets subcommand '{args[0]}'."),
        };
    }

    static async Task<int> RunCsvAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken
    )
    {
        if (args.Length == 0)
        {
            return FailConfig(stderr, "Missing csv subcommand. Use sync, diff, or validate.");
        }

        var rest = Slice(args, 1);
        return args[0] switch
        {
            "sync" => await CsvSyncAsync(rest, stdout, cancellationToken).ConfigureAwait(false),
            "diff" => await CsvDiffAsync(rest, stdout, stderr, cancellationToken).ConfigureAwait(false),
            "validate" => await CsvValidateAsync(rest, stdout, stderr, cancellationToken).ConfigureAwait(false),
            _ => FailConfig(stderr, $"Unknown csv subcommand '{args[0]}'."),
        };
    }

    static async Task<int> RunSchemaAsync(string[] args, TextWriter stdout, CancellationToken cancellationToken)
    {
        if (args.Length == 0 || args[0] != "export")
        {
            throw new CliArgumentException("Unknown schema subcommand. Use 'schema export'.");
        }

        var rest = Slice(args, 1);
        var assemblyPath = RequireOption(rest, "--assembly");
        var outPath = GetOption(rest, "--out");

        using var context = SchemaAssemblyContext.Load(assemblyPath);
        var schemas = context.DiscoverSchemas();
        var json = MasterSchemaManifest.Serialize(schemas);

        if (string.IsNullOrWhiteSpace(outPath))
        {
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
        }
        else
        {
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllTextAsync(outPath, json, cancellationToken).ConfigureAwait(false);
            await stdout.WriteLineAsync($"Exported {schemas.Count} schema(s) to '{outPath}'.").ConfigureAwait(false);
        }

        return ExitSuccess;
    }

    static async Task<int> SheetsSyncAsync(string[] args, TextWriter stdout, CancellationToken cancellationToken)
    {
        var schemas = await LoadSchemasFromOptionAsync(args, cancellationToken).ConfigureAwait(false);
        var mode = ParseSyncMode(GetOption(args, "--mode") ?? "append-missing");

        using var target = await OpenSheetsStoreAsync(args, cancellationToken, relatedSchemas: schemas)
            .ConfigureAwait(false);
        var pipeline = new MasterSyncPipeline(target.Store);
        var results = await pipeline.SyncTemplatesAsync(schemas, mode, cancellationToken).ConfigureAwait(false);

        foreach (var result in results)
        {
            await stdout
                .WriteLineAsync($"{result.TableName}: {result.Action} ({result.Location})")
                .ConfigureAwait(false);
        }

        return ExitSuccess;
    }

    static async Task<int> SheetsPullAsync(string[] args, TextWriter stdout, CancellationToken cancellationToken)
    {
        var schemas = await LoadSchemasFromOptionAsync(args, cancellationToken).ConfigureAwait(false);
        var outDir = RequireOption(args, "--out");

        using var target = await OpenSheetsStoreAsync(args, cancellationToken).ConfigureAwait(false);
        var csvStore = new CsvTableStore(outDir);

        foreach (var schema in schemas)
        {
            var table = await target.Store.ReadTableAsync(schema, cancellationToken).ConfigureAwait(false);
            await csvStore.WriteTableAsync(table, cancellationToken).ConfigureAwait(false);
            await stdout
                .WriteLineAsync(
                    $"Pulled {schema.TableName}: {table.Rows.Count} row(s) -> {csvStore.GetTablePath(schema.TableName)}"
                )
                .ConfigureAwait(false);
        }

        return ExitSuccess;
    }

    static async Task<int> SheetsValidateAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken
    )
    {
        var schemas = await LoadSchemasFromOptionAsync(args, cancellationToken).ConfigureAwait(false);

        using var target = await OpenSheetsStoreAsync(args, cancellationToken).ConfigureAwait(false);
        var pipeline = new MasterSyncPipeline(target.Store);
        var report = await pipeline.ValidateAsync(schemas, cancellationToken).ConfigureAwait(false);

        return await WriteValidationReportAsync(report, schemas.Count, stdout, stderr).ConfigureAwait(false);
    }

    static async Task<int> CsvSyncAsync(string[] args, TextWriter stdout, CancellationToken cancellationToken)
    {
        var schemas = await LoadSchemasFromOptionAsync(args, cancellationToken).ConfigureAwait(false);
        var dir = RequireOption(args, "--dir");
        var mode = ParseSyncMode(GetOption(args, "--mode") ?? "append-missing");

        var store = new CsvTableStore(dir);
        var pipeline = new MasterSyncPipeline(store);
        var results = await pipeline.SyncTemplatesAsync(schemas, mode, cancellationToken).ConfigureAwait(false);

        foreach (var result in results)
        {
            await stdout
                .WriteLineAsync($"{result.TableName}: {result.Action} ({result.Location})")
                .ConfigureAwait(false);
        }

        return ExitSuccess;
    }

    static async Task<int> CsvDiffAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken
    )
    {
        var schemas = await LoadSchemasFromOptionAsync(args, cancellationToken).ConfigureAwait(false);
        var dir = RequireOption(args, "--dir");
        var store = new CsvTableStore(dir);
        var hasDiff = false;

        foreach (var schema in schemas)
        {
            var path = store.GetTablePath(schema.TableName);
            if (!File.Exists(path))
            {
                await stderr.WriteLineAsync($"{schema.TableName}: Missing file '{path}'.").ConfigureAwait(false);
                hasDiff = true;
                continue;
            }

            var table = await store.ReadTableAsync(schema, cancellationToken).ConfigureAwait(false);
            var diff = SchemaHeaderDiff.Compare(table, schema);
            if (diff.IsImportable)
            {
                await stdout.WriteLineAsync($"{schema.TableName}: {diff.Kind}").ConfigureAwait(false);
            }
            else
            {
                await stderr.WriteLineAsync($"{schema.TableName}: {diff.Kind} ({diff})").ConfigureAwait(false);
                hasDiff = true;
            }
        }

        return hasDiff ? ExitValidationOrDiffError : ExitSuccess;
    }

    static async Task<int> CsvValidateAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken
    )
    {
        var schemas = await LoadSchemasFromOptionAsync(args, cancellationToken).ConfigureAwait(false);
        var dir = RequireOption(args, "--dir");
        var store = new CsvTableStore(dir);
        var pipeline = new MasterSyncPipeline(store);

        var missingFiles = false;
        foreach (var schema in schemas)
        {
            var path = store.GetTablePath(schema.TableName);
            if (!File.Exists(path))
            {
                await stderr.WriteLineAsync($"{schema.TableName}: Missing CSV file '{path}'.").ConfigureAwait(false);
                missingFiles = true;
            }
        }

        if (missingFiles)
        {
            return ExitValidationOrDiffError;
        }

        var report = await pipeline.ValidateAsync(schemas, cancellationToken).ConfigureAwait(false);
        return await WriteValidationReportAsync(report, schemas.Count, stdout, stderr).ConfigureAwait(false);
    }

    static async Task<int> RunBuildAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken
    )
    {
        var assemblyPath = RequireOption(args, "--assembly");
        var sourceKind = RequireOption(args, "--source").ToLowerInvariant();
        var outPath = RequireOption(args, "--out");
        var namespaceName = GetOption(args, "--namespace") ?? DefaultNamespace;

        using var context = SchemaAssemblyContext.Load(assemblyPath);
        var (registry, createBuilder) = context.DiscoverBuildTarget(namespaceName);

        MasterBuildResult buildResult;
        if (sourceKind == "csv")
        {
            var dir = RequireOption(args, "--dir");
            var store = new CsvTableStore(dir);
            var pipeline = new MasterSyncPipeline();
            buildResult = await pipeline
                .BuildAsync(new[] { new MasterNamespaceSource(store, registry) }, createBuilder, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (sourceKind == "sheets")
        {
            using var target = await OpenSheetsStoreAsync(args, cancellationToken).ConfigureAwait(false);
            var pipeline = new MasterSyncPipeline();
            buildResult = await pipeline
                .BuildAsync(
                    new[] { new MasterNamespaceSource(target.Store, registry) },
                    createBuilder,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        else
        {
            throw new CliArgumentException($"Unknown --source '{sourceKind}'. Use csv or sheets.");
        }

        if (!buildResult.IsSuccess)
        {
            await stderr.WriteLineAsync(buildResult.Report.Format()).ConfigureAwait(false);
            return ExitValidationOrDiffError;
        }

        var binary = buildResult.GetBinaryOrThrow();
        var outDir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        await using (
            var fs = new FileStream(
                outPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true
            )
        )
        {
            await fs.WriteAsync(binary, cancellationToken).ConfigureAwait(false);
        }

        await stdout
            .WriteLineAsync($"Built {outPath} ({binary.Length} bytes, {buildResult.TableRowCounts.Count} table(s)).")
            .ConfigureAwait(false);
        return ExitSuccess;
    }

    static async Task<int> WriteValidationReportAsync(
        ValidationReport report,
        int tableCount,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        if (!report.IsValid)
        {
            await stderr.WriteLineAsync(report.Format()).ConfigureAwait(false);
            return ExitValidationOrDiffError;
        }

        await stdout.WriteLineAsync($"OK: validated {tableCount} table(s) with 0 problems.").ConfigureAwait(false);
        return ExitSuccess;
    }

    static async Task<IReadOnlyList<MasterSchema>> LoadSchemasFromOptionAsync(
        string[] args,
        CancellationToken cancellationToken
    )
    {
        var schemaPath = RequireOption(args, "--schema");
        if (!File.Exists(schemaPath))
        {
            throw new FileNotFoundException("Schema manifest file was not found.", schemaPath);
        }

        var json = await File.ReadAllTextAsync(schemaPath, cancellationToken).ConfigureAwait(false);
        var schemas = MasterSchemaManifest.Deserialize(json);
        if (schemas.Count == 0)
        {
            throw new CliArgumentException($"Schema manifest '{schemaPath}' contains no tables.");
        }

        return schemas;
    }

    static async Task<SheetsTarget> OpenSheetsStoreAsync(
        string[] args,
        CancellationToken cancellationToken,
        IReadOnlyList<MasterSchema>? relatedSchemas = null
    )
    {
        var authPath = RequireOption(args, "--auth");
        var tokenDir = GetOption(args, "--token-dir") ?? DefaultOAuthTokenDirectory;
        var authOptions = LoadAuthOptions(authPath, tokenDir);

        var spreadsheetId = GetOption(args, "--spreadsheet-id");
        if (!string.IsNullOrWhiteSpace(spreadsheetId))
        {
            var store = await GoogleSheetsTableStore
                .CreateAsync(
                    authOptions,
                    spreadsheetId,
                    relatedSchemas: relatedSchemas,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
            return new SheetsTarget(store, workspace: null);
        }

        var driveFolderId = GetOption(args, "--drive-folder");
        if (string.IsNullOrWhiteSpace(driveFolderId))
        {
            throw new CliArgumentException("Specify either --spreadsheet-id or --drive-folder.");
        }

        var version = RequireOption(args, "--version");
        var namespaceName = GetOption(args, "--namespace") ?? DefaultNamespace;

        var workspace = await GoogleSheetsWorkspace
            .CreateAsync(
                authOptions,
                new GoogleWorkspaceOptions(driveFolderId, version),
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
        try
        {
            var info = await workspace
                .EnsureNamespaceAsync(namespaceName, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            var store = workspace.OpenStore(info.SpreadsheetId, relatedSchemas: relatedSchemas);
            return new SheetsTarget(store, workspace);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    static GoogleAuthOptions LoadAuthOptions(string authPath, string tokenDir)
    {
        if (!File.Exists(authPath))
        {
            throw new FileNotFoundException("Google authentication JSON file was not found.", authPath);
        }

        using var stream = File.OpenRead(authPath);
        using var doc = JsonDocument.Parse(stream);
        if (
            doc.RootElement.TryGetProperty("type", out var typeProp)
            && string.Equals(typeProp.GetString(), "service_account", StringComparison.Ordinal)
        )
        {
            return GoogleAuthOptions.FromServiceAccount(authPath);
        }

        return GoogleAuthOptions.FromOAuthUser(authPath, tokenDir);
    }

    static TemplateSyncMode ParseSyncMode(string mode) =>
        mode.ToLowerInvariant() switch
        {
            "create-only" => TemplateSyncMode.CreateOnly,
            "skip" or "skip-if-exists" => TemplateSyncMode.SkipIfExists,
            "append-missing" => TemplateSyncMode.AppendMissing,
            "rebuild" => TemplateSyncMode.Rebuild,
            _ => throw new CliArgumentException(
                $"Unknown --mode '{mode}'. Use create-only|skip|append-missing|rebuild."
            ),
        };

    static string RequireOption(string[] args, string name) =>
        GetOption(args, name) ?? throw new CliArgumentException($"Missing required option {name}.");

    static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == name)
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new CliArgumentException($"Option '{name}' requires a value.");
                }

                return args[i + 1];
            }
        }

        return null;
    }

    static string[] Slice(string[] args, int start)
    {
        if (start >= args.Length)
        {
            return Array.Empty<string>();
        }

        var result = new string[args.Length - start];
        Array.Copy(args, start, result, 0, result.Length);
        return result;
    }

    static int FailConfig(TextWriter stderr, string message)
    {
        stderr.WriteLine(message);
        return ExitConfigurationOrAuthError;
    }

    static void PrintHelp(TextWriter stdout)
    {
        stdout.WriteLine(
            """
            MasterSerializer CLI (masterserializer)

            Usage:
              masterserializer sheets sync     --schema <manifest.json> (--spreadsheet-id <id> | --drive-folder <id> --version <ver> [--namespace <ns>]) --auth <json> [--token-dir <dir>] [--mode append-missing|create-only|skip|rebuild]
              masterserializer sheets pull     --schema <manifest.json> (--spreadsheet-id <id> | --drive-folder <id> --version <ver> [--namespace <ns>]) --out <csv-dir> --auth <json> [--token-dir <dir>]
              masterserializer sheets validate --schema <manifest.json> (--spreadsheet-id <id> | --drive-folder <id> --version <ver> [--namespace <ns>]) --auth <json> [--token-dir <dir>]
              masterserializer csv sync        --schema <manifest.json> --dir <csv-dir> [--mode append-missing|create-only|skip|rebuild]
              masterserializer csv diff        --schema <manifest.json> --dir <csv-dir>
              masterserializer csv validate    --schema <manifest.json> --dir <csv-dir>
              masterserializer schema export   --assembly <Schema.dll> [--out <manifest.json>]
              masterserializer build           --assembly <Schema.dll> --source csv|sheets --out <MasterData.bytes> [--namespace <ns>] [--dir <csv-dir> | (--spreadsheet-id <id> | --drive-folder <id> --version <ver>) --auth <json> [--token-dir <dir>]]

            Exit codes:
              0  Success
              1  Validation or header diff error
              2  Argument, configuration, or authentication error
            """
        );
    }

    sealed class SheetsTarget : IDisposable
    {
        readonly GoogleSheetsWorkspace? _workspace;

        public SheetsTarget(GoogleSheetsTableStore store, GoogleSheetsWorkspace? workspace)
        {
            Store = store;
            _workspace = workspace;
        }

        public GoogleSheetsTableStore Store { get; }

        public void Dispose()
        {
            Store.Dispose();
            _workspace?.Dispose();
        }
    }
}
