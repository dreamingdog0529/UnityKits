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

    public string? Url { get; init; }

    public string? Token { get; init; }

    public string? ConnectionFile { get; init; }

    public string[] CommandArgs { get; init; } = Array.Empty<string>();

    public static bool TryParse(string[] args, out CliOptions options, out string? error)
    {
        var showHelp = false;
        var showVersion = false;
        var noWait = false;
        var pretty = false;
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
                    case "--url":
                        if (!TryReadOptionValue(args, ref i, arg, out url, out error))
                        {
                            options = new CliOptions();
                            return false;
                        }

                        continue;
                    case "--token":
                        if (!TryReadOptionValue(args, ref i, arg, out token, out error))
                        {
                            options = new CliOptions();
                            return false;
                        }

                        continue;
                    case "--connection":
                    case "--connection-file":
                        if (!TryReadOptionValue(args, ref i, arg, out connectionFile, out error))
                        {
                            options = new CliOptions();
                            return false;
                        }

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
            Url = url,
            Token = token,
            ConnectionFile = connectionFile,
            CommandArgs = remaining.ToArray(),
        };
        error = null;
        return true;
    }

    public bool TryResolveConnection(out Uri baseUri, out string token, out string? error)
    {
        var urlText = Url ?? Environment.GetEnvironmentVariable("UNITYKITS_DEBUG_URL");
        var tokenText = Token ?? Environment.GetEnvironmentVariable("UNITYKITS_DEBUG_TOKEN");

        if (string.IsNullOrWhiteSpace(urlText) || string.IsNullOrWhiteSpace(tokenText))
        {
            var filePath = ConnectionFile
                ?? Environment.GetEnvironmentVariable("UNITYKITS_DEBUG_CONNECTION_FILE")
                ?? DebugConnectionFile.DefaultFileName;

            if (!File.Exists(filePath))
            {
                baseUri = null!;
                token = string.Empty;
                error = $"Connection file '{filePath}' not found and --url/--token were not provided.";
                return false;
            }

            try
            {
                var info = DebugConnectionFile.Read(filePath);
                urlText = string.IsNullOrWhiteSpace(urlText) ? info.Url : urlText;
                tokenText = string.IsNullOrWhiteSpace(tokenText) ? info.Token : tokenText;
            }
            catch (Exception ex)
                when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                baseUri = null!;
                token = string.Empty;
                error = $"Failed to read connection file '{filePath}': {ex.Message}";
                return false;
            }
        }

        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var parsedUri))
        {
            baseUri = null!;
            token = string.Empty;
            error = $"Invalid server URL '{urlText}'.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(tokenText))
        {
            baseUri = null!;
            token = string.Empty;
            error = "Bearer token is empty.";
            return false;
        }

        baseUri = parsedUri;
        token = tokenText!;
        error = null;
        return true;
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
