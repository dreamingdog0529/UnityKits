using System.Globalization;
using System.Text.Json;
using UnityKits.Debug.Http;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Cli;

internal static class CliCommandRunner
{
    private static readonly JsonSerializerOptions _prettyOptions = new() { WriteIndented = true };

    public static async Task<int> ExecuteAsync(
        DebugHttpClient client,
        CliOptions options,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken
    )
    {
        var args = options.CommandArgs;
        if (args.Length == 0)
        {
            await stderr.WriteLineAsync("No command specified. Use --help for usage.").ConfigureAwait(false);
            return 2;
        }

        var (response, parseError) = await DispatchAsync(client, options, args, cancellationToken)
            .ConfigureAwait(false);
        if (parseError is not null)
        {
            await stderr.WriteLineAsync(parseError).ConfigureAwait(false);
            return 2;
        }

        var output = FormatOutput(response!.Body, options.Pretty);
        if (response.IsSuccessStatusCode)
        {
            await stdout.WriteLineAsync(output).ConfigureAwait(false);
            return 0;
        }

        await stderr.WriteLineAsync(output).ConfigureAwait(false);
        return 1;
    }

    private static async Task<(DebugHttpResponse? Response, string? Error)> DispatchAsync(
        DebugHttpClient client,
        CliOptions options,
        string[] args,
        CancellationToken cancellationToken
    )
    {
        var wait = !options.NoWait;
        switch (args[0])
        {
            case "status":
                return args.Length == 1
                    ? (await client.GetHealthAsync(cancellationToken).ConfigureAwait(false), null)
                    : (null, "Usage: unitykits-debug status");

            case "snapshot":
                return await RunSnapshotAsync(client, args, cancellationToken).ConfigureAwait(false);

            case "sections":
                return args.Length == 1
                    ? (await client.GetSectionsAsync(cancellationToken).ConfigureAwait(false), null)
                    : (null, "Usage: unitykits-debug sections");

            case "section":
                return args.Length == 2
                    ? (await client.GetSectionAsync(args[1], cancellationToken).ConfigureAwait(false), null)
                    : (null, "Usage: unitykits-debug section <name>");

            case "nodes":
                return await RunNodesAsync(client, args, cancellationToken).ConfigureAwait(false);

            case "node":
                return args.Length == 2
                    ? (await client.GetNodeAsync(args[1], cancellationToken).ConfigureAwait(false), null)
                    : (null, "Usage: unitykits-debug node <id>");

            case "invoke":
                return args.Length == 2
                    ? (
                        await client
                            .SendCommandAsync(args[1], SignalActions.Invoke, null, wait, cancellationToken)
                            .ConfigureAwait(false),
                        null
                    )
                    : (null, "Usage: unitykits-debug invoke <id>");

            case "close":
                return args.Length == 2
                    ? (
                        await client
                            .SendCommandAsync(args[1], SignalActions.Close, null, wait, cancellationToken)
                            .ConfigureAwait(false),
                        null
                    )
                    : (null, "Usage: unitykits-debug close <id>");

            case "set":
                if (args.Length != 3)
                {
                    return (null, "Usage: unitykits-debug set <id> <value>");
                }

                var setArgs = new Dictionary<string, SignalValue>(1, StringComparer.Ordinal)
                {
                    [SignalActions.ValueArgument] = CliOptions.ParseScalar(args[2]),
                };
                return (
                    await client
                        .SendCommandAsync(args[1], SignalActions.SetValue, setArgs, wait, cancellationToken)
                        .ConfigureAwait(false),
                    null
                );

            case "send":
                return await RunSendAsync(client, args, wait, cancellationToken).ConfigureAwait(false);

            case "command":
                return args.Length == 2
                    ? (await client.GetCommandAsync(args[1], cancellationToken).ConfigureAwait(false), null)
                    : (null, "Usage: unitykits-debug command <id>");

            case "cancel":
                return args.Length == 2
                    ? (await client.CancelCommandAsync(args[1], cancellationToken).ConfigureAwait(false), null)
                    : (null, "Usage: unitykits-debug cancel <id>");

            case "wait":
                return await RunWaitAsync(client, args, cancellationToken).ConfigureAwait(false);

            case "record":
                return await RunRecordAsync(client, args, cancellationToken).ConfigureAwait(false);

            case "recordings":
                return args.Length == 1
                    ? (await client.GetRecordingsAsync(cancellationToken).ConfigureAwait(false), null)
                    : (null, "Usage: unitykits-debug recordings");

            case "replay":
                return await RunReplayAsync(client, args, cancellationToken).ConfigureAwait(false);

            default:
                return (null, $"Unknown command '{args[0]}'. Use --help for usage.");
        }
    }

    private static async Task<(DebugHttpResponse?, string?)> RunSnapshotAsync(
        DebugHttpClient client,
        string[] args,
        CancellationToken cancellationToken
    )
    {
        string? section = null;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--section" && i + 1 < args.Length)
            {
                section = args[++i];
            }
            else
            {
                return (null, "Usage: unitykits-debug snapshot [--section <name>]");
            }
        }

