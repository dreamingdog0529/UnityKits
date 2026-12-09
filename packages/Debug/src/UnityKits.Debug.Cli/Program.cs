using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Debug.Http;
using UnityKits.Debug.Signals;

var cli = new DebugCli(Console.Out, Console.Error);
return await cli.RunAsync(args);

internal sealed class DebugCli
{
    private static readonly JsonSerializerOptions _prettyJsonOptions = new JsonSerializerOptions
    {
        WriteIndented = true,
    };

    private readonly TextWriter _stdout;
    private readonly TextWriter _stderr;
    private string? _urlOption;
    private string? _tokenOption;
    private string? _connectionFileOption;
    private bool _noWait;
    private bool _pretty;

    internal DebugCli(TextWriter stdout, TextWriter stderr)
    {
        _stdout = stdout;
        _stderr = stderr;
    }

    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        var position = 0;
        while (position < args.Length && args[position].StartsWith('-'))
        {
            var option = args[position++];
            switch (option)
            {
                case "-h":
                case "--help":
                    WriteHelp(_stdout);
                    return 0;
                case "--version":
                    _stdout.WriteLine(GetVersion());
                    return 0;
                case "--no-wait":
                    _noWait = true;
                    break;
                case "--pretty":
                    _pretty = true;
                    break;
                case "--url":
                    if (position >= args.Length)
                    {
                        return Usage("Missing value for option --url.");
                    }

                    _urlOption = args[position++];
                    break;
                case "--token":
                    if (position >= args.Length)
                    {
                        return Usage("Missing value for option --token.");
                    }

                    _tokenOption = args[position++];
                    break;
                case "--connection":
                case "--connection-file":
                    if (position >= args.Length)
                    {
                        return Usage("Missing value for option " + option + ".");
                    }

                    _connectionFileOption = args[position++];
                    break;
                default:
                    return Usage("Unknown option: " + option);
            }
        }

        var rest = args[position..];
        if (rest.Length == 0)
        {
            return Usage("A command is required.");
        }

        if (string.Equals(rest[0], "help", StringComparison.Ordinal))
        {
            WriteHelp(_stdout);
            return 0;
        }

        if (!TryParseCommand(rest, out var parsed, out var syntaxError))
        {
            return Usage(syntaxError);
        }

