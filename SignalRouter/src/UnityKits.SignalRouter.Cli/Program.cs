using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Http;

var cli = new SignalRouterCli(Console.Out, Console.Error);
return await cli.RunAsync(args);

internal sealed class SignalRouterCli
{
    private readonly TextWriter _stdout;
    private readonly TextWriter _stderr;
    private string? _urlOption;
    private string? _tokenOption;
    private string? _connectionFileOption;
    private bool _noWait;

    internal SignalRouterCli(TextWriter stdout, TextWriter stderr)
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
            using var client = new SignalHttpClient(new Uri(url), token);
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
    }

    private async Task<int> ExecuteAsync(SignalHttpClient client, ParsedCommand command, CancellationToken cancellationToken)
    {
        SignalHttpResponse response;
        switch (command.Kind)
        {
            case CommandKind.Status:
                response = await client.GetStatusAsync(cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.Nodes:
                response = await client.GetNodesAsync(cancellationToken).ConfigureAwait(false);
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
            case CommandKind.RecordStart:
                response = await client.StartRecordingAsync(command.RecordingId, cancellationToken).ConfigureAwait(false);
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
            default:
                return Usage("Unsupported command.");
        }

        if (response.IsSuccessStatusCode)
        {
            _stdout.WriteLine(response.Body);
            return 0;
        }

        _stderr.WriteLine(response.Body.Length > 0 ? response.Body : JsonSerializer.Serialize(new SignalErrorResponseDto { Code = "HttpError", Error = "HTTP " + (int)response.StatusCode }, SignalHttpJson.Options));
        return 1;
    }

    private static bool TryParseCommand(string[] rest, out ParsedCommand? command, out string error)
    {
        command = null;
        error = string.Empty;

        switch (rest[0])
        {
            case "status" when rest.Length == 1:
                command = new ParsedCommand(CommandKind.Status);
                return true;
            case "nodes" when rest.Length == 1:
                command = new ParsedCommand(CommandKind.Nodes);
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
            case "invoke" when rest.Length == 2:
                command = new ParsedCommand(CommandKind.SendCommand) { NodeId = rest[1], Action = SignalActions.Invoke };
                return true;
            case "close" when rest.Length == 2:
                command = new ParsedCommand(CommandKind.SendCommand) { NodeId = rest[1], Action = SignalActions.Close };
                return true;
            case "set" when rest.Length == 3:
                command = new ParsedCommand(CommandKind.SendCommand)
                {
                    NodeId = rest[1],
                    Action = SignalActions.SetValue,
                    Arguments = new Dictionary<string, SignalValue>(StringComparer.Ordinal) { [SignalActions.ValueArgument] = SignalValue.Parse(rest[2]) },
                };
                return true;
            case "send" when rest.Length >= 3:
                Dictionary<string, SignalValue>? args = null;
                for (var i = 3; i < rest.Length; i++)
                {
                    if (rest[i] == "--arg" && i + 1 < rest.Length)
                    {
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
            case "record" when rest.Length == 2 && rest[1] == "start":
                command = new ParsedCommand(CommandKind.RecordStart);
                return true;
            case "record" when rest.Length == 4 && rest[1] == "start" && rest[2] == "--id":
                command = new ParsedCommand(CommandKind.RecordStart) { RecordingId = rest[3] };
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
                    if (rest[i] == "--id" && i + 1 < rest.Length)
                    {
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

    private (string Url, string Token) ResolveConnection()
    {
        var url = _urlOption ?? Environment.GetEnvironmentVariable("SIGNALROUTER_URL");
        var token = _tokenOption ?? Environment.GetEnvironmentVariable("SIGNALROUTER_TOKEN");
        if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(token))
        {
            return (url, token);
        }

        var path = _connectionFileOption ?? Environment.GetEnvironmentVariable("SIGNALROUTER_CONNECTION_FILE") ?? "./" + SignalConnectionFile.DefaultFileName;
        if (!File.Exists(path))
        {
            throw new CliException("No connection file at " + path + ". Start a SignalHttpServer first, or pass --url and --token.");
        }

        SignalConnectionInfo info;
        try
        {
            info = SignalConnectionFile.Read(path);
        }
        catch (Exception exception) when (exception is IOException || exception is JsonException || exception is InvalidDataException)
        {
            throw new CliException("Failed to read connection file at " + path + ": " + exception.Message);
        }

        if (info.ProcessId > 0 && !SignalConnectionFile.IsProcessAlive(info.ProcessId))
        {
            throw new CliException("The connection file at " + path + " refers to a stopped process (PID " + info.ProcessId + ").");
        }

        url ??= info.Url;
        token ??= info.Token;
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token))
        {
            throw new CliException("The connection file at " + path + " lacks a url or token.");
        }

        return (url, token);
    }

    private static string GetVersion()
    {
        var infoVersion = typeof(SignalRouterCli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var plusIndex = infoVersion.IndexOf('+', StringComparison.Ordinal);
        return plusIndex >= 0 ? infoVersion.Substring(0, plusIndex) : infoVersion;
    }

    private static void WriteHelp(TextWriter writer)
    {
        writer.WriteLine("Usage: signalrouter [options] <command>");
        writer.WriteLine();
        writer.WriteLine("Options:");
        writer.WriteLine("  --url <url>                 Host endpoint URL (or SIGNALROUTER_URL)");
        writer.WriteLine("  --token <token>             Bearer token (or SIGNALROUTER_TOKEN)");
        writer.WriteLine("  --connection-file <path>    Connection file path (default: ./signalrouter.json)");
        writer.WriteLine("  --no-wait                   Do not wait for command completion");
        writer.WriteLine("  -h, --help                  Show this help");
        writer.WriteLine("  --version                   Show CLI version");
        writer.WriteLine();
        writer.WriteLine("Commands:");
        writer.WriteLine("  status                      Show host status");
        writer.WriteLine("  nodes                       List registered nodes");
        writer.WriteLine("  node <id>                   Show a single node");
        writer.WriteLine("  snapshot                    Capture full state snapshot");
        writer.WriteLine("  invoke <id>                 Invoke a node");
        writer.WriteLine("  set <id> <value>            Set a node's value");
        writer.WriteLine("  close <id>                  Close a node");
        writer.WriteLine("  send <id> <action> [--arg k=v ...]  Send a custom action");
        writer.WriteLine("  command <command-id>        Query command status");
        writer.WriteLine("  record start [--id <id>]    Start recording commands");
        writer.WriteLine("  record stop                 Stop recording and save");
        writer.WriteLine("  recordings                  List saved recordings");
        writer.WriteLine("  replay [--id <id>]          Replay a recording and compare state");
    }

    private int Usage(string message)
    {
        _stderr.WriteLine(JsonSerializer.Serialize(new SignalErrorResponseDto { Code = "Usage", Error = message }, SignalHttpJson.Options));
        WriteHelp(_stderr);
        return 2;
    }

    private int Error(string message)
    {
        _stderr.WriteLine(JsonSerializer.Serialize(new SignalErrorResponseDto { Code = "Error", Error = message }, SignalHttpJson.Options));
        return 1;
    }

    private enum CommandKind
    {
        Status,
        Nodes,
        Node,
        Snapshot,
        CommandStatus,
        SendCommand,
        RecordStart,
        RecordStop,
        Recordings,
        Replay,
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
    }

    private sealed class CliException : Exception
    {
        internal CliException(string message)
            : base(message) { }
    }
}
