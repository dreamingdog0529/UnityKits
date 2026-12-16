using System.Globalization;
using System.Text.Json;
using UnityKits.Debug.Http;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Cli;

internal sealed class CliOptions
{
    public bool ShowHelp { get; init; }

    public bool ShowVersion { get; init; }

    public bool NoWait { get; init; }

    public bool Pretty { get; init; }

    public bool AllowRemote { get; init; }

    public string? Url { get; init; }

    public string? Token { get; init; }

    public bool TokenFromStdin { get; init; }

    public string? ConnectionFile { get; init; }

    public string[] CommandArgs { get; init; } = Array.Empty<string>();

    public static bool TryParse(string[] args, out CliOptions options, out string? error)
    {
        var showHelp = false;
        var showVersion = false;
        var noWait = false;
        var pretty = false;
        var allowRemote = false;
        var tokenFromStdin = false;
        string? url = null;
        string? token = null;
        string? connectionFile = null;
        var remaining = new List<string>();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (remaining.Count == 0)
            {
                switch (arg)
                {
                    case "-h":
                    case "--help":
                        showHelp = true;
                        continue;
                    case "--version":
                        showVersion = true;
                        continue;
                    case "--no-wait":
                        noWait = true;
                        continue;
                    case "--pretty":
                        pretty = true;
                        continue;
                    case "--allow-remote":
                        allowRemote = true;
                        continue;
                    case "--token-stdin":
                        if (token is not null)
                        {
                            options = new CliOptions();
                            error = "Options '--token' and '--token-stdin' cannot be specified together.";
                            return false;
                        }

                        tokenFromStdin = true;
                        continue;
                    case "--url":
                        if (!TryReadOptionValue(args, ref i, arg, out var nextUrl, out error))
                        {
                            options = new CliOptions();
                            return false;
                        }

                        if (url is not null && !string.Equals(url, nextUrl, StringComparison.Ordinal))
                        {
                            options = new CliOptions();
                            error = "Conflicting '--url' options were provided.";
                            return false;
                        }

                        url = nextUrl;
                        continue;
                    case "--token":
                        if (!TryReadOptionValue(args, ref i, arg, out var nextToken, out error))
                        {
                            options = new CliOptions();
                            return false;
                        }

                        if (tokenFromStdin)
                        {
                            options = new CliOptions();
                            error = "Options '--token' and '--token-stdin' cannot be specified together.";
                            return false;
                        }

                        if (token is not null && !string.Equals(token, nextToken, StringComparison.Ordinal))
                        {
                            options = new CliOptions();
                            error = "Conflicting '--token' options were provided.";
                            return false;
                        }

                        token = nextToken;
                        continue;
                    case "--connection":
                    case "--connection-file":
                        if (!TryReadOptionValue(args, ref i, arg, out var nextFile, out error))
                        {
                            options = new CliOptions();
                            return false;
                        }

                        if (
                            connectionFile is not null
                            && !string.Equals(connectionFile, nextFile, StringComparison.Ordinal)
                        )
                        {
                            options = new CliOptions();
                            error = "Conflicting '--connection-file' options were provided.";
                            return false;
                        }

                        connectionFile = nextFile;
                        continue;
                }
            }

            remaining.Add(arg);
        }

