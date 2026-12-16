using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Http
{
    public sealed class DebugHttpResponse
    {
        public DebugHttpResponse(HttpStatusCode statusCode, string body)
        {
            StatusCode = statusCode;
            Body = body ?? string.Empty;
        }

        public HttpStatusCode StatusCode { get; }

        public bool IsSuccessStatusCode => (int)StatusCode >= 200 && (int)StatusCode <= 299;

        public string Body { get; }

        public T? Deserialize<T>() => string.IsNullOrWhiteSpace(Body) ? default : DebugHttpJson.Deserialize<T>(Body);
    }

    public sealed class DebugHttpClient : IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly Uri _baseAddress;
        private readonly string _token;
        private readonly bool _ownsHttpClient;
        private readonly bool _allowRemote;
        private int _disposed;

        /// <summary>
        /// 指定したベースアドレスに対する <see cref="DebugHttpClient"/> を作成する。
        /// 内部で生成する <see cref="HttpClientHandler"/> ではプロキシおよび自動リダイレクトを無効化する。
        /// </summary>
        /// <param name="baseAddress">接続先のベース URI</param>
        /// <param name="token">認証に使用する Bearer トークン</param>
        /// <param name="allowRemote">非ループバック HTTPS 接続を明示許可する場合は <see langword="true"/></param>
        public DebugHttpClient(Uri baseAddress, string token, bool allowRemote = false)
            : this(CreateHttpClient(baseAddress, allowRemote), token, ownsHttpClient: true, allowRemote: allowRemote)
        { }

        /// <summary>
        /// 既存の <see cref="HttpClient"/> を注入して <see cref="DebugHttpClient"/> を作成する。
        /// 注入された <see cref="HttpClient"/> は呼び出し側が構成した信頼済みトランスポートとして扱うため、
        /// Bearer トークン保護のためのプロキシ無効化（<c>UseProxy = false</c>）と自動リダイレクト無効化
        /// （<c>AllowAutoRedirect = false</c>）は呼び出し側の責任で構成すること。
        /// </summary>
        /// <param name="httpClient">ベースアドレスが設定済みの信頼済み <see cref="HttpClient"/></param>
        /// <param name="token">認証に使用する Bearer トークン</param>
        /// <param name="ownsHttpClient">破棄時に <paramref name="httpClient"/> を一緒に破棄する場合は <see langword="true"/></param>
        /// <param name="allowRemote">非ループバック HTTPS 接続を明示許可する場合は <see langword="true"/></param>
        public DebugHttpClient(
            HttpClient httpClient,
            string token,
            bool ownsHttpClient = false,
            bool allowRemote = false
        )
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(httpClient);
#else
            if (httpClient is null)
            {
                throw new ArgumentNullException(nameof(httpClient));
            }
#endif

            if (httpClient.BaseAddress is null)
            {
                throw new ArgumentException("HttpClient.BaseAddress must be set.", nameof(httpClient));
            }

            if (string.IsNullOrWhiteSpace(token))
            {
                throw new ArgumentException("Bearer token must not be empty or whitespace.", nameof(token));
            }

            _baseAddress = ValidateEndpoint(httpClient.BaseAddress, allowRemote);
            _httpClient = httpClient;
            _token = token;
            _ownsHttpClient = ownsHttpClient;
            _allowRemote = allowRemote;
        }

        public static Uri ValidateEndpoint(Uri endpoint, bool allowRemote)
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(endpoint);
#else
            if (endpoint is null)
            {
                throw new ArgumentNullException(nameof(endpoint));
            }
