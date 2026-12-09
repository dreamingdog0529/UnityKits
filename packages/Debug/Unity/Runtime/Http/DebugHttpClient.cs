using System;
using System.Collections.Generic;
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
        private readonly string _token;
        private readonly bool _ownsHttpClient;
        private int _disposed;

        public DebugHttpClient(Uri baseAddress, string token)
            : this(CreateHttpClient(baseAddress), token, ownsHttpClient: true) { }

        public DebugHttpClient(HttpClient httpClient, string token, bool ownsHttpClient = false)
        {
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new ArgumentException("Bearer token must not be empty or whitespace.", nameof(token));
            }

            _token = token;
            _ownsHttpClient = ownsHttpClient;
        }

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

            using var request = new HttpRequestMessage(method, relativePath);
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

        private static HttpClient CreateHttpClient(Uri baseAddress)
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(baseAddress);
#else
            if (baseAddress is null)
            {
                throw new ArgumentNullException(nameof(baseAddress));
            }
#endif

            return new HttpClient { BaseAddress = baseAddress };
        }
    }
}
