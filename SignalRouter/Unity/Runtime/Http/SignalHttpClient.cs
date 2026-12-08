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
    /// <summary>
    /// Represents an HTTP response returned by <see cref="SignalHttpClient"/>.
    /// </summary>
    public sealed class SignalHttpResponse
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SignalHttpResponse"/> class.
        /// </summary>
        /// <param name="statusCode">The HTTP status code returned by the server.</param>
        /// <param name="body">The raw response body text.</param>
        public SignalHttpResponse(HttpStatusCode statusCode, string body)
        {
            StatusCode = statusCode;
            Body = body ?? string.Empty;
        }

        /// <summary>
        /// Gets the HTTP status code of the response.
        /// </summary>
        public HttpStatusCode StatusCode { get; }

        /// <summary>
        /// Gets a value indicating whether the response has a 2xx success status code.
        /// </summary>
        public bool IsSuccessStatusCode => (int)StatusCode >= 200 && (int)StatusCode <= 299;

        /// <summary>
        /// Gets the raw response body text.
        /// </summary>
        public string Body { get; }
    }

    /// <summary>
    /// Provides an authenticated HTTP client for communicating with a <see cref="SignalHttpServer"/>.
    /// </summary>
    public sealed class SignalHttpClient : IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly AuthenticationHeaderValue _authorizationHeader;
        private readonly bool _ownsHttpClient;

        /// <summary>
        /// Initializes a new <see cref="SignalHttpClient"/> using a new owned <see cref="HttpClient"/> instance.
        /// </summary>
        /// <param name="baseAddress">The base URI of the target <see cref="SignalHttpServer"/>.</param>
        /// <param name="token">The Bearer authentication token.</param>
        public SignalHttpClient(Uri baseAddress, string token)
            : this(
                new HttpClient { BaseAddress = baseAddress ?? throw new ArgumentNullException(nameof(baseAddress)) },
                token,
                ownsHttpClient: true
            ) { }

        /// <summary>
        /// Initializes a new <see cref="SignalHttpClient"/> using an existing <see cref="HttpClient"/> instance.
        /// </summary>
        /// <param name="httpClient">The <see cref="HttpClient"/> to use; its <see cref="HttpClient.BaseAddress"/> must be set.</param>
        /// <param name="token">The Bearer authentication token.</param>
        /// <param name="ownsHttpClient">Whether disposing this client also disposes <paramref name="httpClient"/>.</param>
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

        /// <summary>
        /// Retrieves the current host status.
        /// </summary>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalStatusDto"/>.</returns>
        public Task<SignalHttpResponse> GetStatusAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, SignalHttpRoutes.Status, null, cancellationToken);

        /// <summary>
        /// Retrieves registered signal nodes, optionally filtered by kind, prefix, or enabled state.
        /// </summary>
        /// <param name="kind">Optional node kind filter.</param>
        /// <param name="prefix">Optional node identifier prefix filter.</param>
        /// <param name="enabledOnly">Whether to include only enabled nodes.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalNodesResponseDto"/>.</returns>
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

        /// <summary>
        /// Retrieves a single signal node by its identifier.
        /// </summary>
        /// <param name="nodeId">The node identifier.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalNodeDto"/>.</returns>
        public Task<SignalHttpResponse> GetNodeAsync(string nodeId, CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, SignalHttpRoutes.NodeById(nodeId), null, cancellationToken);

        /// <summary>
        /// Captures a full state snapshot from the host.
        /// </summary>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalSnapshotResponseDto"/>.</returns>
        public Task<SignalHttpResponse> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, SignalHttpRoutes.Snapshot, null, cancellationToken);

        /// <summary>
        /// Queries the status of a previously submitted command.
        /// </summary>
        /// <param name="commandId">The command identifier.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalCommandResponseDto"/>.</returns>
        public Task<SignalHttpResponse> GetCommandAsync(
            string commandId,
            CancellationToken cancellationToken = default
        ) => SendAsync(HttpMethod.Get, SignalHttpRoutes.CommandById(commandId), null, cancellationToken);

        /// <summary>
        /// Requests cancellation of a pending command.
        /// </summary>
        /// <param name="commandId">The command identifier.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalCancelCommandResponseDto"/>.</returns>
        public Task<SignalHttpResponse> CancelCommandAsync(
            string commandId,
            CancellationToken cancellationToken = default
        ) => SendAsync(HttpMethod.Post, SignalHttpRoutes.CancelCommandById(commandId), "{}", cancellationToken);

        /// <summary>
        /// Submits a signal command to the host.
        /// </summary>
        /// <param name="request">The command request payload.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalCommandResponseDto"/>.</returns>
        public Task<SignalHttpResponse> SendCommandAsync(
            SignalCommandRequestDto request,
            CancellationToken cancellationToken = default
        )
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(request);
#else
            if (request is null)
            {
                throw new ArgumentNullException(nameof(request));
            }