#endif

            if (!endpoint.IsAbsoluteUri)
            {
                throw new ArgumentException("Endpoint URI must be absolute.", nameof(endpoint));
            }

            if (!string.IsNullOrEmpty(endpoint.UserInfo))
            {
                throw new ArgumentException("Endpoint URI must not contain userinfo.", nameof(endpoint));
            }

            if (!string.IsNullOrEmpty(endpoint.Query))
            {
                throw new ArgumentException("Endpoint URI must not contain a query string.", nameof(endpoint));
            }

            if (!string.IsNullOrEmpty(endpoint.Fragment))
            {
                throw new ArgumentException("Endpoint URI must not contain a fragment.", nameof(endpoint));
            }

            if (!string.Equals(endpoint.AbsolutePath, "/", StringComparison.Ordinal))
            {
                throw new ArgumentException("Endpoint URI must have a root path ('/').", nameof(endpoint));
            }

            var isHttp = string.Equals(endpoint.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
            var isHttps = string.Equals(endpoint.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            if (!isHttp && !isHttps)
            {
                throw new ArgumentException("Endpoint URI scheme must be 'http' or 'https'.", nameof(endpoint));
            }

            if (endpoint.Port < 1 || endpoint.Port > 65535)
            {
                throw new ArgumentException("Endpoint URI must specify a valid port (1-65535).", nameof(endpoint));
            }

            var rawHost = endpoint.Host;
            if (string.IsNullOrWhiteSpace(rawHost))
            {
                throw new ArgumentException("Endpoint URI host must not be empty.", nameof(endpoint));
            }

            if (IsWildcardHost(rawHost))
            {
                throw new ArgumentException("Wildcard hosts are not allowed.", nameof(endpoint));
            }

            var isLoopback = TryNormalizeLoopbackHost(rawHost, isHttp, out var normalizedHost);
            if (isHttp && !isLoopback)
            {
                throw new ArgumentException(
                    "Plaintext HTTP is only allowed for loopback endpoints. Use HTTPS for remote endpoints.",
                    nameof(endpoint)
                );
            }

            if (isHttps && !isLoopback && !allowRemote)
            {
                throw new ArgumentException(
                    "Remote HTTPS endpoints require allowRemote to be enabled.",
                    nameof(endpoint)
                );
            }

            var scheme = isHttps ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
            var hostForUri = isLoopback ? normalizedHost : NormalizeNonLoopbackHost(rawHost);
            var formattedHost =
                hostForUri.Contains(':', StringComparison.Ordinal) && hostForUri[0] != '['
                    ? $"[{hostForUri}]"
                    : hostForUri;

            var portText = endpoint.Port.ToString(CultureInfo.InvariantCulture);
            return new Uri($"{scheme}://{formattedHost}:{portText}/", UriKind.Absolute);
        }

        internal static Uri ResolveRequest(Uri endpoint, string relativePath)
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(endpoint);
#else
            if (endpoint is null)
            {
                throw new ArgumentNullException(nameof(endpoint));
            }
#endif

            if (!endpoint.IsAbsoluteUri)
            {
                throw new ArgumentException("Endpoint URI must be absolute.", nameof(endpoint));
            }

            if (string.IsNullOrWhiteSpace(relativePath))
            {
                throw new ArgumentException("Request path must not be empty or whitespace.", nameof(relativePath));
            }

            for (var i = 0; i < relativePath.Length; i++)
            {
                var c = relativePath[i];
                if (c == '\\' || char.IsControl(c))
                {
                    throw new ArgumentException(
                        "Request path must not contain backslashes or control characters.",
                        nameof(relativePath)
                    );
                }
            }

            if (relativePath[0] != '/' || (relativePath.Length > 1 && relativePath[1] == '/'))
            {
                throw new ArgumentException(
                    "Request path must be a single-slash-rooted relative path.",
                    nameof(relativePath)
                );
            }

            if (Uri.TryCreate(relativePath, UriKind.Absolute, out var absoluteCandidate) && !absoluteCandidate.IsFile)
            {
                throw new ArgumentException("Request path must not be an absolute URI.", nameof(relativePath));
            }

            if (!Uri.TryCreate(endpoint, relativePath, out var resolved) || !resolved.IsAbsoluteUri)
            {
                throw new ArgumentException(
                    "Request path could not be resolved against the endpoint.",
                    nameof(relativePath)
                );
            }

            if (!string.IsNullOrEmpty(resolved.UserInfo))
            {
                throw new ArgumentException("Resolved request URI must not contain userinfo.", nameof(relativePath));
            }

            if (!HasSameOrigin(endpoint, resolved))
            {
                throw new ArgumentException(
                    "Resolved request URI origin does not match the configured endpoint.",
                    nameof(relativePath)
                );
            }

            return resolved;
        }

        internal static bool IsWildcardHost(string host)
        {
            if (
                string.Equals(host, "*", StringComparison.Ordinal)
                || string.Equals(host, "+", StringComparison.Ordinal)
                || string.Equals(host, "[::]", StringComparison.Ordinal)
            )
            {
                return true;
            }

            var trimmed =
                host.Length >= 2 && host[0] == '[' && host[host.Length - 1] == ']'
                    ? host.Substring(1, host.Length - 2)
                    : host;

            if (IPAddress.TryParse(trimmed, out var ip))
            {
                return ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any);
            }

            return false;
        }

        internal static bool TryNormalizeLoopbackHost(
            string host,
            bool normalizeLocalhostToIp,
            out string normalizedHost
        )
        {
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                normalizedHost = normalizeLocalhostToIp ? "127.0.0.1" : "localhost";
                return true;
            }

            var trimmed =
                host.Length >= 2 && host[0] == '[' && host[host.Length - 1] == ']'
                    ? host.Substring(1, host.Length - 2)
                    : host;

            if (IPAddress.TryParse(trimmed, out var ip))
            {
                if (ip.Equals(IPAddress.Loopback))
                {
                    normalizedHost = "127.0.0.1";
                    return true;
                }

                if (ip.Equals(IPAddress.IPv6Loopback))
                {
                    normalizedHost = "::1";
                    return true;
                }
            }

            normalizedHost = string.Empty;
            return false;
        }

        internal static bool HasSameOrigin(Uri left, Uri right) =>
            string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.Host, right.Host, StringComparison.OrdinalIgnoreCase)
            && left.Port == right.Port;

        public Task<DebugHttpResponse> GetHealthAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, "/v1/health", cancellationToken: cancellationToken);

        public Task<DebugHttpResponse> GetSnapshotAsync(
            string? section = null,
            CancellationToken cancellationToken = default
        )
        {
            var path = string.IsNullOrWhiteSpace(section)
                ? "/v1/snapshot"
                : $"/v1/snapshot?section={Uri.EscapeDataString(section!)}";
            return SendAsync(HttpMethod.Get, path, cancellationToken: cancellationToken);
        }

        public Task<DebugHttpResponse> GetSectionsAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, "/v1/sections", cancellationToken: cancellationToken);

        public Task<DebugHttpResponse> GetSectionAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(name));
            }

            return SendAsync(
                HttpMethod.Get,
                $"/v1/sections/{Uri.EscapeDataString(name)}",
                cancellationToken: cancellationToken
            );
        }

        public Task<DebugHttpResponse> GetNodesAsync(
            SignalNodeKind? kind = null,
            string? prefix = null,
            bool enabledOnly = false,
            CancellationToken cancellationToken = default
        )
        {
            var queryParts = new List<string>(3);
            if (kind.HasValue)
            {
                queryParts.Add($"kind={Uri.EscapeDataString(kind.Value.ToString())}");
            }

            if (!string.IsNullOrEmpty(prefix))
            {
                queryParts.Add($"prefix={Uri.EscapeDataString(prefix)}");
            }

            if (enabledOnly)
            {
                queryParts.Add("enabledOnly=true");
            }

            var path = queryParts.Count == 0 ? "/v1/nodes" : $"/v1/nodes?{string.Join("&", queryParts)}";
            return SendAsync(HttpMethod.Get, path, cancellationToken: cancellationToken);
        }

        public Task<DebugHttpResponse> GetNodeAsync(string nodeId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("Node id must not be empty or whitespace.", nameof(nodeId));
            }

            return SendAsync(
                HttpMethod.Get,
                $"/v1/nodes/{Uri.EscapeDataString(nodeId)}",
                cancellationToken: cancellationToken
            );
        }

        public Task<DebugHttpResponse> SendCommandAsync(
            string nodeId,
            string action,
            IReadOnlyDictionary<string, SignalValue>? arguments = null,
            bool wait = true,
            CancellationToken cancellationToken = default
        )
        {
            Dictionary<string, JsonElement>? argElements = null;
            if (arguments is not null && arguments.Count > 0)
            {
                argElements = new Dictionary<string, JsonElement>(arguments.Count, StringComparer.Ordinal);
                foreach (var pair in arguments)
                {
                    argElements[pair.Key] = pair.Value.ToJsonElement();
                }
            }

            var request = new DebugCommandRequest
            {
                NodeId = nodeId,
                Action = action,
                Arguments = argElements,
                Wait = wait,
            };
            return SendJsonAsync(HttpMethod.Post, "/v1/commands", request, cancellationToken);
        }

        public Task<DebugHttpResponse> GetCommandAsync(string commandId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                throw new ArgumentException("Command id must not be empty or whitespace.", nameof(commandId));
            }

            return SendAsync(
                HttpMethod.Get,
                $"/v1/commands/{Uri.EscapeDataString(commandId)}",
                cancellationToken: cancellationToken
            );
        }

        public Task<DebugHttpResponse> CancelCommandAsync(
            string commandId,
            CancellationToken cancellationToken = default
        )
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                throw new ArgumentException("Command id must not be empty or whitespace.", nameof(commandId));
            }

            return SendAsync(
                HttpMethod.Post,
                $"/v1/commands/{Uri.EscapeDataString(commandId)}/cancel",
                cancellationToken: cancellationToken
            );
        }

        public Task<DebugHttpResponse> WaitForNodeAsync(
            string nodeId,
            SignalValue? expectedValue = null,
            bool? expectedEnabled = null,
            int? timeoutMs = null,
            CancellationToken cancellationToken = default
        )
        {
            var request = new DebugWaitRequest
            {
                NodeId = nodeId,
                Value = expectedValue?.ToJsonElement(),
                Enabled = expectedEnabled,
                TimeoutMs = timeoutMs,
            };
            return SendJsonAsync(HttpMethod.Post, "/v1/wait", request, cancellationToken);
        }

        public Task<DebugHttpResponse> GetRecordingsAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, "/v1/recordings", cancellationToken: cancellationToken);

        public Task<DebugHttpResponse> StartRecordingAsync(
            string? recordingId = null,
            CancellationToken cancellationToken = default
        ) =>
            SendJsonAsync(
                HttpMethod.Post,
                "/v1/recordings/start",
                new DebugRecordingStartRequest { RecordingId = recordingId },
                cancellationToken
            );

        public Task<DebugHttpResponse> StopRecordingAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Post, "/v1/recordings/stop", cancellationToken: cancellationToken);

        public Task<DebugHttpResponse> ReplayAsync(
            string? recordingId = null,
            bool stopOnFailure = false,
            bool compareFinalSnapshot = true,
            CancellationToken cancellationToken = default
        ) =>
            SendJsonAsync(
                HttpMethod.Post,
                "/v1/replay",
                new DebugReplayRequest
                {
                    RecordingId = recordingId,
                    StopOnFailure = stopOnFailure,
                    CompareFinalSnapshot = compareFinalSnapshot,
                },
                cancellationToken
            );

        public Task<DebugHttpResponse> SendJsonAsync<T>(
            HttpMethod method,
            string relativePath,
            T payload,
            CancellationToken cancellationToken = default
        ) => SendAsync(method, relativePath, DebugHttpJson.Serialize(payload), cancellationToken);

        public async Task<DebugHttpResponse> SendAsync(
            HttpMethod method,
            string relativePath,
            string? jsonBody = null,
            CancellationToken cancellationToken = default
        )
        {
#if NET7_0_OR_GREATER
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
#else
            if (Volatile.Read(ref _disposed) != 0)
            {
                throw new ObjectDisposedException(nameof(DebugHttpClient));
            }
#endif

            EnsureBaseAddressUnchanged();
            var requestUri = ResolveRequest(_baseAddress, relativePath);

            using var request = new HttpRequestMessage(method, requestUri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            if (jsonBody is not null)
            {
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            }

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
#if NET5_0_OR_GREATER
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
            return new DebugHttpResponse(response.StatusCode, body);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0 && _ownsHttpClient)
            {
                _httpClient.Dispose();
            }
        }

        private void EnsureBaseAddressUnchanged()
        {
            var current = _httpClient.BaseAddress;
            if (current is null)
            {
                throw new InvalidOperationException("HttpClient.BaseAddress was cleared after initialization.");
            }

            Uri validatedCurrent;
            try
            {
                validatedCurrent = ValidateEndpoint(current, _allowRemote);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException("HttpClient.BaseAddress was changed to an invalid endpoint.", ex);
            }

            if (!HasSameOrigin(validatedCurrent, _baseAddress))
            {
                throw new InvalidOperationException(
                    "HttpClient.BaseAddress no longer matches the configured endpoint."
                );
            }
        }

        private static string NormalizeNonLoopbackHost(string rawHost)
        {
            var trimmed =
                rawHost.Length >= 2 && rawHost[0] == '[' && rawHost[rawHost.Length - 1] == ']'
                    ? rawHost.Substring(1, rawHost.Length - 2)
                    : rawHost;

            if (IPAddress.TryParse(trimmed, out var ip))
            {
                return ip.ToString();
            }

            return rawHost.ToLowerInvariant();
        }

        private static HttpClient CreateHttpClient(Uri baseAddress, bool allowRemote)
        {
            var validated = ValidateEndpoint(baseAddress, allowRemote);
            HttpClientHandler? handler = null;
            try
            {
                handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
                var client = new HttpClient(handler, disposeHandler: true) { BaseAddress = validated };
                handler = null;
                return client;
            }
            finally
            {
                handler?.Dispose();
            }
        }
    }
}
