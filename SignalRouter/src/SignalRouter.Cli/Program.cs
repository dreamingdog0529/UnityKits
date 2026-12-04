using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using UnityKits.SignalRouter.Http;

var cli = new SignalRouterCli(Console.Out, Console.Error);
return await cli.RunAsync(args);

internal sealed class SignalRouterCli
{
    private const string InvokeCapability = "ui.invoke";
    private const string SetValueCapability = "ui.set-value";
    private const string CloseCapability = "ui.close";

    private readonly TextWriter _stdout;
    private readonly TextWriter _stderr;
    private string? _urlOption;
    private string? _tokenOption;
    private string? _connectionFileOption;

    internal SignalRouterCli(TextWriter stdout, TextWriter stderr)
    {
        _stdout = stdout;
        _stderr = stderr;
    }

    public async Task<int> RunAsync(string[] args)
    {
        var position = 0;
        while (position < args.Length && args[position].StartsWith("--", StringComparison.Ordinal))
        {
            var option = args[position++];
            if (position >= args.Length)
            {
                return Usage("Missing value for option " + option + ".");
            }

            var value = args[position++];
            switch (option)
            {
                case "--url":
                    _urlOption = value;
                    break;
                case "--token":
                    _tokenOption = value;
                    break;
                case "--connection":
                case "--connection-file":
                    _connectionFileOption = value;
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

        if (!IsValidCommandSyntax(rest, out var syntaxError))
        {
            return Usage(syntaxError);
        }

        try
        {
            var connection = ResolveConnection();
            using var client = new HttpClient { BaseAddress = new Uri(connection.Url) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", connection.Token);
            return await DispatchAsync(client, rest);
        }
        catch (CliException exception)
        {
            return Error(exception.Message);
        }
        catch (HttpRequestException exception)
        {
            return Error("Could not reach the host: " + exception.Message);
        }
    }

    private static bool IsValidCommandSyntax(string[] rest, out string error)
    {
        error = string.Empty;
        switch (rest[0])
        {
            case "nodes" when rest.Length == 1:
            case "node" when rest.Length == 2:
            case "request" when rest.Length == 2:
            case "invoke" when rest.Length == 2:
            case "close" when rest.Length == 2:
            case "set" when rest.Length == 3:
            case "record" when rest.Length == 2 && (rest[1] == "start" || rest[1] == "stop"):
                return true;
            case "record" when rest.Length == 4 && rest[1] == "start" && rest[2] == "--scope":
                return true;
            case "replay":
                for (var i = 1; i < rest.Length; i++)
                {
                    if (rest[i] == "--recording" && i + 1 < rest.Length)
                    {
                        i++;
                    }
                    else
                    {
                        error = "Unknown replay argument: " + rest[i];
                        return false;
                    }
                }

                return true;
            default:
                error = "Unknown or malformed command: " + string.Join(" ", rest);
                return false;
        }
    }

    private async Task<int> DispatchAsync(HttpClient client, string[] rest)
    {
        switch (rest[0])
        {
            case "nodes":
                return await SendAsync(client, HttpMethod.Get, SignalRouterHttpRoutes.Nodes, null);
            case "node":
                return await SendAsync(client, HttpMethod.Get, SignalRouterHttpRoutes.NodeById(rest[1]), null);
            case "request":
                return await SendAsync(client, HttpMethod.Get, SignalRouterHttpRoutes.OperationById(rest[1]), null);
            case "invoke":
                return await SendJsonAsync(client, HttpMethod.Post, SignalRouterHttpRoutes.Invocations, new InvocationRequestDto { NodeId = rest[1], CapabilityId = InvokeCapability });
            case "close":
                return await SendJsonAsync(client, HttpMethod.Post, SignalRouterHttpRoutes.Invocations, new InvocationRequestDto { NodeId = rest[1], CapabilityId = CloseCapability });
            case "set":
                return await SendJsonAsync(
                    client,
                    HttpMethod.Post,
                    SignalRouterHttpRoutes.Invocations,
                    new InvocationRequestDto
                    {
                        NodeId = rest[1],
                        CapabilityId = SetValueCapability,
                        Arguments = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["value"] = ParseValueElement(rest[2]) },
                    }
                );
            case "record" when rest[1] == "start":
                var scope = rest.Length == 4 ? rest[3] : null;
                return await SendJsonAsync(client, HttpMethod.Post, SignalRouterHttpRoutes.RecordingStart, new RecordingStartRequestDto { Scope = scope });
            case "record" when rest[1] == "stop":
                return await SendAsync(client, HttpMethod.Post, SignalRouterHttpRoutes.RecordingStop, "{}");
            case "replay":
                string? recording = null;
                for (var i = 1; i < rest.Length; i++)
                {
                    if (rest[i] == "--recording" && i + 1 < rest.Length)
                    {
                        recording = rest[++i];
                    }
                }

                return await SendJsonAsync(client, HttpMethod.Post, SignalRouterHttpRoutes.Replay, new ReplayRequestDto { Recording = recording });
            default:
                return Usage("Unknown or malformed command: " + string.Join(" ", rest));
        }
    }

    private Task<int> SendJsonAsync<T>(HttpClient client, HttpMethod method, string path, T payload)
    {
        var json = JsonSerializer.Serialize(payload, SignalRouterWireJson.Options);
        return SendAsync(client, method, path, json);
    }

    private async Task<int> SendAsync(HttpClient client, HttpMethod method, string path, string? json)
    {
        using var request = new HttpRequestMessage(method, path);
        if (json != null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (response.IsSuccessStatusCode)
        {
            _stdout.WriteLine(body);
            return 0;
        }

        _stderr.WriteLine(body.Length > 0 ? body : JsonSerializer.Serialize(new ErrorResponseDto { Code = "HttpError", Error = "HTTP " + (int)response.StatusCode }, SignalRouterWireJson.Options));
        return 1;
    }

    private (string Url, string Token) ResolveConnection()
    {
        var url = _urlOption ?? Environment.GetEnvironmentVariable("SIGNALROUTER_URL");
        var token = _tokenOption ?? Environment.GetEnvironmentVariable("SIGNALROUTER_TOKEN");
        if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(token))
        {
            return (url, token);
        }

        var path = _connectionFileOption ?? Environment.GetEnvironmentVariable("SIGNALROUTER_CONNECTION_FILE") ?? "./" + HttpHostOptions.DefaultConnectionFilePath;
        if (!File.Exists(path))
        {
            throw new CliException("No connection file at " + path + ". Start an HTTP host first, or pass --url and --token.");
        }

        ConnectionFileData data;
        try
        {
            data = ConnectionFile.Read(path);
        }
        catch (Exception exception) when (exception is IOException || exception is JsonException || exception is InvalidDataException)
        {
            throw new CliException("Failed to read connection file at " + path + ": " + exception.Message);
        }

        if (data.ProcessId > 0 && !ConnectionFile.IsProcessAlive(data.ProcessId))
        {
            throw new CliException("The connection file at " + path + " refers to a stopped process (PID " + data.ProcessId + ").");
        }

        url ??= data.Url;
        token ??= data.Token;
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token))
        {
            throw new CliException("The connection file at " + path + " lacks a url or token.");
        }

        return (url, token);
    }

    private static JsonElement ParseValueElement(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(text));
            return document.RootElement.Clone();
        }
    }

    private int Usage(string message)
    {
        _stderr.WriteLine(JsonSerializer.Serialize(new ErrorResponseDto { Code = "Usage", Error = message }, SignalRouterWireJson.Options));
        _stderr.WriteLine("Usage: signalrouter [--url <url>] [--token <token>] [--connection-file <path>] <nodes | node <id> | invoke <id> | set <id> <value> | close <id> | request <id> | record start [--scope <scope>] | record stop | replay [--recording <id>]>");
        return 2;
    }

    private int Error(string message)
    {
        _stderr.WriteLine(JsonSerializer.Serialize(new ErrorResponseDto { Code = "Error", Error = message }, SignalRouterWireJson.Options));
        return 1;
    }

    private sealed class CliException : Exception
    {
        internal CliException(string message)
            : base(message) { }
    }
}
