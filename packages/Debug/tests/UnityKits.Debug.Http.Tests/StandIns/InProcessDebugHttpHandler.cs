using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Http.Tests.StandIns;

// Provides in-process wiring between DebugHttpClient and DebugHttpRouter without TCP sockets.
internal sealed class InProcessDebugHttpHandler : HttpMessageHandler
{
    public static readonly Uri DefaultBaseAddress = new("http://in-process.debug.test/", UriKind.Absolute);

    private readonly DebugHttpRouter _router;
    private readonly string _bearerToken;
    private readonly CancellationToken _shutdownToken;
    private int _disposed;

    public InProcessDebugHttpHandler(
        SignalHost host,
        string bearerToken,
        Func<SignalHost>? replayHostFactory = null,
        CancellationToken shutdownToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            throw new ArgumentException("Bearer token must not be empty or whitespace.", nameof(bearerToken));
        }

        _router = new DebugHttpRouter(host, replayHostFactory);
        _bearerToken = bearerToken;
        _shutdownToken = shutdownToken;
    }

    public Action<string>? OnRouting { get; set; }

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public HttpClient CreateHttpClient(bool disposeHandler = false) =>
        new(this, disposeHandler) { BaseAddress = DefaultBaseAddress };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(request);

        if (!IsAuthorized(request.Headers.Authorization))
        {
            var unauthorized = DebugHttpRouteResponse.Error(401, "Unauthorized", "Valid Bearer token is required.");
            return BuildHttpResponse(unauthorized);
        }

        var uri = request.RequestUri ?? DefaultBaseAddress;
        var path = uri.AbsolutePath;
        var query = uri.Query;
        var body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        OnRouting?.Invoke(path);

        var routeResponse = await _router
            .RouteAsync(request.Method.Method, path, query, body, cancellationToken, _shutdownToken)
            .ConfigureAwait(false);

        return BuildHttpResponse(routeResponse);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Interlocked.Exchange(ref _disposed, 1);
        }

        base.Dispose(disposing);
    }

    private bool IsAuthorized(AuthenticationHeaderValue? authorization)
    {
        if (
            authorization is null
            || !string.Equals(authorization.Scheme, "Bearer", StringComparison.Ordinal)
            || string.IsNullOrEmpty(authorization.Parameter)
        )
        {
            return false;
        }

        var actual = Encoding.UTF8.GetBytes(authorization.Parameter);
        var expected = Encoding.UTF8.GetBytes(_bearerToken);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static HttpResponseMessage BuildHttpResponse(DebugHttpRouteResponse routeResponse)
    {
        var response = new HttpResponseMessage((HttpStatusCode)routeResponse.StatusCode)
        {
            Content = new StringContent(routeResponse.Body, Encoding.UTF8, "application/json"),
        };
        response.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };

        if (routeResponse.StatusCode == 401)
        {
            response.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Bearer"));
        }

        if (!string.IsNullOrEmpty(routeResponse.AllowHeader))
        {
            foreach (var method in routeResponse.AllowHeader.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                response.Content.Headers.Allow.Add(method.Trim());
            }
        }

        return response;
    }
}
