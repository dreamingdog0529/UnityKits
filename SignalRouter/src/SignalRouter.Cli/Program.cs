using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

// ゲートウェイのコマンドラインのお供です。形はあえてシナリオ形式にして
// あります。1回の起動で、動いているゲートウェイ1つに対してちょうど1つの
// コマンドだけを実行します。引数はリテラルのみで、スクリプトはなし、
// 起動をまたぐ状態も接続ファイル以外は持ちません。終了コードは、0が成功、
// 1がゲートウェイまたは通信がエラーを返したとき、2が使い方の誤りです。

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

        try
        {
            var connection = ResolveConnection();
            using var client = new HttpClient { BaseAddress = new Uri(connection.Url) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                connection.Token
            );
            return await DispatchAsync(client, rest);
        }
        catch (CliException exception)
        {
            return Error(exception.Message);
        }
        catch (HttpRequestException exception)
        {
            return Error("Could not reach the gateway: " + exception.Message);
        }
    }

    private async Task<int> DispatchAsync(HttpClient client, string[] rest)
    {
        switch (rest[0])
        {
            case "nodes" when rest.Length == 1:
                return await SendAsync(client, HttpMethod.Get, "/nodes", null);
            case "node" when rest.Length == 2:
                return await SendAsync(
                    client,
                    HttpMethod.Get,
                    "/node?id=" + Uri.EscapeDataString(rest[1]),
                    null
                );
            case "request" when rest.Length == 2:
                return await SendAsync(
                    client,
                    HttpMethod.Get,
                    "/request?id=" + Uri.EscapeDataString(rest[1]),
                    null
                );
            case "invoke" when rest.Length == 2:
                return await SendAsync(
                    client,
                    HttpMethod.Post,
                    "/invoke",
                    "{\"id\":" + Quote(rest[1]) + "}"
                );
            case "close" when rest.Length == 2:
                return await SendAsync(
                    client,
                    HttpMethod.Post,
                    "/close",
                    "{\"id\":" + Quote(rest[1]) + "}"
                );
            case "set" when rest.Length == 3:
                return await SendAsync(
                    client,
                    HttpMethod.Post,
                    "/set",
                    "{\"id\":" + Quote(rest[1]) + ",\"value\":" + ValueLiteral(rest[2]) + "}"
                );
            case "record" when rest.Length == 2 && rest[1] == "start":
                return await SendAsync(client, HttpMethod.Post, "/record/start", "{}");
            case "record" when rest.Length == 2 && rest[1] == "stop":
                return await SendAsync(client, HttpMethod.Post, "/record/stop", "{}");
            case "replay":
                return await ReplayAsync(client, rest);
            default:
                return Usage("Unknown or malformed command: " + string.Join(" ", rest));
        }
    }

    private async Task<int> ReplayAsync(HttpClient client, string[] rest)
    {
        string recording = null;
        for (var i = 1; i < rest.Length; i++)
        {
            if (rest[i] == "--recording" && i + 1 < rest.Length)
            {
                recording = rest[++i];
            }
            else
            {
                return Usage("Unknown replay argument: " + rest[i]);
            }
        }

        var body = recording == null ? "{}" : "{\"recording\":" + Quote(recording) + "}";
        return await SendAsync(client, HttpMethod.Post, "/replay", body);
    }

    private static async Task<int> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string json
    )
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

        Console.Error.WriteLine(
            body.Length > 0 ? body : "{\"error\":\"HTTP " + (int)response.StatusCode + "\"}"
        );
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

        var path = _connectionFileOption
            ?? Environment.GetEnvironmentVariable("SIGNALROUTER_CONNECTION_FILE")
            ?? "./signalrouter.json";
        if (!File.Exists(path))
        {
            throw new CliException(
                "No connection file at "
                    + path
                    + ". Start a gateway host first, or pass --url and --token."
            );
        }

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        if (token == null && root.TryGetProperty("token", out var tokenElement))
        {
            token = tokenElement.GetString();
        }

        if (url == null)
        {
            if (root.TryGetProperty("url", out var urlElement))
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
            throw new CliException(
                "The connection file at " + path + " lacks a url/port or a token."
            );
        }

        return (url, token);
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
        Console.Error.WriteLine(
            "Usage: signalrouter [--url <url>] [--token <token>] [--connection-file <path>] "
                + "<nodes | node <id> | invoke <id> | set <id> <value> | close <id> | request <id> | "
                + "record start | record stop | replay [--recording <id>]>"
        );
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