#endif

            return SendJsonAsync(HttpMethod.Post, SignalHttpRoutes.Commands, request, cancellationToken);
        }

        /// <summary>
        /// Waits for a signal node to satisfy the specified criteria.
        /// </summary>
        /// <param name="request">The wait request payload.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalWaitResponseDto"/>.</returns>
        public Task<SignalHttpResponse> WaitForNodeAsync(
            SignalWaitRequestDto request,
            CancellationToken cancellationToken = default
        )
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(request);
#else
            if (request is null)
            {
                throw new ArgumentNullException(nameof(request));
            }
#endif

            return SendJsonAsync(HttpMethod.Post, SignalHttpRoutes.Wait, request, cancellationToken);
        }

        /// <summary>
        /// Starts recording commands on the host.
        /// </summary>
        /// <param name="recordingId">An optional explicit recording identifier.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalRecordingResponseDto"/>.</returns>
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

        /// <summary>
        /// Stops the active command recording on the host.
        /// </summary>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalRecordingResponseDto"/>.</returns>
        public Task<SignalHttpResponse> StopRecordingAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Post, SignalHttpRoutes.RecordingStop, "{}", cancellationToken);

        /// <summary>
        /// Lists all saved recording identifiers on the host.
        /// </summary>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalRecordingsResponseDto"/>.</returns>
        public Task<SignalHttpResponse> GetRecordingsAsync(CancellationToken cancellationToken = default) =>
            SendAsync(HttpMethod.Get, SignalHttpRoutes.Recordings, null, cancellationToken);

        /// <summary>
        /// Replays a saved recording on the server and compares resulting state.
        /// </summary>
        /// <param name="recordingId">The optional recording identifier to replay.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response containing a serialized <see cref="SignalReplayResponseDto"/>.</returns>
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

        /// <summary>
        /// Serializes <paramref name="payload"/> as JSON and sends an authenticated HTTP request.
        /// </summary>
        /// <typeparam name="T">The payload type to serialize.</typeparam>
        /// <param name="method">The HTTP method.</param>
        /// <param name="path">The relative request path.</param>
        /// <param name="payload">The payload object to serialize as JSON.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response returned by the server.</returns>
        public Task<SignalHttpResponse> SendJsonAsync<T>(
            HttpMethod method,
            string path,
            T payload,
            CancellationToken cancellationToken = default
        )
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(method);
#else
            if (method is null)
            {
                throw new ArgumentNullException(nameof(method));
            }
#endif

            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path must not be empty.", nameof(path));
            }

            var json = JsonSerializer.Serialize(payload, SignalHttpJson.Options);
            return SendAsync(method, path, json, cancellationToken);
        }

        /// <summary>
        /// Sends an authenticated HTTP request with an optional raw JSON body.
        /// </summary>
        /// <param name="method">The HTTP method.</param>
        /// <param name="path">The relative request path.</param>
        /// <param name="jsonBody">An optional raw JSON request body.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The HTTP response returned by the server.</returns>
        public async Task<SignalHttpResponse> SendAsync(
            HttpMethod method,
            string path,
            string? jsonBody = null,
            CancellationToken cancellationToken = default
        )
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(method);
#else
            if (method is null)
            {
                throw new ArgumentNullException(nameof(method));
            }
#endif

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
#if NET5_0_OR_GREATER
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
            return new SignalHttpResponse(response.StatusCode, body);
        }

        /// <summary>
        /// Releases resources owned by this client.
        /// </summary>
        public void Dispose()
        {
            if (_ownsHttpClient)
            {
                _httpClient.Dispose();
            }
        }
    }
}