        options = new CliOptions
        {
            ShowHelp = showHelp,
            ShowVersion = showVersion,
            NoWait = noWait,
            Pretty = pretty,
            AllowRemote = allowRemote,
            Url = url,
            Token = token,
            TokenFromStdin = tokenFromStdin,
            ConnectionFile = connectionFile,
            CommandArgs = remaining.ToArray(),
        };
        error = null;
        return true;
    }

    public bool TryResolveConnection(out Uri baseUri, out string token, out string? error) =>
        TryResolveConnection(out baseUri, out token, out _, out error, Environment.GetEnvironmentVariable, Console.In);

    internal bool TryResolveConnection(
        out Uri baseUri,
        out string token,
        out string? error,
        Func<string, string?> getEnvironmentVariable
    ) => TryResolveConnection(out baseUri, out token, out _, out error, getEnvironmentVariable, stdin: null);

    internal bool TryResolveConnection(
        out Uri baseUri,
        out string token,
        out bool allowRemoteEffective,
        out string? error,
        Func<string, string?> getEnvironmentVariable,
        TextReader? stdin
    )
    {
        var hasCliUrl = Url is not null;
        var hasCliToken = Token is not null || TokenFromStdin;
        if (hasCliUrl || hasCliToken)
        {
            if (!hasCliUrl || !hasCliToken)
            {
                baseUri = null!;
                token = string.Empty;
                allowRemoteEffective = false;
                error =
                    "Both --url and --token (or --token-stdin) must be specified together; partial credentials cannot fall back to another source.";
                return false;
            }

            var resolvedCliToken = Token;
            if (TokenFromStdin)
            {
                var line = stdin?.ReadLine();
                if (string.IsNullOrWhiteSpace(line))
                {
                    baseUri = null!;
                    token = string.Empty;
                    allowRemoteEffective = false;
                    error = "Bearer token from standard input is empty.";
                    return false;
                }

                resolvedCliToken = line.TrimEnd('\r', '\n');
            }

            allowRemoteEffective = AllowRemote;
            return TryFinalizeConnection(
                Url,
                resolvedCliToken,
                allowRemote: AllowRemote,
                fromConnectionFile: false,
                out baseUri,
                out token,
                out error
            );
        }

        if (ConnectionFile is not null)
        {
            allowRemoteEffective = false;
            if (string.IsNullOrWhiteSpace(ConnectionFile))
            {
                baseUri = null!;
                token = string.Empty;
                error = "Connection file path must not be empty.";
                return false;
            }

            return TryResolveFromFile(ConnectionFile, out baseUri, out token, out error);
        }

        var envUrl = getEnvironmentVariable("UNITYKITS_DEBUG_URL");
        var envToken = getEnvironmentVariable("UNITYKITS_DEBUG_TOKEN");
        var hasEnvUrl = !string.IsNullOrEmpty(envUrl);
        var hasEnvToken = !string.IsNullOrEmpty(envToken);
        if (hasEnvUrl || hasEnvToken)
        {
            if (!hasEnvUrl || !hasEnvToken)
            {
                baseUri = null!;
                token = string.Empty;
                allowRemoteEffective = false;
                error =
                    "Both UNITYKITS_DEBUG_URL and UNITYKITS_DEBUG_TOKEN must be set together; partial credentials cannot fall back to a connection file.";
                return false;
            }

            allowRemoteEffective = AllowRemote;
            return TryFinalizeConnection(
                envUrl,
                envToken,
                allowRemote: AllowRemote,
                fromConnectionFile: false,
                out baseUri,
                out token,
                out error
            );
        }

        allowRemoteEffective = false;
        var envFile = getEnvironmentVariable("UNITYKITS_DEBUG_CONNECTION_FILE");
        if (!string.IsNullOrEmpty(envFile))
        {
            if (string.IsNullOrWhiteSpace(envFile))
            {
                baseUri = null!;
                token = string.Empty;
                error = "UNITYKITS_DEBUG_CONNECTION_FILE must not be whitespace.";
                return false;
            }

            return TryResolveFromFile(envFile, out baseUri, out token, out error);
        }

        return TryResolveFromFile(DebugConnectionFile.GetDefaultFilePath(), out baseUri, out token, out error);
    }

    public static SignalValue ParseScalar(string raw)
    {
        if (string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase))
        {
            return SignalValue.None;
        }

        if (bool.TryParse(raw, out var boolVal))
        {
            return SignalValue.FromBool(boolVal);
        }

        if (
            double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var numVal)
            && !double.IsNaN(numVal)
            && !double.IsInfinity(numVal)
        )
        {
            return SignalValue.FromNumber(numVal);
        }

        return SignalValue.FromString(raw);
    }

    private static bool TryResolveFromFile(string filePath, out Uri baseUri, out string token, out string? error)
    {
        if (!File.Exists(filePath))
        {
            baseUri = null!;
            token = string.Empty;
            error = $"Connection file '{filePath}' not found and --url/--token were not provided.";
            return false;
        }

        DebugConnectionInfo info;
        try
        {
            info = DebugConnectionFile.Read(filePath);
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            baseUri = null!;
            token = string.Empty;
            error = $"Failed to read connection file '{filePath}': {ex.Message}";
            return false;
        }

        return TryFinalizeConnection(
            info.Url,
            info.Token,
            allowRemote: false,
            fromConnectionFile: true,
            out baseUri,
            out token,
            out error
        );
    }

    private static bool TryFinalizeConnection(
        string? urlText,
        string? tokenText,
        bool allowRemote,
        bool fromConnectionFile,
        out Uri baseUri,
        out string token,
        out string? error
    )
    {
        if (string.IsNullOrWhiteSpace(urlText) || !Uri.TryCreate(urlText, UriKind.Absolute, out var parsedUri))
        {
            baseUri = null!;
            token = string.Empty;
            error = "Invalid server URL.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(tokenText))
        {
            baseUri = null!;
            token = string.Empty;
            error = "Bearer token is empty.";
            return false;
        }

        try
        {
            baseUri = DebugHttpClient.ValidateEndpoint(parsedUri, allowRemote);
        }
        catch (ArgumentException ex)
        {
            baseUri = null!;
            token = string.Empty;
            error = fromConnectionFile
                ? $"Connection files are restricted to local loopback endpoints: {ex.Message}"
                : ex.Message;
            return false;
        }

        token = tokenText;
        error = null;
        return true;
    }

    private static bool TryReadOptionValue(
        string[] args,
        ref int index,
        string optionName,
        out string? value,
        out string? error
    )
    {
        if (index + 1 >= args.Length)
        {
            value = null;
            error = $"Option '{optionName}' requires a value.";
            return false;
        }

        index++;
        value = args[index];
        error = null;
        return true;
    }
}
