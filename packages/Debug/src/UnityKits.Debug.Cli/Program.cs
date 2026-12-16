using System.Reflection;
using UnityKits.Debug.Http;

namespace UnityKits.Debug.Cli;

internal static class Program
{
    public static Task<int> Main(string[] args) => RunAsync(args, Console.Out, Console.Error, Console.In);

    internal static Task<int> RunAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default
    ) => RunAsync(args, stdout, stderr, Console.In, cancellationToken);

    internal static async Task<int> RunAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        TextReader stdin,
        CancellationToken cancellationToken = default
    )
    {
        if (!CliOptions.TryParse(args, out var options, out var parseError))
        {
            await stderr.WriteLineAsync(parseError).ConfigureAwait(false);
            return 2;
        }

        if (options.ShowVersion)
        {
            var version = typeof(Program)
                .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion
                ?? typeof(Program).Assembly.GetName().Version?.ToString()
                ?? "0.0.0";
            await stdout.WriteLineAsync(version).ConfigureAwait(false);
            return 0;
        }

        if (options.ShowHelp || options.CommandArgs.Length == 0)
        {
            await stdout.WriteLineAsync(GetHelpText()).ConfigureAwait(false);
            return options.ShowHelp ? 0 : 2;
        }

        if (
            !options.TryResolveConnection(
                out var baseUri,
                out var token,
                out var allowRemoteEffective,
                out var connectionError,
                Environment.GetEnvironmentVariable,
                stdin
            )
        )
        {
            await stderr.WriteLineAsync(connectionError).ConfigureAwait(false);
            return 2;
        }

        try
        {
            using var client = new DebugHttpClient(baseUri, token, allowRemoteEffective);
            return await CliCommandRunner
                .ExecuteAsync(client, options, stdout, stderr, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }
        catch (HttpRequestException ex)
        {
            await stderr.WriteLineAsync($"HTTP request failed: {ex.Message}").ConfigureAwait(false);
            return 1;
        }
        catch (TaskCanceledException)
        {
            await stderr.WriteLineAsync("Request timed out or was cancelled.").ConfigureAwait(false);
            return 1;
        }
    }

    private static string GetHelpText() => """
        unitykits-debug - UnityKits.Debug unified observability and remote control CLI

        Global options:
          --url <uri>                  Server base URL (or UNITYKITS_DEBUG_URL; pair with --token or --token-stdin)
          --token <token>              Bearer token (exposes token in process list; prefer --token-stdin, env, or connection file)
          --token-stdin                Read Bearer token from the first line of standard input (pairs with --url)
          --connection-file <path>     Local connection JSON path (or UNITYKITS_DEBUG_CONNECTION_FILE; defaults to user-private dir)
          --allow-remote               Allow explicit remote HTTPS via --url/--token(-stdin) or env vars (ignored for connection files)
          --no-wait                    Return immediately after enqueueing commands
          --pretty                     Pretty-print JSON responses
          --version                    Show version
          -h, --help                   Show help

        Commands:
          status
          snapshot [--section <name>]
          sections
          section <name>
          nodes [--kind <kind>] [--prefix <prefix>] [--enabled-only]
          node <id>
          invoke <id>
          set <id> <value>
          close <id>
          send <id> <action> [--arg <key>=<value>]...
          command <id>
          cancel <id>
          wait <id> [--value <value>] [--enabled <bool>] [--timeout <ms>]
          record start [--id <recordingId>]
          record stop
          recordings
          replay [--id <recordingId>] [--stop-on-failure] [--no-compare]
        """;
}
