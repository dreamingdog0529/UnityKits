using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Drive.v3;
using Google.Apis.Http;
using Google.Apis.Json;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests.StandIns;

internal sealed record RecordedHttpRequest(
    HttpMethod Method,
    Uri RequestUri,
    string Path,
    string Query,
    string UnescapedQuery,
    string? Body
);

internal sealed class GoogleApiHttpStandIn : IHttpClientFactory, IDisposable
{
    private readonly object _gate = new();
    private readonly List<RecordedHttpRequest> _requests = new();
    private readonly Queue<Func<RecordedHttpRequest, HttpResponseMessage>> _queuedResponses = new();
    private Func<RecordedHttpRequest, HttpResponseMessage>? _responder;
    private int _disposedHandlerCount;

    public GoogleApiHttpStandIn(Func<RecordedHttpRequest, HttpResponseMessage>? responder = null)
    {
        _responder = responder;
    }

    public IReadOnlyList<RecordedHttpRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return _requests.ToArray();
            }
        }
    }

    public int DisposedHandlerCount => Volatile.Read(ref _disposedHandlerCount);

    public void SetResponder(Func<RecordedHttpRequest, HttpResponseMessage> responder)
    {
        ArgumentNullException.ThrowIfNull(responder);
        lock (_gate)
        {
            _responder = responder;
        }
    }

    public void EnqueueResponse(Func<RecordedHttpRequest, HttpResponseMessage> responseFactory)
    {
        ArgumentNullException.ThrowIfNull(responseFactory);
        lock (_gate)
        {
            _queuedResponses.Enqueue(responseFactory);
        }
    }

    public void EnqueueJson(string json, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        EnqueueResponse(_ => JsonResponse(json, statusCode));

    public void EnqueueJson<T>(T payload, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        EnqueueResponse(_ => JsonResponse(payload, statusCode));

    public void EnqueueGoogleApiError(HttpStatusCode statusCode, string message, string reason = "error") =>
        EnqueueResponse(_ => GoogleApiErrorResponse(statusCode, message, reason));

    public static HttpResponseMessage JsonResponse(string json, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage JsonResponse<T>(T payload, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        JsonResponse(NewtonsoftJsonSerializer.Instance.Serialize(payload), statusCode);

    public static HttpResponseMessage GoogleApiErrorResponse(
        HttpStatusCode statusCode,
        string message,
        string reason = "error"
    )
    {
        var payload = new
        {
            error = new
            {
                code = (int)statusCode,
                message,
                errors = new[]
                {
                    new
                    {
                        domain = "global",
                        reason,
                        message,
                    },
                },
            },
        };
        return JsonResponse(payload, statusCode);
    }

    public SheetsService CreateSheetsService() =>
        new(
            new BaseClientService.Initializer
            {
                HttpClientInitializer = null,
                ApplicationName = "StandInTest",
                HttpClientFactory = this,
            }
        );

    public DriveService CreateDriveService() =>
        new(
            new BaseClientService.Initializer
            {
                HttpClientInitializer = null,
                ApplicationName = "StandInTest",
                HttpClientFactory = this,
            }
        );

    public ConfigurableHttpClient CreateHttpClient(CreateHttpClientArgs args)
    {
        var innerHandler = new StandInHttpMessageHandler(this);
        var configurableHandler = new ConfigurableMessageHandler(innerHandler);
        return new ConfigurableHttpClient(configurableHandler);
    }

    public void Dispose()
    {
        // Handlers created per client are owned and disposed by their respective ConfigurableHttpClient instances.
    }

    private async Task<HttpResponseMessage> HandleAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var uri = request.RequestUri ?? throw new InvalidOperationException("RequestUri must not be null.");
        var body = request.Content is null
            ? null
            : await ReadContentAsStringAsync(request.Content, cancellationToken).ConfigureAwait(false);
        var recorded = new RecordedHttpRequest(
            request.Method,
            uri,
            uri.AbsolutePath,
            uri.Query,
            Uri.UnescapeDataString(uri.Query),
            body
        );

        Func<RecordedHttpRequest, HttpResponseMessage>? handler;
        lock (_gate)
        {
            _requests.Add(recorded);
            handler = _queuedResponses.Count > 0 ? _queuedResponses.Dequeue() : _responder;
        }

        if (handler is null)
        {
            throw new InvalidOperationException(
                $"No stand-in response configured for {recorded.Method} {recorded.RequestUri}."
            );
        }

        return handler(recorded);
    }

    private void OnHandlerDisposed() => Interlocked.Increment(ref _disposedHandlerCount);

    private static async Task<string> ReadContentAsStringAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentEncoding.Any(e => string.Equals(e, "gzip", StringComparison.OrdinalIgnoreCase)))
        {
            await using var rawStream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var gzipStream = new GZipStream(rawStream, CompressionMode.Decompress);
            using var reader = new StreamReader(gzipStream, Encoding.UTF8);
            return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        return await content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed class StandInHttpMessageHandler : HttpMessageHandler
    {
        private readonly GoogleApiHttpStandIn _owner;
        private int _disposed;

        public StandInHttpMessageHandler(GoogleApiHttpStandIn owner)
        {
            _owner = owner;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return _owner.HandleAsync(request, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _owner.OnHandlerDisposed();
            }

            base.Dispose(disposing);
        }
    }
}