        try
        {
            var (url, token) = ResolveConnection();
            using var client = new DebugHttpClient(new Uri(url), token);
            return await ExecuteAsync(client, parsed!, cancellationToken).ConfigureAwait(false);
        }
        catch (CliException exception)
        {
            return Error(exception.Message);
        }
        catch (HttpRequestException exception)
        {
            return Error("Could not reach the host: " + exception.Message);
        }
        catch (UriFormatException exception)
        {
            return Error("Invalid host URL: " + exception.Message);
        }
        catch (TaskCanceledException exception)
        {
            return Error("Request timed out or was cancelled: " + exception.Message);
        }
        catch (OperationCanceledException exception)
        {
            return Error("Operation was cancelled: " + exception.Message);
        }
        catch (UnauthorizedAccessException exception)
        {
            return Error(exception.Message);
        }
        catch (ArgumentException exception)
        {
            return Error(exception.Message);
        }
        catch (Win32Exception exception)
        {
            return Error(exception.Message);
        }
        catch (IOException exception)
        {
            return Error(exception.Message);
        }
    }

    private async Task<int> ExecuteAsync(
        DebugHttpClient client,
        ParsedCommand command,
        CancellationToken cancellationToken
    )
    {
        DebugHttpResponse response;
        switch (command.Kind)
        {
            case CommandKind.Status:
                response = await client.GetStatusAsync(cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.Nodes:
                response = await client
                    .GetNodesAsync(command.KindFilter, command.PrefixFilter, command.EnabledOnly, cancellationToken)
                    .ConfigureAwait(false);
                break;
            case CommandKind.Node:
                response = await client.GetNodeAsync(command.NodeId!, cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.Snapshot:
                response = await client.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.CommandStatus:
                response = await client.GetCommandAsync(command.CommandId!, cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.CancelCommand:
                response = await client.CancelCommandAsync(command.CommandId!, cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.SendCommand:
                response = await client
                    .SendCommandAsync(
                        new SignalCommandRequestDto
                        {
                            NodeId = command.NodeId!,
                            Action = command.Action!,
                            Arguments = command.Arguments,
                            WaitForCompletion = !_noWait,
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                break;
            case CommandKind.Wait:
                response = await client
                    .WaitForNodeAsync(
                        new SignalWaitRequestDto
                        {
                            NodeId = command.NodeId!,
                            HasExpectedValue = command.HasExpectedValue,
                            ExpectedValue = command.ExpectedValue,
                            ExpectedEnabled = command.ExpectedEnabled,
                            TimeoutMs = command.TimeoutMs,
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                break;
            case CommandKind.RecordStart:
                response = await client
                    .StartRecordingAsync(command.RecordingId, cancellationToken)
                    .ConfigureAwait(false);
                break;
            case CommandKind.RecordStop:
                response = await client.StopRecordingAsync(cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.Recordings:
                response = await client.GetRecordingsAsync(cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.Replay:
                response = await client.ReplayAsync(command.RecordingId, cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.DebugSnapshot:
                response = await client
                    .GetDebugSnapshotAsync(command.SectionName, cancellationToken)
                    .ConfigureAwait(false);
                break;
            case CommandKind.DebugSections:
                response = await client.GetDebugSectionsAsync(cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.DebugSection:
                response = await client
                    .GetDebugSectionAsync(command.SectionName!, cancellationToken)
                    .ConfigureAwait(false);
                break;
            case CommandKind.DebugControls:
                response = await client.GetDebugControlsAsync(cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.DebugInvoke:
                response = await client
                    .InvokeDebugControlAsync(command.ControlId!, cancellationToken)
                    .ConfigureAwait(false);
                break;
            case CommandKind.DebugSet:
                response = await client
                    .SetDebugControlValueAsync(command.ControlId!, command.DebugValue, cancellationToken)
                    .ConfigureAwait(false);
                break;
            default:
                return Usage("Unsupported command.");
        }

        if (response.IsSuccessStatusCode)
        {
            _stdout.WriteLine(FormatOutput(response.Body));
            return 0;
        }

        var errorBody =
            response.Body.Length > 0
                ? response.Body
                : JsonSerializer.Serialize(
                    new DebugErrorResponseDto { Code = "HttpError", Error = "HTTP " + (int)response.StatusCode },
                    DebugHttpJson.Options
                );
        _stderr.WriteLine(FormatOutput(errorBody));
        return 1;
    }

    private string FormatOutput(string json)
    {
        if (!_pretty || string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(doc.RootElement, _prettyJsonOptions);
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static bool TryParseCommand(string[] rest, out ParsedCommand? command, out string error)
    {
        command = null;
        error = string.Empty;

        try
        {
            switch (rest[0])
            {
                case "status" when rest.Length == 1:
                    command = new ParsedCommand(CommandKind.Status);
                    return true;
                case "debug":
                    return TryParseDebugCommand(rest, out command, out error);
                case "nodes":
                    string? kindFilter = null;
                    string? prefixFilter = null;
                    var enabledOnly = false;
                    for (var i = 1; i < rest.Length; i++)
                    {
                        if (rest[i] == "--kind")
                        {
                            if (i + 1 >= rest.Length)
                            {
                                error = "Missing value for option --kind.";
                                return false;
                            }

                            kindFilter = rest[++i];
                        }
                        else if (rest[i] == "--prefix")
                        {
                            if (i + 1 >= rest.Length)
                            {
                                error = "Missing value for option --prefix.";
                                return false;
                            }

                            prefixFilter = rest[++i];
                        }
                        else if (rest[i] == "--enabled-only")
                        {
                            enabledOnly = true;
                        }
                        else
                        {
                            error = "Unknown nodes argument: " + rest[i];
                            return false;
                        }
                    }

                    command = new ParsedCommand(CommandKind.Nodes)
                    {
                        KindFilter = kindFilter,
                        PrefixFilter = prefixFilter,
                        EnabledOnly = enabledOnly,
                    };
                    return true;
                case "node" when rest.Length == 2:
                    command = new ParsedCommand(CommandKind.Node) { NodeId = rest[1] };
                    return true;
                case "snapshot" when rest.Length == 1:
                    command = new ParsedCommand(CommandKind.Snapshot);
                    return true;
                case "command" when rest.Length == 2:
                    command = new ParsedCommand(CommandKind.CommandStatus) { CommandId = rest[1] };
                    return true;
                case "cancel" when rest.Length == 2:
                    command = new ParsedCommand(CommandKind.CancelCommand) { CommandId = rest[1] };
                    return true;
                case "invoke" when rest.Length == 2:
                    command = new ParsedCommand(CommandKind.SendCommand)
                    {
                        NodeId = rest[1],
                        Action = SignalActions.Invoke,
                    };
                    return true;
                case "close" when rest.Length == 2:
                    command = new ParsedCommand(CommandKind.SendCommand)
                    {
                        NodeId = rest[1],
                        Action = SignalActions.Close,
                    };
                    return true;
                case "set" when rest.Length == 3:
                    command = new ParsedCommand(CommandKind.SendCommand)
                    {
                        NodeId = rest[1],
                        Action = SignalActions.SetValue,
                        Arguments = new Dictionary<string, SignalValue>(StringComparer.Ordinal)
                        {
                            [SignalActions.ValueArgument] = SignalValue.Parse(rest[2]),
                        },
                    };
                    return true;
                case "send" when rest.Length >= 3:
                    Dictionary<string, SignalValue>? args = null;
                    for (var i = 3; i < rest.Length; i++)
                    {
                        if (rest[i] == "--arg")
                        {
                            if (i + 1 >= rest.Length)
                            {
                                error = "Missing value for option --arg.";
                                return false;
                            }

                            var pair = rest[++i];
                            var eq = pair.IndexOf('=', StringComparison.Ordinal);
                            if (eq <= 0)
                            {
                                error = "Argument must be in key=value format: " + pair;
                                return false;
                            }

                            var key = pair.Substring(0, eq);
                            var rawValue = pair.Substring(eq + 1);
                            args ??= new Dictionary<string, SignalValue>(StringComparer.Ordinal);
                            args[key] = SignalValue.Parse(rawValue);
                        }
                        else
                        {
                            error = "Unknown send argument: " + rest[i];
                            return false;
                        }
                    }

                    command = new ParsedCommand(CommandKind.SendCommand)
                    {
                        NodeId = rest[1],
                        Action = rest[2],
                        Arguments = args,
                    };
                    return true;
                case "wait" when rest.Length >= 2:
                    var hasExpectedValue = false;
                    var expectedValue = SignalValue.Null;
                    bool? expectedEnabled = null;
                    var timeoutMs = 5000;

                    for (var i = 2; i < rest.Length; i++)
                    {
                        if (rest[i] == "--value")
                        {
                            if (i + 1 >= rest.Length)
                            {
                                error = "Missing value for option --value.";
                                return false;
                            }

                            hasExpectedValue = true;
                            expectedValue = SignalValue.Parse(rest[++i]);
                        }
                        else if (rest[i] == "--enabled")
                        {
                            if (i + 1 >= rest.Length)
                            {
                                error = "Missing value for option --enabled.";
                                return false;
                            }

                            var rawBool = rest[++i];
                            if (!bool.TryParse(rawBool, out var parsedBool))
                            {
                                error = "Invalid boolean for --enabled: " + rawBool;
                                return false;
                            }

                            expectedEnabled = parsedBool;
                        }
                        else if (rest[i] == "--timeout")
                        {
                            if (i + 1 >= rest.Length)
                            {
                                error = "Missing value for option --timeout.";
                                return false;
                            }

                            var rawTimeout = rest[++i];
                            if (
                                !int.TryParse(
                                    rawTimeout,
                                    NumberStyles.Integer,
                                    CultureInfo.InvariantCulture,
                                    out timeoutMs
                                )
                                || timeoutMs < 0
                            )
                            {
                                error = "Invalid non-negative integer for --timeout: " + rawTimeout;
                                return false;
                            }
                        }
                        else
                        {
                            error = "Unknown wait argument: " + rest[i];
                            return false;
                        }
                    }

                    command = new ParsedCommand(CommandKind.Wait)
                    {
                        NodeId = rest[1],
                        HasExpectedValue = hasExpectedValue,
                        ExpectedValue = expectedValue,
                        ExpectedEnabled = expectedEnabled,
                        TimeoutMs = timeoutMs,
                    };
                    return true;
                case "record" when rest.Length >= 2 && rest[1] == "start":
                    string? startRecordingId = null;
                    for (var i = 2; i < rest.Length; i++)
                    {
                        if (rest[i] == "--id")
                        {
                            if (i + 1 >= rest.Length)
                            {
                                error = "Missing value for option --id.";
                                return false;
                            }

                            startRecordingId = rest[++i];
                        }
                        else
                        {
                            error = "Unknown record start argument: " + rest[i];
                            return false;
                        }
                    }

                    command = new ParsedCommand(CommandKind.RecordStart) { RecordingId = startRecordingId };
                    return true;
                case "record" when rest.Length == 2 && rest[1] == "stop":
                    command = new ParsedCommand(CommandKind.RecordStop);
                    return true;
                case "recordings" when rest.Length == 1:
                    command = new ParsedCommand(CommandKind.Recordings);
                    return true;
                case "replay":
                    string? recordingId = null;
                    for (var i = 1; i < rest.Length; i++)
                    {
                        if (rest[i] == "--id")
                        {
                            if (i + 1 >= rest.Length)
                            {
                                error = "Missing value for option --id.";
                                return false;
                            }

                            recordingId = rest[++i];
                        }
                        else
                        {
                            error = "Unknown replay argument: " + rest[i];
                            return false;
                        }
                    }

                    command = new ParsedCommand(CommandKind.Replay) { RecordingId = recordingId };
                    return true;
                default:
                    error = "Unknown or malformed command: " + string.Join(" ", rest);
                    return false;
            }
        }
        catch (Exception exception) when (exception is ArgumentException || exception is FormatException)
        {
            command = null;
            error = exception.Message;
            return false;
        }
    }

    private (string Url, string Token) ResolveConnection()
    {
        var explicitUrl = string.IsNullOrWhiteSpace(_urlOption) ? null : _urlOption;
        var explicitToken = string.IsNullOrWhiteSpace(_tokenOption) ? null : _tokenOption;
        if (explicitUrl is not null && explicitToken is not null)
        {
            return (explicitUrl, explicitToken);
        }

        if (!string.IsNullOrWhiteSpace(_connectionFileOption))
        {
            return ReadConnectionFromFile(_connectionFileOption!, explicitUrl, explicitToken);
        }

        var envUrlRaw = Environment.GetEnvironmentVariable("UNITYKITS_DEBUG_URL");
        var envTokenRaw = Environment.GetEnvironmentVariable("UNITYKITS_DEBUG_TOKEN");
        var url = explicitUrl ?? (string.IsNullOrWhiteSpace(envUrlRaw) ? null : envUrlRaw);
        var token = explicitToken ?? (string.IsNullOrWhiteSpace(envTokenRaw) ? null : envTokenRaw);
        if (url is not null && token is not null)
        {
            return (url, token);
        }

        var envConnectionFile = Environment.GetEnvironmentVariable("UNITYKITS_DEBUG_CONNECTION_FILE");
        var path = !string.IsNullOrWhiteSpace(envConnectionFile)
            ? envConnectionFile
            : "./" + DebugConnectionFile.DefaultFileName;
        return ReadConnectionFromFile(path, url, token);
    }

    private static (string Url, string Token) ReadConnectionFromFile(
        string path,
        string? urlOverride,
        string? tokenOverride
    )
    {
        if (!File.Exists(path))
        {
            throw new CliException(
                "No connection file at " + path + ". Start a DebugHttpServer first, or pass --url and --token."
            );
        }

        DebugConnectionInfo info;
        try
        {
            info = DebugConnectionFile.Read(path);
        }
        catch (Exception exception)
            when (exception is IOException
                || exception is JsonException
                || exception is InvalidDataException
                || exception is UnauthorizedAccessException
            )
        {
            throw new CliException("Failed to read connection file at " + path + ": " + exception.Message);
        }

        if (info.ProcessId > 0 && !DebugConnectionFile.IsProcessAlive(info.ProcessId))
        {
            throw new CliException(
                "The connection file at " + path + " refers to a stopped process (PID " + info.ProcessId + ")."
            );
        }

        var url = urlOverride ?? (string.IsNullOrWhiteSpace(info.Url) ? null : info.Url);
        var token = tokenOverride ?? (string.IsNullOrWhiteSpace(info.Token) ? null : info.Token);
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token))
        {
            throw new CliException("The connection file at " + path + " lacks a url or token.");
        }

        if (
            urlOverride is null
            && (
                !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || !uri.IsLoopback
                || !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            throw new CliException(
                "The connection file at " + path + " specifies a non-loopback or non-HTTP URL: " + url
            );
        }

        return (url, token);
    }

    private static string GetVersion()
    {
        var infoVersion = typeof(DebugCli)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
            ?? "0.0.0";
        var plusIndex = infoVersion.IndexOf('+', StringComparison.Ordinal);
        return plusIndex >= 0 ? infoVersion.Substring(0, plusIndex) : infoVersion;
    }

    private static void WriteHelp(TextWriter writer)
    {
        writer.WriteLine("Usage: unitykits-debug [options] <command>");
        writer.WriteLine();
        writer.WriteLine("Options:");
        writer.WriteLine("  --url <url>                 Host endpoint URL (or UNITYKITS_DEBUG_URL)");
        writer.WriteLine("  --token <token>             Bearer token (or UNITYKITS_DEBUG_TOKEN)");
        writer.WriteLine("  --connection-file <path>    Connection file path (default: ./unitykits-debug.json)");
        writer.WriteLine("  --no-wait                   Do not wait for command completion");
        writer.WriteLine("  --pretty                    Pretty-print JSON output");
        writer.WriteLine("  -h, --help                  Show this help");
        writer.WriteLine("  --version                   Show CLI version");
        writer.WriteLine();
        writer.WriteLine("Commands:");
        writer.WriteLine("  status                      Show host status");
        writer.WriteLine("  nodes [--kind <k>] [--prefix <p>] [--enabled-only]  List registered nodes");
        writer.WriteLine("  node <id>                   Show a single node");
        writer.WriteLine("  snapshot                    Capture full state snapshot");
        writer.WriteLine("  invoke <id>                 Invoke a node");
        writer.WriteLine("  set <id> <value>            Set a node's value");
        writer.WriteLine("  close <id>                  Close a node");
        writer.WriteLine("  send <id> <action> [--arg k=v ...]  Send a custom action");
        writer.WriteLine("  command <command-id>        Query command status");
        writer.WriteLine("  cancel <command-id>         Cancel a pending command");
        writer.WriteLine("  wait <node-id> [--value <v>] [--enabled <bool>] [--timeout <ms>]  Wait for node state");
        writer.WriteLine("  record start [--id <id>]    Start recording commands");
        writer.WriteLine("  record stop                 Stop recording and save");
        writer.WriteLine("  recordings                  List saved recordings");
        writer.WriteLine("  replay [--id <id>]          Replay a recording and compare state");
        writer.WriteLine("  debug snapshot [--section <name>]  Capture DebugHub snapshot");
        writer.WriteLine("  debug sections              List registered DebugHub sections");
        writer.WriteLine("  debug section <name>        Capture a single DebugHub section");
        writer.WriteLine("  debug controls              List registered DebugHub controls");
        writer.WriteLine("  debug invoke <id>           Invoke a DebugHub control");
        writer.WriteLine("  debug set <id> <value>      Set a DebugHub control value");
    }

    private static bool TryParseDebugCommand(string[] rest, out ParsedCommand? command, out string error)
    {
        command = null;
        error = string.Empty;
        if (rest.Length < 2)
        {
            error = "Missing debug subcommand. Expected: snapshot, sections, section, controls, invoke, or set.";
            return false;
        }

        switch (rest[1])
        {
            case "snapshot":
                string? section = null;
                for (var i = 2; i < rest.Length; i++)
                {
                    if (rest[i] == "--section")
                    {
                        if (i + 1 >= rest.Length)
                        {
                            error = "Missing value for option --section.";
                            return false;
                        }

                        section = rest[++i];
                    }
                    else
                    {
                        error = "Unknown option for debug snapshot: " + rest[i];
                        return false;
                    }
                }

                command = new ParsedCommand(CommandKind.DebugSnapshot) { SectionName = section };
                return true;
            case "sections" when rest.Length == 2:
                command = new ParsedCommand(CommandKind.DebugSections);
                return true;
            case "section" when rest.Length == 3:
                command = new ParsedCommand(CommandKind.DebugSection) { SectionName = rest[2] };
                return true;
            case "controls" when rest.Length == 2:
                command = new ParsedCommand(CommandKind.DebugControls);
                return true;
            case "invoke" when rest.Length == 3:
                command = new ParsedCommand(CommandKind.DebugInvoke) { ControlId = rest[2] };
                return true;
            case "set" when rest.Length == 4:
                command = new ParsedCommand(CommandKind.DebugSet)
                {
                    ControlId = rest[2],
                    DebugValue = ParseJsonOrString(rest[3]),
                };
                return true;
            default:
                error = "Invalid debug command arguments.";
                return false;
        }
    }

    private static JsonElement ParseJsonOrString(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(raw));
            return doc.RootElement.Clone();
        }
    }

    private int Usage(string message)
    {
        _stderr.WriteLine(
            JsonSerializer.Serialize(
                new DebugErrorResponseDto { Code = "Usage", Error = message },
                DebugHttpJson.Options
            )
        );
        WriteHelp(_stderr);
        return 2;
    }

    private int Error(string message)
    {
        _stderr.WriteLine(
            JsonSerializer.Serialize(
                new DebugErrorResponseDto { Code = "Error", Error = message },
                DebugHttpJson.Options
            )
        );
        return 1;
    }

    private enum CommandKind
    {
        Status,
        Nodes,
        Node,
        Snapshot,
        CommandStatus,
        CancelCommand,
        SendCommand,
        Wait,
        RecordStart,
        RecordStop,
        Recordings,
        Replay,
        DebugSnapshot,
        DebugSections,
        DebugSection,
        DebugControls,
        DebugInvoke,
        DebugSet,
    }

    private sealed class ParsedCommand
    {
        internal ParsedCommand(CommandKind kind) => Kind = kind;

        internal CommandKind Kind { get; }
        internal string? NodeId { get; set; }
        internal string? Action { get; set; }
        internal string? CommandId { get; set; }
        internal string? RecordingId { get; set; }
        internal Dictionary<string, SignalValue>? Arguments { get; set; }
        internal string? KindFilter { get; set; }
        internal string? PrefixFilter { get; set; }
        internal bool EnabledOnly { get; set; }
        internal bool HasExpectedValue { get; set; }
        internal SignalValue ExpectedValue { get; set; }
        internal bool? ExpectedEnabled { get; set; }
        internal int TimeoutMs { get; set; } = 5000;
        internal string? SectionName { get; set; }
        internal string? ControlId { get; set; }
        internal JsonElement DebugValue { get; set; }
    }

    private sealed class CliException : Exception
    {
        internal CliException(string message)
            : base(message) { }
    }
}