        return (await client.GetSnapshotAsync(section, cancellationToken).ConfigureAwait(false), null);
    }

    private static async Task<(DebugHttpResponse?, string?)> RunNodesAsync(
        DebugHttpClient client,
        string[] args,
        CancellationToken cancellationToken
    )
    {
        SignalNodeKind? kind = null;
        string? prefix = null;
        var enabledOnly = false;

        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--kind" && i + 1 < args.Length)
            {
                var rawKind = args[++i];
                if (
                    int.TryParse(rawKind, out _)
                    || !Enum.TryParse<SignalNodeKind>(rawKind, true, out var parsed)
                    || !Enum.IsDefined(parsed)
                )
                {
                    return (null, $"Unknown node kind '{rawKind}'.");
                }

                kind = parsed;
            }
            else if (args[i] == "--prefix" && i + 1 < args.Length)
            {
                prefix = args[++i];
            }
            else if (args[i] == "--enabled-only")
            {
                enabledOnly = true;
            }
            else
            {
                return (null, "Usage: unitykits-debug nodes [--kind <kind>] [--prefix <prefix>] [--enabled-only]");
            }
        }

        return (await client.GetNodesAsync(kind, prefix, enabledOnly, cancellationToken).ConfigureAwait(false), null);
    }

    private static async Task<(DebugHttpResponse?, string?)> RunSendAsync(
        DebugHttpClient client,
        string[] args,
        bool wait,
        CancellationToken cancellationToken
    )
    {
        if (args.Length < 3)
        {
            return (null, "Usage: unitykits-debug send <id> <action> [--arg <key>=<value>]...");
        }

        var arguments = new Dictionary<string, SignalValue>(StringComparer.Ordinal);
        for (var i = 3; i < args.Length; i++)
        {
            if (args[i] != "--arg" || i + 1 >= args.Length)
            {
                return (null, "Usage: unitykits-debug send <id> <action> [--arg <key>=<value>]...");
            }

            var pair = args[++i];
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                return (null, $"Invalid --arg format '{pair}'. Expected key=value.");
            }

            var key = pair.Substring(0, eq);
            var val = pair.Substring(eq + 1);
            arguments[key] = CliOptions.ParseScalar(val);
        }

        return (
            await client
                .SendCommandAsync(args[1], args[2], arguments.Count == 0 ? null : arguments, wait, cancellationToken)
                .ConfigureAwait(false),
            null
        );
    }

    private static async Task<(DebugHttpResponse?, string?)> RunWaitAsync(
        DebugHttpClient client,
        string[] args,
        CancellationToken cancellationToken
    )
    {
        if (args.Length < 2)
        {
            return (null, "Usage: unitykits-debug wait <id> [--value <v>] [--enabled <bool>] [--timeout <ms>]");
        }

        SignalValue? expectedValue = null;
        bool? expectedEnabled = null;
        int? timeoutMs = null;

        for (var i = 2; i < args.Length; i++)
        {
            if (args[i] == "--value" && i + 1 < args.Length)
            {
                expectedValue = CliOptions.ParseScalar(args[++i]);
            }
            else if (args[i] == "--enabled" && i + 1 < args.Length)
            {
                if (!bool.TryParse(args[++i], out var b))
                {
                    return (null, $"Invalid boolean for --enabled: '{args[i]}'.");
                }

                expectedEnabled = b;
            }
            else if (args[i] == "--timeout" && i + 1 < args.Length)
            {
                if (!int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) || ms < 0)
                {
                    return (null, $"Invalid non-negative integer for --timeout: '{args[i]}'.");
                }

                timeoutMs = ms;
            }
            else
            {
                return (null, "Usage: unitykits-debug wait <id> [--value <v>] [--enabled <bool>] [--timeout <ms>]");
            }
        }

        return (
            await client
                .WaitForNodeAsync(args[1], expectedValue, expectedEnabled, timeoutMs, cancellationToken)
                .ConfigureAwait(false),
            null
        );
    }

    private static async Task<(DebugHttpResponse?, string?)> RunRecordAsync(
        DebugHttpClient client,
        string[] args,
        CancellationToken cancellationToken
    )
    {
        if (args.Length >= 2 && args[1] == "start")
        {
            string? id = null;
            for (var i = 2; i < args.Length; i++)
            {
                if (args[i] == "--id" && i + 1 < args.Length)
                {
                    id = args[++i];
                }
                else
                {
                    return (null, "Usage: unitykits-debug record start [--id <recordingId>]");
                }
            }

            return (await client.StartRecordingAsync(id, cancellationToken).ConfigureAwait(false), null);
        }

        if (args.Length == 2 && args[1] == "stop")
        {
            return (await client.StopRecordingAsync(cancellationToken).ConfigureAwait(false), null);
        }

        return (null, "Usage: unitykits-debug record <start [--id <id>]|stop>");
    }

    private static async Task<(DebugHttpResponse?, string?)> RunReplayAsync(
        DebugHttpClient client,
        string[] args,
        CancellationToken cancellationToken
    )
    {
        string? id = null;
        var stopOnFailure = false;
        var compareFinal = true;

        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--id" && i + 1 < args.Length)
            {
                id = args[++i];
            }
            else if (args[i] == "--stop-on-failure")
            {
                stopOnFailure = true;
            }
            else if (args[i] == "--no-compare")
            {
                compareFinal = false;
            }
            else
            {
                return (null, "Usage: unitykits-debug replay [--id <recordingId>] [--stop-on-failure] [--no-compare]");
            }
        }

        return (
            await client.ReplayAsync(id, stopOnFailure, compareFinal, cancellationToken).ConfigureAwait(false),
            null
        );
    }

    private static string FormatOutput(string body, bool pretty)
    {
        if (!pretty || string.IsNullOrWhiteSpace(body))
        {
            return body;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            return JsonSerializer.Serialize(doc.RootElement, _prettyOptions);
        }
        catch (JsonException)
        {
            return body;
        }
    }
}
