using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Replay;

var cli = new Cli();
return await cli.RunAsync(args);

internal sealed class Cli
{
    private string _urlOption;
    private string _tokenOption;
    private string _connectionFileOption;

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

        if (rest[0] == "replay")
        {
            return ReplayOffline(rest);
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

    private async Task<int> DispatchAsync(HttpClient client, string[] rest)
    {
        switch (rest[0])
        {
            case "status" when rest.Length == 1:
                return await SendAsync(client, HttpMethod.Get, "/v1/status", null);
            case "nodes" when rest.Length == 1:
                return await SendAsync(client, HttpMethod.Get, "/v1/nodes", null);
            case "state" when rest.Length == 1:
                return await SendAsync(client, HttpMethod.Get, "/v1/state", null);
            case "state" when rest.Length == 2:
                return await SendAsync(client, HttpMethod.Get, "/v1/state/" + Uri.EscapeDataString(rest[1]), null);
            case "invoke":
                return await InvokeAsync(client, rest);
            case "operation" when rest.Length == 2:
                return await SendAsync(client, HttpMethod.Get, "/v1/operations/" + Uri.EscapeDataString(rest[1]), null);
            case "operations":
                return await OperationsAsync(client, rest);
            case "record" when rest.Length == 2 && rest[1] == "stop":
                return await SendAsync(client, HttpMethod.Post, "/v1/recordings/stop", "{}");
            case "record":
                return await RecordStartAsync(client, rest);
            default:
                return Usage("Unknown or malformed command: " + string.Join(" ", rest));
        }
    }

    private async Task<int> InvokeAsync(HttpClient client, string[] rest)
    {
        if (rest.Length < 2)
        {
            return Usage("invoke requires a node id.");
        }

        var nodeId = rest[1];
        var capability = "invoke";
        var waitForCompletion = true;
        var arguments = new StringBuilder();
        var position = 2;
        if (position < rest.Length && !rest[position].StartsWith("--", StringComparison.Ordinal))
        {
            capability = rest[position++];
        }

        while (position < rest.Length)
        {
            if (rest[position] == "--no-wait")
            {
                waitForCompletion = false;
                position++;
            }
            else if (rest[position] == "--arg" && position + 1 < rest.Length)
            {
                var pair = rest[position + 1];
                var separator = pair.IndexOf('=');
                if (separator <= 0)
                {
                    return Usage("--arg expects name=value, got: " + pair);
                }

                if (arguments.Length > 0)
                {
                    arguments.Append(',');
                }

                arguments.Append(Quote(pair.Substring(0, separator)));
                arguments.Append(':');
                arguments.Append(ValueLiteral(pair.Substring(separator + 1)));
                position += 2;
            }
            else
            {
                return Usage("Unknown invoke argument: " + rest[position]);
            }
        }

        var body = "{\"nodeId\":" + Quote(nodeId) + ",\"capability\":" + Quote(capability) + ",\"waitForCompletion\":" + (waitForCompletion ? "true" : "false") + ",\"arguments\":{" + arguments + "}}";
        return await SendAsync(client, HttpMethod.Post, "/v1/invocations", body);
    }

    private async Task<int> OperationsAsync(HttpClient client, string[] rest)
    {
        var path = "/v1/operations";
        for (var i = 1; i < rest.Length; i++)
        {
            if (rest[i] == "--limit" && i + 1 < rest.Length)
            {
                path += "?limit=" + Uri.EscapeDataString(rest[++i]);
            }
            else
            {
                return Usage("Unknown operations argument: " + rest[i]);
            }
        }

        return await SendAsync(client, HttpMethod.Get, path, null);
    }

    private async Task<int> RecordStartAsync(HttpClient client, string[] rest)
    {
        if (rest.Length < 2 || rest[1] != "start")
        {
            return Usage("Unknown or malformed command: " + string.Join(" ", rest));
        }

        var body = "{}";
        for (var i = 2; i < rest.Length; i++)
        {
            if (rest[i] == "--path" && i + 1 < rest.Length)
            {
                body = "{\"path\":" + Quote(rest[++i]) + "}";
            }
            else
            {
                return Usage("Unknown record start argument: " + rest[i]);
            }
        }

        return await SendAsync(client, HttpMethod.Post, "/v1/recordings/start", body);
    }

    private int ReplayOffline(string[] rest)
    {
        string file = null;
        var allowIncomplete = false;
        for (var i = 1; i < rest.Length; i++)
        {
            if (rest[i] == "--allow-incomplete")
            {
                allowIncomplete = true;
            }
            else if (file == null && !rest[i].StartsWith("--", StringComparison.Ordinal))
            {
                file = rest[i];
            }
            else
            {
                return Usage("Unknown replay argument: " + rest[i]);
            }
        }

        if (file == null)
        {
            return Usage("replay requires a recording file.");
        }

        if (!File.Exists(file))
        {
            return Error("Recording file not found: " + file);
        }

        try
        {
            var configure = ReadHeaderConfiguration(file, out var formatVersion);
            if (configure == null)
            {
                Console.WriteLine("{\"verdict\":\"IncompatibleFormat\",\"formatVersion\":" + formatVersion + "}");
                return 1;
            }

            var runner = new ReplayRunner(new ReplayOptions { AllowIncompleteRecording = allowIncomplete });
            var result = runner.Run(file, () =>
            {
                var builder = SignalKernel.CreateBuilder();
                configure(builder);
                return builder.Build();
            });
            Console.WriteLine(ReplaySummaryJson(result));
            return result.IsMatch ? 0 : 1;
        }
        catch (CliException exception)
        {
            return Error(exception.Message);
        }
        catch (Exception exception) when (exception is IOException || exception is InvalidOperationException || exception is FormatException)
        {
            return Error("Could not replay the recording: " + exception.Message);
        }
    }

    private static Action<SignalKernelBuilder> ReadHeaderConfiguration(string file, out long formatVersion)
    {
        string headerLine;
        using (var reader = new StreamReader(file))
        {
            headerLine = reader.ReadLine();
        }

        if (headerLine == null)
        {
            throw new CliException("The recording is empty.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(headerLine);
        }
        catch (JsonException exception)
        {
            throw new CliException("The recording header is not valid JSON: " + exception.Message);
        }

        using (document)
        {
            var root = document.RootElement;
            formatVersion = root.TryGetProperty("formatVersion", out var versionElement) ? versionElement.GetInt64() : 0;
            if (formatVersion != 2)
            {
                return null;
            }

            var nodes = new System.Collections.Generic.List<(string NodeId, string[] Capabilities)>();
            if (root.TryGetProperty("nodes", out var nodesElement))
            {
                foreach (var nodeElement in nodesElement.EnumerateArray())
                {
                    var capabilities = new System.Collections.Generic.List<string>();
                    foreach (var capabilityElement in nodeElement.GetProperty("capabilities").EnumerateArray())
                    {
                        capabilities.Add(capabilityElement.GetString());
                    }

                    nodes.Add((nodeElement.GetProperty("nodeId").GetString(), capabilities.ToArray()));
                }
            }

            var documents = new System.Collections.Generic.List<(string DocumentId, (string Name, string Kind, bool Required)[] Fields)>();
            if (root.TryGetProperty("documents", out var documentsElement))
            {
                foreach (var documentProperty in documentsElement.EnumerateObject())
                {
                    var fields = new System.Collections.Generic.List<(string, string, bool)>();
                    foreach (var fieldElement in documentProperty.Value.EnumerateArray())
                    {
                        fields.Add((fieldElement.GetProperty("name").GetString(), fieldElement.GetProperty("kind").GetString(), fieldElement.GetProperty("required").GetBoolean()));
                    }

                    documents.Add((documentProperty.Name, fields.ToArray()));
                }
            }

            return builder =>
            {
                foreach (var (nodeId, capabilities) in nodes)
                {
                    builder.AddNode(nodeId, node =>
                    {
                        foreach (var capability in capabilities)
                        {
                            node.AddCapability(capability);
                        }
                    });
                }

                foreach (var (documentId, fields) in documents)
                {
                    builder.AddStateDocument(documentId, doc =>
                    {
                        foreach (var (name, kind, required) in fields)
                        {
                            switch (kind)
                            {
                                case "Boolean":
                                    doc.AddBoolean(name, required);
                                    break;
                                case "Int32":
                                    doc.AddInt32(name, required);
                                    break;
                                case "Int64":
                                    doc.AddInt64(name, required);
                                    break;
                                case "Double":
                                    doc.AddDouble(name, required);
                                    break;
                                case "String":
                                    doc.AddString(name, required);
                                    break;
                                default:
                                    throw new CliException("Unknown state field kind in the recording header: " + kind);
                            }
                        }
                    });
                }
            };
        }
    }

    private static string ReplaySummaryJson(ReplayResult result)
    {
        var builder = new StringBuilder();
        builder.Append("{\"verdict\":").Append(Quote(result.Verdict.ToString()));
        builder.Append(",\"comparedEntries\":").Append(result.ComparedEntries);
        if (result.RecordingHash.HasValue)
        {
            builder.Append(",\"recordingHash\":").Append(Quote(result.RecordingHash.Value.ToString()));
        }

        if (result.FirstMismatch != null)
        {
            var mismatch = result.FirstMismatch;
            builder.Append(",\"firstMismatch\":{\"kind\":").Append(Quote(mismatch.Kind.ToString()));
            builder.Append(",\"entrySequence\":").Append(mismatch.EntrySequence);
            builder.Append(",\"tick\":").Append(mismatch.Tick);
            builder.Append(",\"expected\":").Append(Quote(mismatch.ExpectedSummary));
            builder.Append(",\"actual\":").Append(Quote(mismatch.ActualSummary));
            builder.Append(",\"fieldDiffs\":[");
            var first = true;
            foreach (var diff in mismatch.FieldDiffs)
            {
                if (!first)
                {
                    builder.Append(',');
                }

                first = false;
                builder.Append("{\"field\":").Append(Quote(diff.FieldPath)).Append(",\"expected\":").Append(Quote(diff.Expected)).Append(",\"actual\":").Append(Quote(diff.Actual)).Append('}');
            }

            builder.Append("]}");
        }

        builder.Append('}');
        return builder.ToString();
    }

    private static async Task<int> SendAsync(HttpClient client, HttpMethod method, string path, string json)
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
            Console.WriteLine(body);
            return 0;
        }

        Console.Error.WriteLine(body.Length > 0 ? body : "{\"error\":\"HTTP " + (int)response.StatusCode + "\"}");
        return 1;
    }

