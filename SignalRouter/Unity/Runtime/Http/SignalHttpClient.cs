using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter.Http
{
    public sealed class SignalHttpResponse
    {
        public SignalHttpResponse(HttpStatusCode statusCode, string body)
        {
            StatusCode = statusCode;
            Body = body ?? string.Empty;
        }

        public HttpStatusCode StatusCode { get; }

        public bool IsSuccessStatusCode => (int)StatusCode >= 200 && (int)StatusCode <= 299;

        public string Body { get; }
    }

    public sealed class SignalHttpClient : IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly AuthenticationHeaderValue _authorizationHeader;
        private readonly bool _ownsHttpClient;

        public SignalHttpClient(Uri baseAddress, string token)
            : this(
                new HttpClient { BaseAddress = baseAddress ?? throw new ArgumentNullException(nameof(baseAddress)) },
                token,
                ownsHttpClient: true
            ) { }

        public SignalHttpClient(HttpClient httpClient, string token, bool ownsHttpClient = false)
        {
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            if (_httpClient.BaseAddress is null)
            {
                throw new ArgumentException("HttpClient.BaseAddress must not be null.", nameof(httpClient));
            }

            if (string.IsNullOrWhiteSpace(token))
            {
                throw new ArgumentException("Token must not be empty.", nameof(token));
            }

            _authorizationHeader = new AuthenticationHeaderValue("Bearer", token);
            _ownsHttpClient = ownsHttpClient;
        }

        public Task<SignalHttpResponse> GetStatusAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, SignalHttpRoutes.Status, null, cancellationToken);

        public Task<SignalHttpResponse> GetNodesAsync(
            string? kind = null,
            string? prefix = null,
            bool enabledOnly = false,
            CancellationToken cancellationToken = default
        )
        {
            var hasKind = !string.IsNullOrWhiteSpace(kind);
            var hasPrefix = !string.IsNullOrWhiteSpace(prefix);
            if (!hasKind && !hasPrefix && !enabledOnly)
            {
                return SendAsync(HttpMethod.Get, SignalHttpRoutes.Nodes, null, cancellationToken);
            }

            var queryParts = new List<string>(3);
            if (hasKind)
            {
                queryParts.Add("kind=" + Uri.EscapeDataString(kind!));
            }

            if (hasPrefix)
            {
                queryParts.Add("prefix=" + Uri.EscapeDataString(prefix!));
            }

            if (enabledOnly)
            {
                queryParts.Add("enabledOnly=true");
            }

            var path = SignalHttpRoutes.Nodes + "?" + string.Join("&", queryParts);
            return SendAsync(HttpMethod.Get, path, null, cancellationToken);
        }

        public Task<SignalHttpResponse> GetNodeAsync(string nodeId, CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, SignalHttpRoutes.NodeById(nodeId), null, cancellationToken);

        public Task<SignalHttpResponse> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, SignalHttpRoutes.Snapshot, null, cancellationToken);

        public Task<SignalHttpResponse> GetCommandAsync(
            string commandId,
            CancellationToken cancellationToken = default
        ) => SendAsync(HttpMethod.Get, SignalHttpRoutes.CommandById(commandId), null, cancellationToken);

        public Task<SignalHttpResponse> CancelCommandAsync(
            string commandId,
            CancellationToken cancellationToken = default
        ) => SendAsync(HttpMethod.Post, SignalHttpRoutes.CancelCommandById(commandId), "{}", cancellationToken);

        public Task<SignalHttpResponse> SendCommandAsync(
            SignalCommandRequestDto request,
            CancellationToken cancellationToken = default
        )
        {
            if (request is null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            return SendJsonAsync(HttpMethod.Post, SignalHttpRoutes.Commands, request, cancellationToken);
        }

        public Task<SignalHttpResponse> WaitForNodeAsync(
            SignalWaitRequestDto request,
            CancellationToken cancellationToken = default
        )
        {
            if (request is null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            return SendJsonAsync(HttpMethod.Post, SignalHttpRoutes.Wait, request, cancellationToken);
        }

        public Task<SignalHttpResponse> StartRecordingAsync(
            string? recordingId = null,
            CancellationToken cancellationToken = default
        ) =>
            SendJsonAsync(
                HttpMethod.Post,
                SignalHttpRoutes.RecordingStart,
                new SignalRecordingStartRequestDto { RecordingId = recordingId },
                cancellationToken
            );

        public Task<SignalHttpResponse> StopRecordingAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Post, SignalHttpRoutes.RecordingStop, "{}", cancellationToken);

        public Task<SignalHttpResponse> GetRecordingsAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, SignalHttpRoutes.Recordings, null, cancellationToken);

        public Task<SignalHttpResponse> ReplayAsync(
            string? recordingId = null,
            CancellationToken cancellationToken = default
        ) =>
            SendJsonAsync(
                HttpMethod.Post,
                SignalHttpRoutes.Replay,
                new SignalReplayRequestDto { RecordingId = recordingId },
                cancellationToken
            );

        public Task<SignalHttpResponse> SendJsonAsync<T>(
            HttpMethod method,
            string path,
            T payload,
            CancellationToken cancellationToken = default
        )
        {
            if (method is null)
            {
                throw new ArgumentNullException(nameof(method));
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path must not be empty.", nameof(path));
            }

            var json = JsonSerializer.Serialize(payload, SignalHttpJson.Options);
            return SendAsync(method, path, json, cancellationToken);
        }

        public async Task<SignalHttpResponse> SendAsync(
            HttpMethod method,
            string path,
            string? jsonBody = null,
            CancellationToken cancellationToken = default
        )
        {
            if (method is null)
            {
                throw new ArgumentNullException(nameof(method));
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path must not be empty.", nameof(path));
            }

            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = _authorizationHeader;
            if (jsonBody is not null)
            {
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            }

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return new SignalHttpResponse(response.StatusCode, body);
        }

        public void Dispose()
        {
            if (_ownsHttpClient)
            {
                _httpClient.Dispose();
            }
        }
    }
}
