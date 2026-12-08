using System;

namespace UnityKits.Debug.Http
{
    public sealed class DebugHttpOptions
    {
        public const string DefaultHost = "127.0.0.1";
        public const int DefaultMaxRequestBodyBytes = 64 * 1024;
        public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(10);

        public string Host { get; set; } = DefaultHost;

        // 0 を指定すると空きエフェメラルポートを自動選択する
        public int Port { get; set; }

        public string? BearerToken { get; set; }

        public int MaxRequestBodyBytes { get; set; } = DefaultMaxRequestBodyBytes;

        public TimeSpan RequestTimeout { get; set; } = DefaultRequestTimeout;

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

        public DebugHttpOptions WithAutoDispatch(bool autoDispatch = true)
        {
            AutoDispatch = autoDispatch;
            return this;
        }

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Host))
                throw new ArgumentException("Host must not be empty or whitespace.", nameof(Host));
            if (Port < 0 || Port > 65535)
                throw new ArgumentOutOfRangeException(nameof(Port), Port, "Port must be between 0 and 65535.");
            if (BearerToken is { Length: > 0 } && string.IsNullOrWhiteSpace(BearerToken))
                throw new ArgumentException("BearerToken must not consist only of whitespace.", nameof(BearerToken));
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
        }
    }
}