    private (string Url, string Token) ResolveConnection()
    {
        var url = _urlOption ?? Environment.GetEnvironmentVariable("SIGNALROUTER_URL");
        var token = _tokenOption ?? Environment.GetEnvironmentVariable("SIGNALROUTER_TOKEN");
        if (url != null && token != null)
        {
            return (url, token);
        }

        var path = _connectionFileOption ?? Environment.GetEnvironmentVariable("SIGNALROUTER_CONNECTION_FILE") ?? FindConnectionFile();
        if (path == null || !File.Exists(path))
        {
            throw new CliException("No connection file found. Start a SignalRouter host first, or pass --url and --token.");
        }

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        if (root.TryGetProperty("pid", out var pidElement) && pidElement.TryGetInt32(out var pid))
        {
            try
            {
                using var process = Process.GetProcessById(pid);
            }
            catch (ArgumentException)
            {
                throw new CliException("The connection file at " + path + " is stale: process " + pid + " is not running. Restart the host.");
            }
        }

        if (token == null && root.TryGetProperty("token", out var tokenElement))
        {
            token = tokenElement.GetString();
        }

        if (url == null)
        {
            if (root.TryGetProperty("baseUrl", out var baseUrlElement))
            {
                url = baseUrlElement.GetString();
            }
            else if (root.TryGetProperty("url", out var urlElement))
            {
                url = urlElement.GetString();
            }
            else if (root.TryGetProperty("port", out var portElement))
            {
                url = "http://127.0.0.1:" + portElement.GetInt32();
            }
        }

        if (url == null || token == null)
        {
            throw new CliException("The connection file at " + path + " lacks a baseUrl/url or a token.");
        }

        return (url, token);
    }

    private static string FindConnectionFile()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory != null)
        {
            var candidate = Path.Combine(directory.FullName, ".signalrouter", "connection.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        var legacy = Path.Combine(Directory.GetCurrentDirectory(), "signalrouter.json");
        return File.Exists(legacy) ? legacy : null;
    }

    private static string ValueLiteral(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return text;
        }
        catch (JsonException)
        {
            return Quote(text);
        }
    }

    private static string Quote(string value) => JsonSerializer.Serialize(value);

    private static int Usage(string message)
    {
        Console.Error.WriteLine("{\"error\":" + Quote(message) + "}");
        Console.Error.WriteLine("Usage: signalrouter [--url <url>] [--token <token>] [--connection-file <path>] " + "<status | nodes | state [documentId] | invoke <nodeId> [capability] [--arg name=value ...] [--no-wait] | " + "operation <id> | operations [--limit <n>] | record start [--path <file>] | record stop | replay <file> [--allow-incomplete]>");
        return 2;
    }

    private static int Error(string message)
    {
        Console.Error.WriteLine("{\"error\":" + Quote(message) + "}");
        return 1;
    }

    private sealed class CliException : Exception
    {
        internal CliException(string message)
            : base(message) { }
    }
}
