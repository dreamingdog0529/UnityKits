using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SignalRouter.Adapter.Unity
{
    public sealed class GatewayRequest
    {
        public string Method { get; set; } = string.Empty;

        public string Path { get; set; } = string.Empty;

        public IReadOnlyDictionary<string, string> Query { get; set; } =
            new Dictionary<string, string>();

        public string Body { get; set; } = string.Empty;
    }

    public sealed class GatewayResponse
    {
        public GatewayResponse(int status, string body)
        {
            Status = status;
            Body = body ?? string.Empty;
        }

        public int Status { get; }

        public string Body { get; }

        public static GatewayResponse Error(int status, string code, string message)
        {
            var body =
                "{\"error\":"
                + GatewayJson.Quote(message)
                + ",\"code\":"
                + GatewayJson.Quote(code)
                + "}";
            return new GatewayResponse(status, body);
        }
    }

    internal static class GatewayJson
    {
        public static string Quote(string value)
        {
            if (value == null)
            {
                return "null";
            }

            var builder = new StringBuilder(value.Length + 2);
            builder.Append('"');
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (c < ' ')
                        {
                            builder.Append("\\u");
                            builder.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(c);
                        }

                        break;
                }
            }

            builder.Append('"');
            return builder.ToString();
        }
    }

    public sealed class GatewayHttpServer : IDisposable
    {
        private static readonly TimeSpan _handlerTimeout = TimeSpan.FromSeconds(15);

        public const int DefaultMaxRequestBodyBytes = 1024 * 1024;

        private readonly int _port;
        private readonly int _maxRequestBodyBytes;
        private readonly Func<GatewayRequest, Task<GatewayResponse>> _handler;
        private HttpListener _listener;
        private CancellationTokenSource _cancellation;

        public GatewayHttpServer(
            int port,
            Func<GatewayRequest, Task<GatewayResponse>> handler,
            int maxRequestBodyBytes = DefaultMaxRequestBodyBytes
        )
        {
            if (port < 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(port),
                    "The port must be within 0..65535."
                );
            }

            if (maxRequestBodyBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRequestBodyBytes),
                    "The request body limit must be positive."
                );
            }

            this._port = port;
            this._maxRequestBodyBytes = maxRequestBodyBytes;
            this._handler = handler ?? throw new ArgumentNullException(nameof(handler));
        }

        public string Token { get; private set; }

        public int Port { get; private set; }

        public bool IsListening => _listener != null && _listener.IsListening;

        public void Start()
        {
            if (IsListening)
            {
                return;
            }

            var boundPort = _port == 0 ? FindFreePort() : _port;
            Token = GenerateToken();
            _listener = new HttpListener();
            _listener.Prefixes.Add("http://127.0.0.1:" + boundPort + "/");
            _listener.Start();
            Port = boundPort;

            _cancellation = new CancellationTokenSource();
            Forget(ListenLoopAsync(_listener, _cancellation.Token));
        }

        public void Stop()
        {
            _cancellation?.Cancel();
            _cancellation?.Dispose();
            _cancellation = null;

            try
            {
                _listener?.Stop();
                _listener?.Close();
            }
            catch (ObjectDisposedException)
            {
                // すでに破棄済みです。止めるものは残っていません。
            }

            _listener = null;
            Token = null;
        }

        public void Dispose() => Stop();

        private async Task ListenLoopAsync(HttpListener activeListener, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await activeListener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception)
                    when (token.IsCancellationRequested || !activeListener.IsListening)
                {
                    break;
                }

                Forget(HandleRequestAsync(context));
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext context)
        {
            try
            {
                var response = await DispatchAsync(context).ConfigureAwait(false);
                await RespondAsync(context, response.Status, response.Body).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                try
                {
                    var fallback = GatewayResponse.Error(500, "internal_error", exception.Message);
                    await RespondAsync(context, fallback.Status, fallback.Body)
                        .ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // 相手はすでにもういません。答えようがありません。
                }
            }
        }

        private async Task<GatewayResponse> DispatchAsync(HttpListenerContext context)
        {
            var authHeader = context.Request.Headers["Authorization"];
            if (authHeader != "Bearer " + Token)
            {
                return GatewayResponse.Error(
                    401,
                    "unauthorized",
                    "Missing or invalid bearer token."
                );
            }

            var request = new GatewayRequest
            {
                Method = context.Request.HttpMethod,
                Path = context.Request.Url?.AbsolutePath ?? string.Empty,
                Query = ParseQuery(context.Request.Url?.Query),
            };

            if (context.Request.HasEntityBody)
            {
                if (context.Request.ContentLength64 > _maxRequestBodyBytes)
                {
                    return PayloadTooLarge();
                }

                using (var buffer = new MemoryStream())
                {
                    var chunk = new byte[8192];
                    int read;
                    while (
                        (
                            read = await context
                                .Request.InputStream.ReadAsync(chunk, 0, chunk.Length)
                                .ConfigureAwait(false)
                        ) > 0
                    )
                    {
                        if (buffer.Length + read > _maxRequestBodyBytes)
                        {
                            return PayloadTooLarge();
                        }

                        buffer.Write(chunk, 0, read);
                    }

                    request.Body = context.Request.ContentEncoding.GetString(buffer.ToArray());
                }
            }

            var handling = _handler(request);
            var completed = await Task.WhenAny(handling, Task.Delay(_handlerTimeout))
                .ConfigureAwait(false);
            if (completed != handling)
            {
                return GatewayResponse.Error(
                    503,
                    "main_thread_timeout",
                    "The host did not respond in time. The request was not cancelled and may still be processed."
                );
            }

            return await handling.ConfigureAwait(false);
        }

        private GatewayResponse PayloadTooLarge()
        {
            return GatewayResponse.Error(
                413,
                "PayloadTooLarge",
                "The request body exceeds the limit of "
                    + _maxRequestBodyBytes.ToString(CultureInfo.InvariantCulture)
                    + " bytes."
            );
        }

        private static IReadOnlyDictionary<string, string> ParseQuery(string query)
        {
            var result = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(query))
            {
                return result;
            }

            foreach (var pair in query.TrimStart('?').Split('&'))
            {
                if (pair.Length == 0)
                {
                    continue;
                }

                var separator = pair.IndexOf('=');
                if (separator < 0)
                {
                    result[Uri.UnescapeDataString(pair)] = string.Empty;
                }
                else
                {
                    var key = Uri.UnescapeDataString(pair.Substring(0, separator));
                    var value = Uri.UnescapeDataString(pair.Substring(separator + 1));
                    result[key] = value;
                }
            }

            return result;
        }

        private static async Task RespondAsync(
            HttpListenerContext context,
            int statusCode,
            string jsonBody
        )
        {
            var bytes = Encoding.UTF8.GetBytes(jsonBody);
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.ContentLength64 = bytes.Length;
            await context
                .Response.OutputStream.WriteAsync(bytes, 0, bytes.Length)
                .ConfigureAwait(false);
            context.Response.OutputStream.Close();
            context.Response.Close();
        }

        private static int FindFreePort()
        {
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            try
            {
                return ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            finally
            {
                probe.Stop();
            }
        }

        private static string GenerateToken()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes)
            {
                builder.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            }

            return builder.ToString();
        }

        private static void Forget(Task task)
        {
            task.ContinueWith(
                completed =>
                {
                    _ = completed.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default
            );
        }
    }
}
