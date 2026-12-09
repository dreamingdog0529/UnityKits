using System;
using System.Net;
using System.Net.Sockets;

namespace UnityKits.Debug.Http
{
    public sealed class DebugHttpOptions
    {
        public const string DefaultHost = "127.0.0.1";
        public const int DefaultMaxRequestBodyBytes = 64 * 1024;
        public const int DefaultMaxConcurrentRequests = 32;
        public const int DefaultMaxQueuedRequests = 128;
        public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(10);

        public string Host { get; set; } = DefaultHost;

        // 0 を指定すると空きエフェメラルポートを自動選択する
        public int Port { get; set; }

        public string? BearerToken { get; set; }

        public int MaxRequestBodyBytes { get; set; } = DefaultMaxRequestBodyBytes;

        public TimeSpan RequestTimeout { get; set; } = DefaultRequestTimeout;

        public int MaxConcurrentRequests { get; set; } = DefaultMaxConcurrentRequests;

        public int MaxQueuedRequests { get; set; } = DefaultMaxQueuedRequests;

        // Unity のようにメインスレッドで Pump() を回す環境では false、ヘッドレス .NET 等では true にする
        public bool AutoDispatch { get; set; }

        public DebugHttpOptions WithHost(string host)
        {
            Host = host;
            return this;
        }

        public DebugHttpOptions WithPort(int port)
        {
            Port = port;
            return this;
        }

        public DebugHttpOptions WithBearerToken(string? bearerToken)
        {
            BearerToken = bearerToken;
            return this;
        }

        public DebugHttpOptions WithMaxRequestBodyBytes(int maxRequestBodyBytes)
        {
            MaxRequestBodyBytes = maxRequestBodyBytes;
            return this;
        }

        public DebugHttpOptions WithRequestTimeout(TimeSpan requestTimeout)
        {
            RequestTimeout = requestTimeout;
            return this;
        }

        public DebugHttpOptions WithMaxConcurrentRequests(int maxConcurrentRequests)
        {
            MaxConcurrentRequests = maxConcurrentRequests;
            return this;
        }

        public DebugHttpOptions WithMaxQueuedRequests(int maxQueuedRequests)
        {
            MaxQueuedRequests = maxQueuedRequests;
            return this;
        }

        public DebugHttpOptions WithAutoDispatch(bool autoDispatch = true)
        {
            AutoDispatch = autoDispatch;
            return this;
        }

        internal DebugHttpOptions Clone(bool? autoDispatchOverride = null) =>
            new()
            {
                Host = Host,
                Port = Port,
                BearerToken = BearerToken,
                MaxRequestBodyBytes = MaxRequestBodyBytes,
                RequestTimeout = RequestTimeout,
                MaxConcurrentRequests = MaxConcurrentRequests,
                MaxQueuedRequests = MaxQueuedRequests,
                AutoDispatch = autoDispatchOverride ?? AutoDispatch,
            };

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Host) || !string.Equals(Host, Host.Trim(), StringComparison.Ordinal))
                throw new ArgumentException("Host must not be empty or contain surrounding whitespace.", nameof(Host));

            if (!IsWildcardHost(Host) && !IsValidConcreteHost(Host))
                throw new ArgumentException($"Host '{Host}' is not a valid hostname or IP address.", nameof(Host));

            if (Port < 0 || Port > 65535)
                throw new ArgumentOutOfRangeException(nameof(Port), Port, "Port must be between 0 and 65535.");
            if (BearerToken is not null && string.IsNullOrWhiteSpace(BearerToken))
                throw new ArgumentException("BearerToken must not be empty or whitespace.", nameof(BearerToken));
            if (BearerToken is null && !IsLoopbackHost(Host))
                throw new ArgumentException(
                    "BearerToken is required when binding to a non-loopback host.",
                    nameof(BearerToken)
                );
            if (MaxRequestBodyBytes <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(MaxRequestBodyBytes),
                    MaxRequestBodyBytes,
                    "MaxRequestBodyBytes must be positive."
                );
            if (RequestTimeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(
                    nameof(RequestTimeout),
                    RequestTimeout,
                    "RequestTimeout must be positive."
                );
            if (MaxConcurrentRequests <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(MaxConcurrentRequests),
                    MaxConcurrentRequests,
                    "MaxConcurrentRequests must be positive."
                );
            if (MaxQueuedRequests <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(MaxQueuedRequests),
                    MaxQueuedRequests,
                    "MaxQueuedRequests must be positive."
                );
        }

        internal static bool IsWildcardHost(string host) =>
            string.Equals(host, "+", StringComparison.Ordinal) || string.Equals(host, "*", StringComparison.Ordinal);

        internal static bool IsLoopbackHost(string host)
        {
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;

            return TryParseHostIpAddress(host, out var ip) && IPAddress.IsLoopback(ip);
        }

        internal static bool TryParseHostIpAddress(string host, out IPAddress address)
        {
            if (host.Length >= 2 && host[0] == '[' && host[host.Length - 1] == ']')
            {
                var inner = host.Substring(1, host.Length - 2);
                if (IPAddress.TryParse(inner, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    address = parsed;
                    return true;
                }

                address = IPAddress.None;
                return false;
            }

            if (IPAddress.TryParse(host, out var direct))
            {
                address = direct;
                return true;
            }

            address = IPAddress.None;
            return false;
        }

        internal static string FormatHostForUri(string host)
        {
            if (TryParseHostIpAddress(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
                return $"[{ip}]";

            return host;
        }

        internal static string FormatHostForListenerPrefix(string host) =>
            IsWildcardHost(host) ? host : FormatHostForUri(host);

        internal static string FormatHostForBaseUri(string host) =>
            IsWildcardHost(host) ? DefaultHost : FormatHostForUri(host);

        private static readonly char[] _invalidHostChars = { '/', '\\', '?', '#', '@', ' ', '\t', '\r', '\n' };

        internal static char[] InvalidHostChars => _invalidHostChars;

        private static bool IsValidConcreteHost(string host)
        {
            if (host.IndexOfAny(_invalidHostChars) >= 0)
                return false;

            if (host.Length >= 2 && host[0] == '[' && host[host.Length - 1] == ']')
            {
                if (!TryParseHostIpAddress(host, out _))
                    return false;
            }
            else if (host.Contains('[') || host.Contains(']'))
            {
                return false;
            }
            else if (!TryParseHostIpAddress(host, out _))
            {
                if (Uri.CheckHostName(host) != UriHostNameType.Dns)
                    return false;
            }

            return Uri.TryCreate($"http://{FormatHostForUri(host)}:80/", UriKind.Absolute, out var uri)
                && uri.Port == 80;
        }
    }
}
